namespace Huddlefield.Store;

/// <summary>
/// One numbered schema change, from <c>Migrations/NNNN_name.sql</c> (ADR 0006).
/// </summary>
/// <param name="Number">Its position in the sequence, from 1 with no gaps.</param>
/// <param name="Name">The file name's short name, e.g. <c>workspace_people</c>.</param>
/// <param name="Sql">The script; it may hold several statements.</param>
internal sealed record Migration(int Number, string Name, string Sql);
