namespace VSCSExtension.Core.Coordination;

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
/// <param name="Keys">The keys. After <see cref="DirectAccessPlacement.Place"/>, every key has its position.</param>
public sealed record DirectAccessTab(string Id, string Label, int Rows, int Columns, IReadOnlyList<DirectAccessKey> Keys);

/// <summary>
/// Arranges the lines into direct access tabs. The vatSys provider's layout makes a tab of each of vatSys's own VSCS
/// pages; a layout from the config file can put each key at a fixed position instead.
/// </summary>
public interface IDirectAccessLayout
{
    /// <summary>
    /// The tabs for these lines. A key may leave out its position, to take the next free cell, and a line may be on
    /// more than one tab or none. A key for a line that is not in <paramref name="lines"/> is left out.
    /// </summary>
    IReadOnlyList<DirectAccessTab> GetTabs(IReadOnlyList<CoordinationLine> lines);
}

/// <summary>
/// One tab of each page of vatSys's own VSCS: COORD for the hotlines and coldlines, and MONITOR for the monitor
/// lines, in the order vatSys has them. A page with no lines has no tab.
/// </summary>
public sealed class VatSysPagesLayout : IDirectAccessLayout
{
    /// <summary>The rows of each tab's grid.</summary>
    public const int Rows = 6;

    /// <summary>The columns of each tab's grid.</summary>
    public const int Columns = 5;

    public IReadOnlyList<DirectAccessTab> GetTabs(IReadOnlyList<CoordinationLine> lines)
    {
        var tabs = new List<DirectAccessTab>();
        Add("coord", "COORD", l => l.Type is LineType.Hotline or LineType.Coldline);
        Add("monitor", "MONITOR", l => l.Type is LineType.MonitorIn or LineType.MonitorOut);
        return tabs;

        void Add(string id, string label, Func<CoordinationLine, bool> onPage)
        {
            var keys = lines.Where(onPage).Select(l => new DirectAccessKey(l.Key)).ToList();
            if (keys.Count > 0)
            {
                tabs.Add(new DirectAccessTab(id, label, Rows, Columns, keys));
            }
        }
    }
}

/// <summary>
/// Gives every key of a layout's tabs its cell, so the UI only draws them.
/// </summary>
public static class DirectAccessPlacement
{
    /// <summary>
    /// Leaves out keys for lines that are not here, and keys at a cell outside the grid or already taken. Then puts
    /// each key without a position in the next free cell, down each column and then across, as the vacs client fills
    /// its direct access pages. When a tab's grid is full, the rest go on to more tabs after it ("COORD 2", ...).
    /// </summary>
    public static IReadOnlyList<DirectAccessTab> Place(
        IReadOnlyList<DirectAccessTab> tabs,
        IReadOnlyList<CoordinationLine> lines)
    {
        var present = new HashSet<LineKey>(lines.Select(l => l.Key));
        var placed = new List<DirectAccessTab>();

        foreach (var tab in tabs)
        {
            var rows = Math.Max(tab.Rows, 1);
            var columns = Math.Max(tab.Columns, 1);
            var keys = tab.Keys.Where(k => present.Contains(k.Line)).ToList();

            // The first page keeps the fixed keys; the others only take keys that did not fit
            var page = new List<DirectAccessKey>();
            var taken = new bool[rows, columns];
            foreach (var key in keys.Where(k => k.Row is not null && k.Column is not null))
            {
                int row = key.Row!.Value, column = key.Column!.Value;
                if (row < 0 || row >= rows || column < 0 || column >= columns || taken[row, column])
                {
                    continue;
                }

                taken[row, column] = true;
                page.Add(key with { Row = row, Column = column });
            }

            var waiting = new Queue<DirectAccessKey>(keys.Where(k => k.Row is null || k.Column is null));
            var number = 1;
            while (true)
            {
                for (var cell = 0; cell < rows * columns && waiting.Count > 0; cell++)
                {
                    int row = cell % rows, column = cell / rows;
                    if (!taken[row, column])
                    {
                        taken[row, column] = true;
                        page.Add(waiting.Dequeue() with { Row = row, Column = column });
                    }
                }

                placed.Add(number == 1
                    ? tab with { Rows = rows, Columns = columns, Keys = page }
                    : tab with { Id = $"{tab.Id}-{number}", Label = $"{tab.Label} {number}", Rows = rows, Columns = columns, Keys = page });

                if (waiting.Count == 0)
                {
                    break;
                }

                number++;
                page = [];
                taken = new bool[rows, columns];
            }
        }

        return placed;
    }
}
