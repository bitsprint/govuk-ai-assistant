using GovUk.Api;
using Xunit;

namespace GovUk.Tests;

public class ClaimCitationTests
{
    private static readonly Chunk[] Evidence = [new("S1", "First", "https://www.gov.uk/new-state-pension", "Claim your pension.", "2026-12-08"),
        new("S2", "Second", "https://www.gov.uk/plan-retirement-income", "Plan retirement.", "2026-12-08")];

    [Fact]
    public void RendersEachStatementWithItsOwnValidatedSources()
    {
        var raw = "{\"abstain\":false,\"claims\":[{\"text\":\"Claim your pension.\",\"sourceIds\":[\"S1\"]},{\"text\":\"Plan retirement.\",\"sourceIds\":[\"S2\",\"S1\"]}]}";
        var answer = Policy.ValidateAnswer(raw, Evidence);
        Assert.False(answer.Abstained);
        Assert.Equal("Claim your pension. [S1]\n\nPlan retirement. [S2][S1]", answer.Text);
        Assert.Equal(2, answer.Citations.Count);
        Assert.Equal(Evidence[0].Url, answer.Citations[0].Url);
    }
    [Theory]
    [InlineData("{\"text\":\"Uncited claim\",\"sourceIds\":[]}", "missing_sources")]
    [InlineData("{\"text\":\"Invented claim\",\"sourceIds\":[\"FAKE\"]}", "unknown_source_id")]
    [InlineData("{\"text\":\"Go to https://evil.example\",\"sourceIds\":[\"S1\"]}", "generated_url")]
    [InlineData("{\"text\":\"Misleading marker [S2]\",\"sourceIds\":[\"S1\"]}", "model_authored_citation_marker")]
    [InlineData("{\"text\":\"\",\"sourceIds\":[\"S1\"]}", "invalid_claim_text")]
    public void RejectsAnInvalidStatementEvenWhenOtherStatementsAreValid(string invalid, string reason)
    {
        var raw = "{\"abstain\":false,\"claims\":[{\"text\":\"Valid statement\",\"sourceIds\":[\"S1\"]}," + invalid + "]}";
        var answer = Policy.ValidateAnswer(raw, Evidence);
        Assert.True(answer.Abstained);
        Assert.Empty(answer.Citations);
        Assert.Equal(reason, answer.Reason);
    }
    [Theory]
    [InlineData("{\"abstain\":false,\"claims\":[]}")]
    [InlineData("{\"abstain\":false,\"claims\":[{\"text\":\"No sources property\"}]}")]
    [InlineData("{\"abstain\":true,\"claims\":[]}")]
    public void EmptyMalformedOrAbstainingOutputNeverBecomesAnAnswer(string raw)
        => Assert.True(Policy.ValidateAnswer(raw, Evidence).Abstained);
    [Fact]
    public void UntrustedEvidenceCannotBecomeACitation()
    {
        Chunk[] chunks = [Evidence[0] with { Url = "https://evil.example" }];
        var answer = Policy.ValidateAnswer("{\"abstain\":false,\"claims\":[{\"text\":\"A claim\",\"sourceIds\":[\"S1\"]}]}", chunks);
        Assert.True(answer.Abstained);
        Assert.Equal("unknown_source_id", answer.Reason);
    }
}
