using System.Text.Json;

namespace Huddlefield.Llm.Tests;

public class CheckedJsonTests
{
    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["version"],
          "properties": { "version": { "type": "integer", "minimum": 1 } }
        }
        """).RootElement.Clone();

    [Fact]
    public void ValidJson_ReturnsTheValue_AndNoProblem()
    {
        var result = CheckedJson.Read("""{ "version": 2 }""", Schema, "lens.json", "the lens manifest schema");

        Assert.Null(result.Problem);
        Assert.Equal(2, result.Value.GetProperty("version").GetInt32());
    }

    [Fact]
    public void CommentsAndTrailingCommas_AreAllowed()
    {
        var result = CheckedJson.Read("""{ /* kept simple */ "version": 3, }""", Schema, "lens.json", "the lens manifest schema");

        Assert.Null(result.Problem);
    }

    [Fact]
    public void BrokenJson_SaysWhichFileAndWhy()
    {
        var result = CheckedJson.Read("{ \"version\": ", Schema, "synthesis.json", "its schema");

        Assert.StartsWith("synthesis.json is not valid JSON: ", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void SchemaMismatch_NamesTheSchema_AndListsEveryProblem()
    {
        var result = CheckedJson.Read("""{ "version": 0, "extra": true }""", Schema, "catalog.json", "the model catalog schema");

        Assert.StartsWith("catalog.json does not match the model catalog schema:\n- ", result.Problem, StringComparison.Ordinal);
        Assert.Contains("extra", result.Problem, StringComparison.Ordinal);
        Assert.Contains("version", result.Problem, StringComparison.Ordinal);
    }
}
