using System.Text.Json;
using System.Text.RegularExpressions;

namespace GovUk.Api;

public record Chunk(string Id, string Title, string Url, string Text, string Updated);
public record Citation(string Id, string Title, string Url, string Updated);
public record Answer(string Text, bool Abstained, IReadOnlyList<Citation> Citations);
public record Question(string Text);
public interface IRetriever { Task<IReadOnlyList<Chunk>> SearchAsync(string query, CancellationToken ct); }
public interface IAnswerModel { Task<string> GenerateAsync(string question, IReadOnlyList<Chunk> chunks, CancellationToken ct); }

public static partial class Policy
{
    public const string Abstention = "I could not find enough supporting GOV.UK guidance to answer. Please check GOV.UK directly.";
    public static void ValidateQuestion(string? question)
    {
        if (string.IsNullOrWhiteSpace(question) || question.Length > 1500 || question.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)))
            throw new ArgumentException("Enter a question between 1 and 1500 characters without control characters.");
    }
    public static bool IsGovUkUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && uri.Host == "www.gov.uk" && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    // Model output is untrusted. Only server-owned evidence IDs can become citations.
    public static Answer ValidateAnswer(string raw, IReadOnlyList<Chunk> chunks)
    {
        try
        {
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (root.GetProperty("abstain").GetBoolean()) return new(Abstention, true, []);
            var text = root.GetProperty("answer").GetString() ?? "";
            var ids = root.GetProperty("sourceIds").EnumerateArray().Select(x => x.GetString()).Distinct().ToArray();
            var available = chunks.Where(x => IsGovUkUrl(x.Url)).ToDictionary(x => x.Id);
            var markers = Marker().Matches(text).Select(x => x.Groups[1].Value).Distinct().ToArray();
            if (text.Length is < 1 or > 6000 || ids.Length == 0 || markers.Length == 0
                || ids.Any(id => id is null || !available.ContainsKey(id))
                || markers.Any(id => !ids.Contains(id)) || ids.Any(id => !markers.Contains(id))
                || text.Contains("http", StringComparison.OrdinalIgnoreCase)) return new(Abstention, true, []);
            return new(text, false, ids.Select(id => available[id!]).Select(x => new Citation(x.Id, x.Title, x.Url, x.Updated)).ToArray());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        { return new(Abstention, true, []); }
    }
    [GeneratedRegex(@"\[([A-Za-z0-9_-]+)\]")]
    private static partial Regex Marker();
}

public sealed class AnswerService(IRetriever retriever, IAnswerModel model)
{
    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        Policy.ValidateQuestion(question);
        var chunks = await retriever.SearchAsync(question, ct);
        if (chunks.Count == 0) return new(Policy.Abstention, true, []);
        return Policy.ValidateAnswer(await model.GenerateAsync(question, chunks, ct), chunks);
    }
}
