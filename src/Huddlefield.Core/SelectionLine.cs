namespace Huddlefield.Core;

/// <summary>One redacted line of the meeting just analysed, as evidence the selection call may cite (rule 2).</summary>
/// <param name="Id">Utterance id.</param>
/// <param name="Speaker">The speaker's pseudonym.</param>
/// <param name="Text">Redacted text.</param>
public sealed record SelectionLine(string Id, string Speaker, string Text);
