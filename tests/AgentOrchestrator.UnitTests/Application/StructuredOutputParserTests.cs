using AgentOrchestrator.Application.StructuredOutputs;
using AgentOrchestrator.Domain.Enums;

namespace AgentOrchestrator.UnitTests.Application;

public class StructuredOutputParserTests
{
    private static readonly StructuredOutputValidationContext Context = new(6);

    [Fact]
    public void Parses_json_wrapped_in_fences_and_prose()
    {
        const string raw = """
            Sure! Here it is:
            ```json
            {"reasoning":["ok"],"verdict":"revision_requested","score":5,
             "issues":[{"severity":"high","description":"No {braces} issue","suggestion":"Fix"}],
             "feedback":"Please fix."}
            ```
            """;

        var result = StructuredOutputParser.Parse<ReviewOutput>(raw, Context);

        Assert.True(result.IsSuccess, string.Join(", ", result.Errors));
        Assert.Equal(ReviewVerdict.RevisionRequested, result.Value!.Verdict);
        Assert.Equal(IssueSeverity.High, result.Value.Issues[0].Severity);
    }

    [Fact]
    public void Reports_semantic_validation_errors()
    {
        const string raw = """{"reasoning":[],"verdict":"approved","score":14,"issues":[],"feedback":""}""";
        var result = StructuredOutputParser.Parse<ReviewOutput>(raw, Context);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("score", StringComparison.Ordinal));
        Assert.Contains(result.Errors, e => e.Contains("feedback", StringComparison.Ordinal));
    }

    [Fact]
    public void Reports_missing_required_properties()
    {
        var result = StructuredOutputParser.Parse<AgentWorkOutput>("""{"summary":"x"}""", Context);
        Assert.False(result.IsSuccess);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void Plan_validation_rejects_forward_dependencies()
    {
        const string raw = """
            {"reasoning":[],"summary":"s","tasks":[
              {"id":"t1","role":"architect","title":"A","instruction":"i","dependsOn":["t2"],"requiresHumanApproval":false},
              {"id":"t2","role":"researcher","title":"B","instruction":"i","dependsOn":[],"requiresHumanApproval":false}]}
            """;

        var result = StructuredOutputParser.Parse<ExecutionPlanOutput>(raw, Context);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("EARLIER", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no json here")]
    [InlineData("{\"unterminated\": ")]
    public void Rejects_responses_without_a_complete_object(string raw)
    {
        Assert.False(StructuredOutputParser.Parse<ReviewOutput>(raw, Context).IsSuccess);
    }

    [Fact]
    public void Every_schema_is_valid_json()
    {
        foreach (var schema in new[] { ExecutionPlanOutput.Schema, AgentWorkOutput.Schema, ReviewOutput.Schema, FinalReportOutput.Schema })
        {
            using var document = System.Text.Json.JsonDocument.Parse(schema.JsonSchema);
            Assert.Equal("object", document.RootElement.GetProperty("type").GetString());
            Assert.False(document.RootElement.GetProperty("additionalProperties").GetBoolean());
        }
    }
}
