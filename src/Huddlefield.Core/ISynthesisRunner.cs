namespace Huddlefield.Core;

/// <summary>
/// Makes the synthesis call (ADR 0010); implemented in Huddlefield.Llm. Takes only a <see cref="SynthesisInput"/>, which
/// holds pseudonyms and validated results, never names or the transcript (rule 2).
/// </summary>
public interface ISynthesisRunner
{
    /// <summary>Returns schema-valid observations or an inconclusive or failed result; evidence is checked by the
    /// pipeline.</summary>
    Task<SynthesisResult> RunAsync(SynthesisDefinition synthesis, SynthesisInput input, CancellationToken cancellationToken);
}
