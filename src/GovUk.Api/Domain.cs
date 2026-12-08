using System.Text.Json;
using System.Text.RegularExpressions;

namespace GovUk.Api;

public record Chunk(string Id, string Title, string Url, string Text, string Updated);
public record Citation(string Id, string Title, string Url, string Updated);
public record Answer(string Text, bool Abstained, IReadOnlyList<Citation> Citations, string? Reason = null);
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
        static Answer Reject(string reason) => new(Abstention, true, [], reason);
        try
        {
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (root.GetProperty("abstain").GetBoolean()) return Reject("model_abstained");
            if (root.TryGetProperty("claims", out var claims)) return ValidateClaims(claims, chunks);
            var text = root.GetProperty("answer").GetString() ?? "";
            var ids = root.GetProperty("sourceIds").EnumerateArray().Select(x => x.GetString()).Distinct().ToArray();
            var available = chunks.Where(x => IsGovUkUrl(x.Url)).ToDictionary(x => x.Id);
            var markers = Marker().Matches(text).Select(x => x.Groups[1].Value).Distinct().ToArray();
            if (text.Length is < 1 or > 6000) return Reject("invalid_answer_length");
            if (ids.Length == 0) return Reject("missing_sources");
            if (markers.Length == 0) return Reject("missing_citation_markers");
            if (ids.Any(id => id is null || !available.ContainsKey(id))) return Reject("unknown_source_id");
            if (markers.Any(id => !ids.Contains(id)) || ids.Any(id => !markers.Contains(id))) return Reject("citation_mismatch");
            if (text.Contains("http", StringComparison.OrdinalIgnoreCase)) return Reject("generated_url");
            return new(text, false, ids.Select(id => available[id!]).Select(x => new Citation(x.Id, x.Title, x.Url, x.Updated)).ToArray());
        }
        catch (JsonException) { return Reject("invalid_json"); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or ArgumentException)
        { return Reject("invalid_answer_schema"); }
    }
    private static Answer ValidateClaims(JsonElement claims, IReadOnlyList<Chunk> chunks)
    {
        static Answer Reject(string reason) => new(Abstention, true, [], reason);
        if (claims.ValueKind != JsonValueKind.Array || claims.GetArrayLength() is < 1 or > 8) return Reject("invalid_claims");
        var available = chunks.Where(x => IsGovUkUrl(x.Url)).ToDictionary(x => x.Id);
        var paragraphs = new List<string>();
        var usedIds = new List<string>();
        foreach (var claim in claims.EnumerateArray())
        {
            var text = claim.GetProperty("text").GetString()?.Trim() ?? "";
            var ids = claim.GetProperty("sourceIds").EnumerateArray().Select(x => x.GetString()).Distinct().ToArray();
            if (text.Length is < 1 or > 1200) return Reject("invalid_claim_text");
            if (ids.Length == 0) return Reject("missing_sources");
            if (ids.Any(id => id is null || !available.ContainsKey(id))) return Reject("unknown_source_id");
            if (text.Contains("http", StringComparison.OrdinalIgnoreCase)) return Reject("generated_url");
            // Only this renderer emits citation markers; model-authored markers are rejected.
            if (text.Contains('[') || text.Contains(']')) return Reject("model_authored_citation_marker");
            paragraphs.Add(text + " " + string.Concat(ids.Select(id => $"[{id}]")));
            usedIds.AddRange(ids.Select(id => id!));
        }
        var rendered = string.Join("\n\n", paragraphs);
        if (rendered.Length > 6000) return Reject("invalid_answer_length");
        return new(rendered, false, usedIds.Distinct().Select(id => available[id])
            .Select(x => new Citation(x.Id, x.Title, x.Url, x.Updated)).ToArray());
    }
    [GeneratedRegex(@"\[([A-Za-z0-9_-]+)\]")]
    private static partial Regex Marker();
}

public sealed class AnswerService(IRetriever retriever, IAnswerModel model)
{
    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        Policy.ValidateQuestion(question);
        var retrieved = await retriever.SearchAsync(question, ct);
        if (retrieved.Count == 0) return new(Policy.Abstention, true, [], "no_evidence");
        // Request-local labels avoid asking the model to transcribe opaque 24-character index keys.
        var chunks = retrieved.Select((chunk, index) => chunk with { Id = $"S{index + 1}" }).ToArray();
        try { return Policy.ValidateAnswer(await model.GenerateAsync(question, chunks, ct), chunks); }
        catch (ModelSafetyRefusalException)
        {
            return new("I cannot answer this request because the model's safety controls blocked it. Please ask a GOV.UK guidance question.", true, [], "provider_safety_filter");
        }
    }
}
