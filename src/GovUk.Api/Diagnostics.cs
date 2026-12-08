using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Core;

namespace GovUk.Api;

public static class Diagnostics
{
    public static async Task DiscoverSearchAsync(TokenCredential credential, CancellationToken ct)
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"]), ct);
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var subscriptions = JsonDocument.Parse(await client.GetStringAsync("https://management.azure.com/subscriptions?api-version=2022-12-01", ct));
        var count = 0;
        foreach (var subscription in subscriptions.RootElement.GetProperty("value").EnumerateArray())
        {
            var id = subscription.GetProperty("subscriptionId").GetString();
            using var response = await client.GetAsync($"https://management.azure.com/subscriptions/{id}/resourceGroups/rg-govuk-ai-dev/resources?api-version=2021-04-01", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) continue;
            response.EnsureSuccessStatusCode();
            using var resources = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            foreach (var resource in resources.RootElement.GetProperty("value").EnumerateArray())
                if (resource.GetProperty("type").GetString()?.Equals("Microsoft.Search/searchServices", StringComparison.OrdinalIgnoreCase) == true)
                {
                    Console.WriteLine($"Existing Search endpoint: https://{resource.GetProperty("name").GetString()}.search.windows.net");
                    count++;
                }
        }
        Console.WriteLine($"Found {count} Search services in rg-govuk-ai-dev. No resources changed.");
    }
    public static async Task CheckContentAsync(CancellationToken ct)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        foreach (var path in Ingestion.Paths)
        {
            using var response = await client.GetAsync("https://www.gov.uk/api/content" + path, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1_000_000, ct);
            var chunks = Ingestion.Parse(path, await response.Content.ReadAsStringAsync(ct)).ToArray();
            Console.WriteLine($"{path}: {chunks.Length} chunks; published update {chunks[0].Updated}");
        }
        Console.WriteLine("GOV.UK retrieval and parsing only. No embeddings or index writes.");
    }
}
