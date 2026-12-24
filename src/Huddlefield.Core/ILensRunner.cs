namespace Huddlefield.Core;

/// <summary>
/// Runs one lens on a redacted session with a model; implemented in Huddlefield.Llm. Takes only a
/// <see cref="RedactedSession"/>, so names cannot reach a model (rule 2).
/// </summary>
public interface ILensRunner
{
    /// <summary>Returns schema-valid findings or an inconclusive result; evidence is checked by the pipeline.</summary>
    Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken);
}
