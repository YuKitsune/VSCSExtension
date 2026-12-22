namespace VSCSExtension.Core.Coordination.Messages;

/// <summary>
/// A line's key on a direct access tab.
/// </summary>
/// <param name="Line">The line.</param>
/// <param name="Row">The key's row, from 0 at the top. With <paramref name="Column"/>, a fixed position; null to take
/// the next free cell.</param>
/// <param name="Column">The key's column, from 0 at the left.</param>
public sealed record DirectAccessKey(LineKey Line, int? Row = null, int? Column = null);

/// <summary>
/// A page of direct access keys, chosen by its tab: a grid of <paramref name="Rows"/> by <paramref name="Columns"/>
/// cells, some of which hold a line's key.
/// </summary>
/// <param name="Id">The tab's ID, stable while the layout does not change.</param>
/// <param name="Label">The tab's label, e.g. "COORD".</param>
/// <param name="Rows">The rows of the grid.</param>
/// <param name="Columns">The columns of the grid.</param>
/// <param name="Keys">The keys. After DirectAccessPlacement.Place, every key has its position.</param>
public sealed record DirectAccessTab(string Id, string Label, int Rows, int Columns, IReadOnlyList<DirectAccessKey> Keys);
