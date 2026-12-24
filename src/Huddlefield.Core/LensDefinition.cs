namespace Huddlefield.Core;

/// <summary>
/// A lens as data (ADR 0005): what to ask, of which model, under which output schema. One generic runner
/// runs every lens; adding a lens adds a folder under <c>lenses/</c>, not code.
/// </summary>
/// <param name="Id">Lens id from lens.json (e.g. action-modes).</param>
/// <param name="Model">Model id: lens.json's model_tier looked up in lenses/models.json, or the run's --model.</param>
/// <param name="Effort">Effort from lens.json: low, medium, high or xhigh.</param>
/// <param name="SystemPrompt">The lens prompt.md.</param>
/// <param name="OutputSchema">The lens schema.json text; findings follow the lens-authoring contract.</param>
/// <param name="Requirements">What a session needs before this lens can run.</param>
/// <param name="Framework">The framework name from lens.json, used as the report heading.</param>
/// <param name="Codes">The codes the schema allows, in schema order; the report shows a column for each, even unused.</param>
/// <param name="ConsentScope">The consent every speaker needs before this lens runs (lens.json <c>consent_scope</c>, rule 5).</param>
/// <param name="Version">lens.json <c>version</c>, bumped on any prompt or schema change; stored with each result so
/// trends stay comparable.</param>
/// <param name="Views">lens.json <c>views</c> in render order (ADR 0009); null gives the code table and finding list.</param>
/// <param name="Patterns">lens.json <c>patterns</c>: ids of the <see cref="PatternDetectors"/> the lens opts into; null
/// for none.</param>
/// <param name="Shape">lens.json <c>findings</c>: acts (the default) or replies, which the pipeline checks for a valid
/// target (rule 3).</param>
/// <param name="Chunking">lens.json <c>chunking</c>: how a long session is split into calls (M4 Step 7); null sends
/// every session whole.</param>
/// <param name="Citation">lens.json <c>citation</c>: the source for the framework; null when not loaded from a file.</param>
public sealed record LensDefinition(
    string Id,
    string Model,
    string Effort,
    string SystemPrompt,
    string OutputSchema,
    LensRequirements Requirements,
    string Framework,
    IReadOnlyList<string> Codes,
    ConsentScope ConsentScope,
    int Version,
    IReadOnlyList<LensView>? Views = null,
    IReadOnlyList<string>? Patterns = null,
    FindingShape Shape = FindingShape.Acts,
    LensChunking? Chunking = null,
    string? Citation = null)
{
    /// <summary>The layout of a lens without <c>views</c>.</summary>
    public static IReadOnlyList<LensView> DefaultViews { get; } = [LensView.CodeTable, LensView.FindingList];

    public IReadOnlyList<LensView> Views { get; init; } = Views ?? DefaultViews;

    public IReadOnlyList<string> Patterns { get; init; } = Patterns ?? [];
}
