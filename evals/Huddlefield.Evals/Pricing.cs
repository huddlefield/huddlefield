namespace Huddlefield.Evals;

/// <summary>
/// List prices in USD per million tokens as of November 2026 (check before trusting a cost), by the model's name in <c>lenses/models.json</c> (model ids live only
/// there). Only for the cost estimate an eval run prints; a cache read costs 0.1× and a cache write 1.25× the input.
/// </summary>
internal static class Pricing
{
    private static readonly Dictionary<string, (decimal Input, decimal Output)> PerMillion = new(StringComparer.Ordinal)
    {
        ["haiku"] = (0.10m, 0.50m),
        ["sonnet"] = (2m, 10m),
        ["opus"] = (4m, 20m),
    };

    /// <summary>The estimated cost, or null when there is no price for the model.</summary>
    public static decimal? Cost(string modelName, long input, long output, long cacheRead, long cacheWrite) =>
        PerMillion.TryGetValue(modelName, out var price)
            ? ((input + (cacheRead * 0.1m) + (cacheWrite * 1.25m)) * price.Input + (output * price.Output)) / 1_000_000m
            : null;
}
