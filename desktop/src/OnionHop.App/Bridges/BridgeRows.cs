using Avalonia.Collections;
using Avalonia.Controls.Selection;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>
/// The lines of the list, in the order in which they are of use, and those that the user has chosen. Somebody may be reading
/// it, so nothing changes its place unless the page says that it may.
/// </summary>
internal sealed class BridgeRows(Func<OwnBridge, RowUi> look)
{
    /// <summary>From here on it is faster to fill the whole list again.</summary>
    private const int FewChanges = 50;

    private Dictionary<string, BridgeRow> _rows = [];

    public AvaloniaList<BridgeRow> Shown { get; } = [];

    public SelectionModel<BridgeRow> Chosen => field ??= new SelectionModel<BridgeRow>(Shown) { SingleSelect = false };

    public IEnumerable<OwnBridge> ChosenBridges => Chosen.SelectedItems.OfType<BridgeRow>().Select(row => row.Bridge);

    /// <param name="bridges">What the list has now.</param>
    /// <param name="isInUse">Whether the connection goes through this one.</param>
    /// <param name="mayMove">Nobody reads the list right now. Otherwise new lines come on top and the others keep their order.</param>
    public void Show(IEnumerable<OwnBridge> bridges, Func<OwnBridge, bool> isInUse, bool mayMove)
    {
        var before = _rows;
        _rows = [];
        foreach (var bridge in bridges)
        {
            var row = before.GetValueOrDefault(bridge.Identity) ?? new BridgeRow(bridge, look);
            if (!row.Bridge.Equals(bridge)) row.Bridge = bridge;
            _rows[bridge.Identity] = row;
        }

        var shown = Shown.ToHashSet();
        Place(mayMove
            ? [.. _rows.Values.OrderBy(row => RankOf(row.Bridge, isInUse))]
            : [.. _rows.Values.Where(row => !shown.Contains(row)), .. Shown.Where(row => _rows.GetValueOrDefault(row.Bridge.Identity) == row)]);
    }

    public void Choose(IEnumerable<string> identities)
    {
        var chosen = identities.ToHashSet();
        Mark(row => chosen.Contains(row.Bridge.Identity));
    }

    public void Refresh()
    {
        foreach (var row in _rows.Values) row.Refresh();
    }

    public void Refresh(string identity) => _rows.GetValueOrDefault(identity)?.Refresh();

    /// <summary>The one in use on top (#56, #69), then those that answer, the fastest first. Silent ones stay, below the untested ones.</summary>
    private static (int Group, int Time) RankOf(OwnBridge bridge, Func<OwnBridge, bool> isInUse) => bridge switch
    {
        _ when isInUse(bridge) => (0, 0),
        _ when RowText.UsableLine(bridge) is null => (4, 0),
        { Test: null } => (2, 0),
        { Test.Worked: true } => (1, RowText.TimeOf(bridge) ?? int.MaxValue),
        _ => (3, 0),
    };

    private void Place(List<BridgeRow> next)
    {
        if (Shown.SequenceEqual(next)) return;
        var (now, later) = (Shown.ToHashSet(), next.ToHashSet());
        var (gone, added) = (Shown.Where(row => !later.Contains(row)).ToList(), next.Count(row => !now.Contains(row)));
        if (gone.Count + added <= FewChanges && Shown.Where(later.Contains).SequenceEqual(next.Where(now.Contains)))
        {
            Shown.RemoveAll(gone);
            for (var i = 0; i < next.Count; i++)
            {
                if (i == Shown.Count || Shown[i] != next[i]) Shown.Insert(i, next[i]);
            }

            return;
        }

        var chosen = Chosen.SelectedItems.OfType<BridgeRow>().ToHashSet();
        Shown.Clear();
        Shown.AddRange(next);
        Mark(chosen.Contains);
    }

    private void Mark(Func<BridgeRow, bool> isChosen)
    {
        using var change = Chosen.BatchUpdate();
        Chosen.Clear();
        foreach (var (place, row) in Shown.Index())
        {
            if (isChosen(row)) Chosen.Select(place);
        }
    }
}
