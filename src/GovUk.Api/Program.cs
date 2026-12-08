using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Azure.AI.OpenAI;
using Azure.Core;
using Azure.Identity;
using GovUk.Api;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 8192);
builder.Services.AddSingleton<TokenCredential, DefaultAzureCredential>();
builder.Services.AddSingleton(sp => new AzureOpenAIClient(new Uri(builder.Configuration["Azure:OpenAIEndpoint"]!), sp.GetRequiredService<TokenCredential>()));
builder.Services.AddSingleton<IChatClient>(sp => sp.GetRequiredService<AzureOpenAIClient>().GetChatClient(builder.Configuration["Azure:ChatDeployment"]!).AsIChatClient());
builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp => sp.GetRequiredService<AzureOpenAIClient>().GetEmbeddingClient(builder.Configuration["Azure:EmbeddingDeployment"]!).AsIEmbeddingGenerator());
builder.Services.AddHttpClient<SearchStore>(client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddTransient<IRetriever>(sp => sp.GetRequiredService<SearchStore>());
builder.Services.AddTransient<IAnswerModel, AzureAnswerModel>();
builder.Services.AddTransient<AnswerService>();
builder.Services.AddMcpServer().WithHttpTransport().WithTools<SearchTools>();
builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = 429;
    o.AddFixedWindowLimiter("requests", options => {
        options.PermitLimit = 10; options.Window = TimeSpan.FromMinutes(1); options.QueueLimit = 0;
    });
});
var app = builder.Build();
if (args.Contains("--discover-search") || args.Contains("--check-content"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    if (args.Contains("--discover-search")) await Diagnostics.DiscoverSearchAsync(app.Services.GetRequiredService<TokenCredential>(), timeout.Token);
    if (args.Contains("--check-content")) await Diagnostics.CheckContentAsync(timeout.Token);
    return;
}
if (args.Contains("--check-azure"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    try
    {
        var vector = await app.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()
            .GenerateVectorAsync("GOV.UK guidance connectivity check", cancellationToken: timeout.Token);
        Console.WriteLine($"Embedding deployment responded with {vector.Length} dimensions.");
        var response = await app.Services.GetRequiredService<IChatClient>().GetResponseAsync("Reply with OK only.",
            new ChatOptions { MaxOutputTokens = 10 }, timeout.Token);
        Console.WriteLine($"Chat deployment responded: {!string.IsNullOrWhiteSpace(response.Text)}.");
        Console.WriteLine("This checks OpenAI connectivity only, not retrieval, ingestion or end-to-end grounding.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Azure connectivity check failed ({ex.GetType().Name}). No credentials or response bodies printed.");
        Environment.ExitCode = 1;
    }
    return;
}
if (args.Contains("--ingest"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    await Ingestion.RunAsync(app.Services.GetRequiredService<SearchStore>(), client, timeout.Token);
    return;
}
// Local prototype only. Fail closed if accidentally exposed to a non-loopback client.
app.Use(async (context, next) => {
    if (context.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
    { context.Response.StatusCode = 403; return; }
    if (context.Request.Path != "/health")
    {
        var secret = app.Configuration["Prototype:AccessToken"];
        var supplied = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32 || !CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + secret)), SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
        { context.Response.StatusCode = 401; return; }
        if (context.Request.Headers.ContainsKey("Origin")) { context.Response.StatusCode = 403; return; }
    }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    try { await next(context); }
    catch (ArgumentException) { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { error = "Invalid question. Use 1 to 1500 characters." }); }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        // Do not log prompts, source text, model output, credentials or dependency response bodies.
        app.Logger.LogWarning("Request failed: {FailureType}", ex.GetType().Name);
        context.Response.StatusCode = 503;
        await context.Response.WriteAsJsonAsync(new { error = "Guidance service unavailable. Check configuration and Azure access." });
    }
});
app.UseRateLimiter();
app.MapGet("/health", () => Results.Ok(new { status = "alive", azureConnectivity = "not checked" }));
app.MapPost("/ask", async (Question question, AnswerService service, HttpContext context) => {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
    timeout.CancelAfter(TimeSpan.FromSeconds(60));
    var answer = await service.AskAsync(question.Text, timeout.Token);
    app.Logger.LogInformation("Answer outcome: abstained {Abstained}, reason {Reason}, citations {CitationCount}", answer.Abstained, answer.Reason ?? "answered", answer.Citations.Count);
    return Results.Ok(answer);
}).RequireRateLimiting("requests");
app.MapMcp("/mcp").RequireRateLimiting("requests");
app.Run();

public partial class Program;
