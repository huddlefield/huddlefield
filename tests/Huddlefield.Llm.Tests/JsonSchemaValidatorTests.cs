using System.Text.Json;

namespace Huddlefield.Llm.Tests;

public class JsonSchemaValidatorTests
{
    private const string Schema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["findings", "score"],
          "properties": {
            "findings": {
              "type": "array",
              "minItems": 1,
              "maxItems": 2,
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["code", "evidence"],
                "properties": {
                  "code": { "type": "string", "enum": ["move", "follow"] },
                  "evidence": { "type": "array", "minItems": 1, "items": { "type": "string" } },
                  "rationale": { "type": "string", "minLength": 2, "maxLength": 5, "description": "Why." }
                }
              }
            },
            "score": { "type": "integer", "minimum": 0, "maximum": 10 },
            "ratio": { "type": "number" },
            "flag": { "type": "boolean" }
          }
        }
        """;

    private static IReadOnlyList<string> Validate(string instance) =>
        JsonSchemaValidator.Validate(Parse(Schema), Parse(instance));

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ValidInstance_HasNoErrors()
    {
        var errors = Validate("""
            {"findings":[{"code":"move","evidence":["u0001"],"rationale":"ok"}],"score":3,"ratio":0.5,"flag":true}
            """);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("""{"findings":[{"code":"move","evidence":["u0001"]}]}""", "$: missing required property 'score'")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u0001"]}],"score":1,"extra":1}""", "$: property 'extra' is not allowed")]
    [InlineData("""{"findings":"none","score":1}""", "$.findings: expected array, found string")]
    [InlineData("""{"findings":[{"code":"lead","evidence":["u0001"]}],"score":1}""", "$.findings[0].code: 'lead' is not one of move, follow")]
    [InlineData("""{"findings":[],"score":1}""", "$.findings: expected at least 1 item(s), found 0")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]},{"code":"move","evidence":["u1"]},{"code":"move","evidence":["u1"]}],"score":1}""", "$.findings: expected at most 2 item(s), found 3")]
    [InlineData("""{"findings":[{"code":"move","evidence":[]}],"score":1}""", "$.findings[0].evidence: expected at least 1 item(s), found 0")]
    [InlineData("""{"findings":[{"code":"move","evidence":[7]}],"score":1}""", "$.findings[0].evidence[0]: expected string, found number")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"],"rationale":"toolong"}],"score":1}""", "$.findings[0].rationale: expected at most 5 character(s), found 7")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"],"rationale":"x"}],"score":1}""", "$.findings[0].rationale: expected at least 2 character(s), found 1")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":1.5}""", "$.score: expected integer, found number")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":-1}""", "$.score: expected a value of at least 0, found -1")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":11}""", "$.score: expected a value of at most 10, found 11")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":1,"ratio":"high"}""", "$.ratio: expected number, found string")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":1,"flag":null}""", "$.flag: expected boolean, found null")]
    [InlineData("""{"findings":[{"code":"move","evidence":["u1"]}],"score":1,"ratio":1e400}""", "$.ratio: number 1e400 is out of range")]
    public void InvalidInstance_ReportsPathAndReason(string instance, string expectedError)
    {
        var errors = Validate(instance);

        Assert.Equal([expectedError], errors);
    }

    [Fact]
    public void SeveralProblems_AreAllReported()
    {
        var errors = Validate("""{"findings":[{"code":"lead","evidence":[]}],"score":"x"}""");

        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void SupportedSchema_IsAccepted()
    {
        JsonSchemaValidator.EnsureSupported(Parse(Schema));
    }

    [Theory]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"oneOf":[{"type":"string"}]}}}""", "$.properties.a: keyword 'oneOf' is not supported")]
    [InlineData("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","pattern":"^u"}}}""", "$.properties.a: keyword 'pattern' is not supported")]
    [InlineData("""{"$ref":"#/x"}""", "$: keyword '$ref' is not supported")]
    [InlineData("""{"type":"object","properties":{}}""", "$: objects must set \"additionalProperties\": false")]
    [InlineData("""{"type":["string","null"]}""", "$: 'type' must be a single type name")]
    [InlineData("""{"type":"date"}""", "$: unknown type 'date'")]
    [InlineData("""{"type":"array"}""", "$: arrays must define 'items'")]
    [InlineData("""{"type":"object","additionalProperties":false,"required":["b"],"properties":{"a":{"type":"string"}}}""", "$: required property 'b' is not defined in 'properties'")]
    public void UnsupportedSchema_IsRejected(string schema, string expectedMessage)
    {
        var ex = Assert.Throws<ArgumentException>(() => JsonSchemaValidator.EnsureSupported(Parse(schema)));

        Assert.Contains(expectedMessage, ex.Message, StringComparison.Ordinal);
    }
}
