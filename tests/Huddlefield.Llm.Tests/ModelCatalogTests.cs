namespace Huddlefield.Llm.Tests;

public class ModelCatalogTests
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");

    [Fact]
    public void ShippedCatalog_HasTheCurrentClaudeModels()
    {
        var catalog = ModelCatalog.Load(LensesRoot);

        Assert.Equal(
            [new ModelEntry("haiku", "anthropic", "claude-haiku-5-5"), new ModelEntry("sonnet", "anthropic", "claude-sonnet-5-5"), new ModelEntry("opus", "anthropic", "claude-opus-5-5")],
            catalog.Models);
        Assert.Equal("haiku, sonnet, opus", catalog.Names);
    }

    [Theory]
    [InlineData("opus", "claude-opus-5-5")]
    [InlineData(" Sonnet ", "claude-sonnet-5-5")]
    public void Find_IgnoresCaseAndSpace(string name, string id) => Assert.Equal(id, ModelCatalog.Load(LensesRoot).Find(name)!.Id);

    [Fact]
    public void Find_UnknownName_IsNull() => Assert.Null(ModelCatalog.Load(LensesRoot).Find("gpt-5"));

    [Fact]
    public void RepositorySchema_IsTheOneTheCatalogUses() =>
        Assert.Equal(File.ReadAllText(Path.Combine(LensesRoot, "models.schema.json")), ModelCatalog.SchemaText);

    [Theory]
    [InlineData("""{ "models": [ { "name": "x", "provider": "openai", "id": "gpt-5" } ] }""", "provider")]
    [InlineData("""{ "models": [] }""", "at least 1")]
    [InlineData("""{ "models": [ { "name": "x", "id": "y" } ] }""", "provider")]
    [InlineData("""{ "models": [ { "name": "Big Model", "provider": "anthropic", "id": "y" } ] }""", "lower-case")]
    [InlineData("""{ "models": [ { "name": "a", "provider": "anthropic", "id": "y" }, { "name": "a", "provider": "anthropic", "id": "z" } ] }""", "more than once")]
    [InlineData("""{ "models": [ { "name": "a", "provider": "anthropic", "id": "  " } ] }""", "empty id")]
    [InlineData("""{ "models": """, "not valid JSON")]
    public void InvalidCatalog_FailsWithTheReason(string json, string reason)
    {
        var ex = Assert.Throws<InvalidDataException>(() => ModelCatalog.Parse(json, "models.json"));

        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingCatalog_Fails()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ModelCatalog.Load(Path.Combine(LensesRoot, "nope")));

        Assert.Contains("Model catalog not found", ex.Message, StringComparison.Ordinal);
    }
}
