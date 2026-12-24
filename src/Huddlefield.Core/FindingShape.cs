namespace Huddlefield.Core;

/// <summary>What a lens's findings are (lens.json <c>findings</c>), which sets the evidence checks (rule 3).</summary>
public enum FindingShape
{
    /// <summary>Each finding codes one utterance, its first evidence; the default.</summary>
    Acts,

    /// <summary>
    /// Each finding codes an utterance's response to an earlier one by someone else: evidence is [reply, target, …]
    /// and participants exactly [replier, target's speaker], checked in code.
    /// </summary>
    Replies,
}
