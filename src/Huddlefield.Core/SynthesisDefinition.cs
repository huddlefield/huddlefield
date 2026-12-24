namespace Huddlefield.Core;

/// <summary>
/// The synthesis call as data (ADR 0010): what to ask, of which model, under which output schema. Loaded from the
/// <c>synthesis/</c> folder like a lens, but it reads lens results, not a transcript.
/// </summary>
/// <param name="Model">Model id: synthesis.json's model_tier looked up in lenses/models.json.</param>
/// <param name="Effort">low, medium, high or xhigh.</param>
/// <param name="SystemPrompt">The synthesis prompt.md.</param>
/// <param name="OutputSchema">The synthesis schema.json text.</param>
/// <param name="Version">synthesis.json <c>version</c>, bumped on any prompt or schema change; shown in the report.</param>
public sealed record SynthesisDefinition(string Model, string Effort, string SystemPrompt, string OutputSchema, int Version);
