using Huddlefield.Core;

namespace Huddlefield.Llm;

/// <summary>
/// List prices in USD per million tokens, by the model's name in <c>lenses/models.json</c> (model ids live only there),
/// from platform.claude.com/docs/en/about-claude/pricing on 2026-12-27. The cost cap of <see cref="QuestionRunner"/>
/// depends on them: when a model's id or price changes, check them again (a test pins the ids they were checked for).
/// </summary>
public static class ModelPrices
{
    private const decimal CacheWriteFactor = 1.25m;

    private static readonly Dictionary<string, Price> PerMillion = new(StringComparer.Ordinal)
    {
        ["haiku"] = new(0.10m, 0.50m, CacheReadFactor: 0.10m, LongPromptTokens: 100_000, LongPromptFactor: 5m),
        ["sonnet"] = new(2m, 10m, CacheReadFactor: 0.05m),
        ["opus"] = new(4m, 20m, CacheReadFactor: 0.05m),
    };

    public static bool Knows(string modelName) => PerMillion.ContainsKey(modelName);

    /// <summary>What one call cost, or null when there is no price for the model.</summary>
    public static decimal? CallCost(string modelName, LensUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return Cost(modelName, usage) is { } cost
            ? cost * (usage.InputTokens > PerMillion[modelName].LongPromptTokens ? PerMillion[modelName].LongPromptFactor : 1m)
            : null;
    }

    /// <summary>What several calls cost together, or null when there is no price for the model. A sum can't show whether
    /// one prompt was long, so this assumes none was (haiku costs more above 100,000 tokens).</summary>
    public static decimal? Cost(string modelName, LensUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if (!PerMillion.TryGetValue(modelName, out var price))
        {
            return null;
        }

        var plainInput = usage.InputTokens - usage.CacheReadTokens - usage.CacheWriteTokens;
        var input = plainInput + (usage.CacheReadTokens * price.CacheReadFactor) + (usage.CacheWriteTokens * CacheWriteFactor);
        return ((input * price.Input) + (usage.OutputTokens * price.Output)) / 1_000_000m;
    }

    private sealed record Price(
        decimal Input, decimal Output, decimal CacheReadFactor, long LongPromptTokens = long.MaxValue, decimal LongPromptFactor = 1m);
}
