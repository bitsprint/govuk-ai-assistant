using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GovUk.Api;

public static partial class Ingestion
{
    public static readonly string[] Paths = ["/plan-retirement-income", "/new-state-pension", "/renew-driving-licence"];
    public static IEnumerable<Chunk> Parse(string path, string json)
    {
        if (!Paths.Contains(path)) throw new ArgumentException("Path must be in the curated manifest.");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var sections = new List<string>();
        var details = root.GetProperty("details");
        if (details.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String) sections.Add(body.GetString()!);
        if (details.TryGetProperty("parts", out var parts))
            sections.AddRange(parts.EnumerateArray().Select(x => x.GetProperty("body").GetString() ?? ""));
        if (sections.Count == 0) throw new InvalidOperationException($"Unsupported GOV.UK content schema: {path}");
        var text = Whitespace().Replace(WebUtility.HtmlDecode(Tags().Replace(string.Join("\n", sections), " ")), " ").Trim();
        if (text.Length is < 20 or > 200000) throw new InvalidOperationException("Unexpected guidance length.");
        var title = root.GetProperty("title").GetString()!;
        var updated = root.GetProperty("public_updated_at").GetString()!;
        for (var start = 0; start < text.Length; start += 1400)
        {
            var content = text.Substring(start, Math.Min(1600, text.Length - start));
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{path}:{start}")))[..24];
            yield return new(id, title, "https://www.gov.uk" + path, content, updated);
        }
    }
    public static async Task RunAsync(SearchStore store, HttpClient client, CancellationToken ct)
    {
        // Retrieve and validate every page before creating or updating the index.
        var chunks = new List<Chunk>();
        foreach (var path in Paths)
        {
            using var response = await client.GetAsync("https://www.gov.uk/api/content" + path, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1_000_000, ct);
            chunks.AddRange(Parse(path, await response.Content.ReadAsStringAsync(ct)));
        }
        await store.CreateIndexAsync(ct);
        // Small batches keep request sizes and embedding work bounded.
        foreach (var batch in chunks.Chunk(20)) await store.UploadAsync(batch, ct);
        Console.WriteLine($"Indexed {chunks.Count} chunks from {Paths.Length} GOV.UK pages. No automatic crawling.");
    }
    [GeneratedRegex("<[^>]+>", RegexOptions.None, 1000)] private static partial Regex Tags();
    [GeneratedRegex(@"\s+", RegexOptions.None, 1000)] private static partial Regex Whitespace();
}
