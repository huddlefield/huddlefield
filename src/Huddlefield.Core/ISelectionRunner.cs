namespace Huddlefield.Core;

/// <summary>
/// Makes the remedy-selection call (ADR 0012); implemented in Huddlefield.Llm. Takes only a <see cref="SelectionInput"/>,
/// which holds pseudonyms and redacted lines, never names (rule 2).
/// </summary>
public interface ISelectionRunner
{
    /// <summary>Returns a schema-valid answer or an inconclusive or failed result; ids and wording are checked by
    /// <see cref="RemedySelection.KeepSupported"/>.</summary>
    Task<SelectionResult> RunAsync(SelectionDefinition selection, SelectionInput input, CancellationToken cancellationToken);
}
