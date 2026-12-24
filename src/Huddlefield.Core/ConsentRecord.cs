namespace Huddlefield.Core;

/// <summary>
/// One consent record for a person in a workspace. Records are never edited: a change or a withdrawal is a newer
/// record, and the newest one is the person's current consent.
/// </summary>
/// <param name="Id">Stable id in the store.</param>
/// <param name="PersonId">Whose consent it is.</param>
/// <param name="Method">How it came about; also its evidence level.</param>
/// <param name="Scopes">What they agreed to; empty for a withdrawal.</param>
/// <param name="GivenOn">When the person agreed or withdrew, as the coach recorded it.</param>
/// <param name="RecordedAt">When it was entered, in UTC; orders the records.</param>
/// <param name="RecordedBy">Who entered it (the coach's user name).</param>
/// <param name="TemplateVersion">The form template a signed form was made from, e.g. v1.</param>
/// <param name="FileSha256">SHA-256 of the signed file, lower-case hex.</param>
/// <param name="FileName">The signed file's original name; the copy is stored by hash.</param>
/// <param name="Statement">Verbal: what the person said. Withdrawal: the coach's note, if any. Coach-attested: the
/// source, i.e. the agreement and its date (ADR 0008).</param>
public sealed record ConsentRecord(
    Guid Id,
    Guid PersonId,
    ConsentMethod Method,
    IReadOnlySet<ConsentScope> Scopes,
    DateOnly GivenOn,
    DateTimeOffset RecordedAt,
    string RecordedBy,
    string? TemplateVersion,
    string? FileSha256,
    string? FileName,
    string? Statement);
