namespace Huddlefield.Core;

/// <summary>
/// The remedy-selection call as data (ADR 0012): what to ask, of which model, under which output schema. Loaded from
/// <c>playbook/selection/</c> like the synthesis.
/// </summary>
/// <param name="Model">Model id: selection.json's model_tier looked up in lenses/models.json.</param>
/// <param name="Effort">low, medium, high or xhigh.</param>
/// <param name="SystemPrompt">The selection prompt.md.</param>
/// <param name="OutputSchema">The selection schema.json text.</param>
/// <param name="Version">selection.json <c>version</c>, bumped on any prompt or schema change.</param>
public sealed record SelectionDefinition(string Model, string Effort, string SystemPrompt, string OutputSchema, int Version);
