namespace SuperTia.Merge.Window;

/// <summary>
/// The course of the grid screen: all PLCs of one group next to each other. Part of <see cref="WindowFlow"/>; what
/// the squares mean is decided in <see cref="PlcGrid"/> (design of 1 December 2026, the grid). The grid only reads
/// the last reading: nothing here writes, and nothing here asks TIA Portal.
/// </summary>
public sealed partial class WindowFlow
{
    private PlcGrid? _grid;
    private IReadOnlyList<string> _gridDetail = Array.Empty<string>();

    /// <summary>The screen the grid came from: "Which PLC has the change?" or the start screen.</summary>
    private WindowState _gridFrom = WindowState.Start;

    /// <summary>True when PLCs were read and no job runs: then the grid can be shown from the start screen and from "Which PLC has the change?". A reading without any PLC has nothing to show.</summary>
    public bool CanShowGrid => !IsBusy && _snapshot != null && _snapshot.Plcs.Count > 0 && (State == WindowState.Start || State == WindowState.Pick);

    /// <summary>The group the grid shows.</summary>
    public string GridGroup { get; private set; } = "";

    /// <summary>Whether the objects that are the same on every PLC are shown too.</summary>
    public bool GridAlsoSame { get; private set; }

    public IReadOnlyList<GridColumn> GridColumns => _grid?.Columns ?? Array.Empty<GridColumn>();

    /// <summary>The rows of the grid as it stands: only the objects that differ, or all of them with the tick box.</summary>
    public IReadOnlyList<GridRow> GridRows => _grid?.Shown(GridAlsoSame) ?? Array.Empty<GridRow>();

    /// <summary>How many objects are the same on every PLC: shown only with the tick box.</summary>
    public int GridHidden => _grid?.Hidden ?? 0;

    /// <summary>How many objects the group has, shown or not.</summary>
    public int GridObjectCount => _grid?.Rows.Count ?? 0;

    /// <summary>The sentences under the grid for the square he clicked; empty before the first click and after another group is shown.</summary>
    public IReadOnlyList<string> GridDetail => _gridDetail;

    /// <summary>The PLC with the change, when it is a PLC of the group that is shown; else empty.</summary>
    public string GridChosenPlc => Source != null && Same(Source.Family, GridGroup) ? Source.Plc : "";

    /// <summary>The other groups of the reading, with how many of their PLCs differ from the others (as "Which PLC has the change?" counts it).</summary>
    public IReadOnlyList<(string Family, int DifferingPlcs)> OtherGridGroups =>
        _snapshot == null ? new List<(string, int)>()
            : _snapshot.Families.Where(f => !Same(f, GridGroup)).Select(f => (f, Candidates.Count(c => Same(c.Family, f)))).ToList();

    /// <summary>
    /// Shows the grid. Opened on "Which PLC has the change?" it is the group listed there; opened on the start
    /// screen the first group of the reading (or that of the PLC that was chosen before).
    /// </summary>
    public void ShowGrid()
    {
        if (!CanShowGrid) return;
        _gridFrom = State == WindowState.Pick ? WindowState.Pick : WindowState.Start;
        var families = _snapshot!.Families;
        ShowGridOf(families.FirstOrDefault(f => Same(f, GroupName)) ?? families.FirstOrDefault() ?? "");
    }

    /// <summary>He clicked Show at another group of the reading.</summary>
    public void ShowGridGroup(string family)
    {
        if (IsBusy || State != WindowState.Grid || _snapshot == null) return;
        if (!_snapshot.Families.Any(f => Same(f, family))) return;
        ShowGridOf(family);
    }

    private void ShowGridOf(string family)
    {
        GridGroup = family;
        _grid = PlcGrid.Build(FamilyOf(family), _snapshot!);
        _gridDetail = Array.Empty<string>();
        Error = "";
        State = WindowState.Grid;
        Touch();
    }

    /// <summary>The tick box: also the objects that are the same on every PLC. It stays as he left it in this run.</summary>
    public void TickGridAlsoSame(bool on)
    {
        if (IsBusy || State != WindowState.Grid) return;
        GridAlsoSame = on;
        Touch();
    }

    /// <summary>
    /// The sentences under the grid for one square; the grid stays. A row is known by its number among the rows
    /// shown (as the screen numbers them), not by its name: two objects can have one name.
    /// </summary>
    public void ClickGridSquare(int row, string plc)
    {
        if (IsBusy || State != WindowState.Grid || _grid == null) return;
        _gridDetail = GridSays(row, plc);
        Error = "";
        Touch();
    }

    /// <summary>The sentences for one square of the grid as it stands, without changing anything (for what the mouse rests on). Row: its number among the rows shown.</summary>
    public IReadOnlyList<string> GridSays(int row, string plc)
    {
        var gridRow = _grid != null && row >= 0 && row < GridRows.Count ? GridRows[row] : null;
        var column = _grid?.Column(plc);
        return gridRow == null || column == null ? Array.Empty<string>() : _grid!.Describe(gridRow, column);
    }

    /// <summary>
    /// He clicked a column: as clicking that PLC on "Which PLC has the change?". It can when it differs from the
    /// others and nothing on it is not compiled: then it is the PLC with the change and the window goes to that
    /// screen. Else the grid stays and Error says why.
    /// </summary>
    public void ClickGridColumn(string plc)
    {
        if (IsBusy || State != WindowState.Grid || _grid == null) return;
        var candidate = Candidates.FirstOrDefault(c => Same(c.Plc, plc));
        if (candidate == null)
        {
            // The count is that of the grid: it is the group the column is in.
            var notCompiled = _grid.Column(plc)?.NotCompiled ?? 0;
            Error = notCompiled > 0
                ? NotCompiledNotice(plc, notCompiled)
                : Candidates.Count == 0
                    ? (_grid.Shown(alsoSame: false).Count > 0
                        // The grid shows differences, but none that a copy can do anything with: an object that only some PLCs
                        // have, or equally many versions of an object.
                        ? "There is nothing to copy: Super Tia found no difference it can copy."
                            + " An object that only some PLCs have is not copied to the PLCs that lack it."
                        : "All PLCs are the same. There is nothing to copy.")
                    : plc + " has exactly the same objects as the other " + Count(Math.Max(0, _grid.Columns.Count - 1), "PLC") + ". There is nothing to copy from it.";
            Touch();
            return;
        }
        var refusal = PickRefusal(candidate);
        if (refusal != null)
        {
            Error = refusal;
            Touch();
            return;
        }
        Source = candidate;
        Error = "";
        State = WindowState.Pick;
        Touch();
    }
}
