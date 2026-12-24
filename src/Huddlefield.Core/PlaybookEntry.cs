namespace Huddlefield.Core;

/// <summary>
/// One reviewed playbook entry (ADR 0012), read from <c>playbook/&lt;id&gt;.json</c>: when it applies, what a coach
/// could try, and how the next session shows whether it helped. Remedies come only from here, never from a model.
/// </summary>
/// <param name="Id">Lowercase-hyphen id; equals the file name and is stored with every suggestion made from it.</param>
/// <param name="Version">Bumped on any change to the trigger, remedies or check, so stored suggestions stay comparable.</param>
/// <param name="Name">The pattern's name, e.g. "Untested agreement".</param>
/// <param name="Description">One sentence of behaviour, given to the remedy-selection call.</param>
/// <param name="Framework">The theory the entry comes from.</param>
/// <param name="Citation">The source for the framework and its remedies.</param>
/// <param name="Trigger">The condition code matches against stored data.</param>
/// <param name="Remedies">The remedies the selection call may pick from, in file order.</param>
/// <param name="SuccessCheck">What the next session is measured on.</param>
public sealed record PlaybookEntry(
    string Id,
    int Version,
    string Name,
    string Description,
    string Framework,
    string Citation,
    PlaybookTrigger Trigger,
    IReadOnlyList<Remedy> Remedies,
    SuccessCheck SuccessCheck);
