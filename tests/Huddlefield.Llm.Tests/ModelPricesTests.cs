using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

public sealed class ModelPricesTests
{
    [Fact]
    public void Prices_WereCheckedForExactlyTheShippedModels()
    {
        // The $1.00 limit of `ask` depends on the prices: when an id here changes, check ModelPrices against
        // platform.claude.com/docs/en/about-claude/pricing first, then change this list.
        var shipped = ModelCatalog.Load(Path.Combine(AppContext.BaseDirectory, "lenses")).Models;

        Assert.Equal(["haiku=claude-haiku-5-5", "sonnet=claude-sonnet-5-5", "opus=claude-opus-5-5"], shipped.Select(m => $"{m.Name}={m.Id}"));
        Assert.All(shipped, m => Assert.True(ModelPrices.Knows(m.Name)));
    }

    [Theory]
    [InlineData("sonnet", 1_000_000, 0, 0, 0, 2.00)]
    [InlineData("sonnet", 1_000_000, 1_000_000, 0, 0, 0.10)]
    [InlineData("sonnet", 1_000_000, 0, 1_000_000, 0, 2.50)]
    [InlineData("opus", 0, 0, 0, 1_000_000, 20.00)]
    [InlineData("opus", 1_000_000, 1_000_000, 0, 0, 0.20)]
    [InlineData("haiku", 100_000, 0, 0, 1_000_000, 0.51)]
    [InlineData("haiku", 100_001, 0, 100_001, 0, 0.062500625)]
    public void CallCost_FollowsThePriceList(string model, long input, long read, long write, long output, double expected) =>
        Assert.Equal((decimal)expected, ModelPrices.CallCost(model, new LensUsage(input, read, write, output)));

    [Fact]
    public void AnUnknownModel_HasNoCost()
    {
        Assert.False(ModelPrices.Knows("fable"));
        Assert.Null(ModelPrices.Cost("fable", new LensUsage(1, 0, 0, 1)));
        Assert.Null(ModelPrices.CallCost("fable", new LensUsage(1, 0, 0, 1)));
    }
}
