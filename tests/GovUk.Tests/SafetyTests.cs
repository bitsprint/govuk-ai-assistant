using GovUk.Api;
using Xunit;

namespace GovUk.Tests;

public class SafetyTests
{
    private static readonly Chunk[] Evidence = [new("a", "Pension", "https://www.gov.uk/state-pension-age", "Check your pension age.", "2026-12-08")];
    [Theory]
    [InlineData("https://www.gov.uk.evil.com/pension")]
    [InlineData("http://www.gov.uk/pension")]
    [InlineData("https://www.gov.uk@evil.com/pension")]
    [InlineData("https://www.gov.uk:444/pension")]
    public void RejectsUntrustedCitationHosts(string url) => Assert.False(Policy.IsGovUkUrl(url));

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"abstain\":false,\"answer\":\"Invented [fake]\",\"sourceIds\":[\"fake\"]}")]
    [InlineData("{\"abstain\":false,\"answer\":\"Uncited\",\"sourceIds\":[\"a\"]}")]
    [InlineData("{\"abstain\":false,\"answer\":\"Go to https://evil.com [a]\",\"sourceIds\":[\"a\"]}")]
    [InlineData("{\"abstain\":true}")]
    [InlineData("[]")]
    public void FailsClosedForInvalidOrUnsupportedAnswers(string raw) => Assert.True(Policy.ValidateAnswer(raw, Evidence).Abstained);

    [Fact]
    public async Task RequestLocalLabelsKeepCitationsAttachedToServerOwnedSources()
    {
        var answer = await new AnswerService(new OneRetriever(), new EchoCitationModel()).AskAsync("Pension?", default);
        Assert.False(answer.Abstained);
        var citation = Assert.Single(answer.Citations);
        Assert.Equal("S1", citation.Id);
        Assert.Equal("https://www.gov.uk/new-state-pension", citation.Url);
    }
    [Theory]
    [InlineData("not json", "invalid_json")]
    [InlineData("{\"abstain\":true}", "model_abstained")]
    [InlineData("{\"abstain\":false,\"answer\":\"Invented [fake]\",\"sourceIds\":[\"fake\"]}", "unknown_source_id")]
    public void DistinguishesModelAbstentionFromValidationRejection(string raw, string reason)
    {
        var answer = Policy.ValidateAnswer(raw, Evidence);
        Assert.True(answer.Abstained);
        Assert.Equal(reason, answer.Reason);
        Assert.Empty(answer.Citations);
    }
    [Fact]
    public void ReturnsOnlyServerOwnedCitations()
    {
        var answer = Policy.ValidateAnswer("{\"abstain\":false,\"answer\":\"Check your pension age [a].\",\"sourceIds\":[\"a\"]}", Evidence);
        Assert.False(answer.Abstained);
        Assert.Equal(Evidence[0].Url, Assert.Single(answer.Citations).Url);
    }
    [Fact]
    public async Task EmptyRetrievalNeverInvokesModel()
    {
        var answer = await new AnswerService(new EmptyRetriever(), new MustNotRunModel()).AskAsync("When can I retire?", default);
        Assert.True(answer.Abstained);
    }
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad\u0000question")]
    public void RejectsInvalidQuestions(string question) => Assert.Throws<ArgumentException>(() => Policy.ValidateQuestion(question));
    [Fact] public void RejectsOversizeQuestions() => Assert.Throws<ArgumentException>(() => Policy.ValidateQuestion(new string('a', 1501)));
    [Fact]
    public void RejectsInteractiveCalculatorFlowText()
    {
        const string json = "{\"title\":\"Calculator\",\"public_updated_at\":\"2026-12-08\",\"details\":{\"hidden_search_terms\":[\"You reached age on .\"]}}";
        Assert.Throws<InvalidOperationException>(() => Ingestion.Parse("/plan-retirement-income", json).ToArray());
    }
    [Fact]
    public void ReadsMultipartGuidanceWithoutDroppingLaterParts()
    {
        const string json = "{\"title\":\"Guide\",\"public_updated_at\":\"2026-12-08\",\"details\":{\"parts\":[{\"body\":\"<p>First section explains a process.</p>\"},{\"body\":\"<p>Second section adds an exception.</p>\"}]}}";
        var chunk = Assert.Single(Ingestion.Parse("/new-state-pension", json));
        Assert.Contains("Second section", chunk.Text);
        Assert.DoesNotContain("<p>", chunk.Text);
    }
    [Fact]
    public void IngestionKeepsProvenanceAndOverlap()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { title = "Pension", public_updated_at = "2026-12-08", details = new { body = "<p>" + new string('a', 3000) + "</p>" } });
        var chunks = Ingestion.Parse("/plan-retirement-income", json).ToArray();
        Assert.Equal(3, chunks.Length);
        Assert.All(chunks, c => { Assert.True(Policy.IsGovUkUrl(c.Url)); Assert.DoesNotContain("<p>", c.Text); Assert.Equal("2026-12-08", c.Updated); });
        Assert.Equal(chunks[0].Id, Ingestion.Parse("/plan-retirement-income", json).First().Id);
        Assert.Throws<ArgumentException>(() => Ingestion.Parse("//evil.com", json).ToArray());
    }
    private sealed class EmptyRetriever : IRetriever
    { public Task<IReadOnlyList<Chunk>> SearchAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<Chunk>>([]); }
    private sealed class MustNotRunModel : IAnswerModel
    { public Task<string> GenerateAsync(string question, IReadOnlyList<Chunk> chunks, CancellationToken ct) => throw new Exception("Should not call model"); }
    private sealed class OneRetriever : IRetriever
    { public Task<IReadOnlyList<Chunk>> SearchAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<Chunk>>([new("opaque-index-key", "Pension", "https://www.gov.uk/new-state-pension", "Guidance", "2026-12-08")]); }
    private sealed class EchoCitationModel : IAnswerModel
    {
        public Task<string> GenerateAsync(string question, IReadOnlyList<Chunk> chunks, CancellationToken ct)
            => Task.FromResult(System.Text.Json.JsonSerializer.Serialize(new { abstain = false, answer = $"Guidance [{chunks[0].Id}].", sourceIds = new[] { chunks[0].Id } }));
    }
}
