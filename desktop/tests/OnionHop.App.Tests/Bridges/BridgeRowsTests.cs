using Avalonia.Headless.XUnit;
using OnionHop.App.Bridges;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Tests.Bridges;

public sealed class BridgeRowsTests
{
    private int _drawn;

    [AvaloniaFact]
    public void The_one_in_use_and_the_fastest_come_first_and_the_silent_ones_after_the_untested()
    {
        var rows = Rows();
        var broken = new OwnBridge("obfs4 192.0.2.77");

        rows.Show([broken, .. BridgeSamples.Five.All], bridge => bridge == BridgeSamples.Five.All[4], mayMove: true);

        Assert.Equal(["198.51.100.7:8443", "192.0.2.11:443", "files.example.com", "example.net", "192.0.2.12:9001", "?"], rows.Shown.Select(row => AddressOf(row.Bridge)));
    }

    [AvaloniaFact]
    public void While_somebody_reads_only_new_lines_come_on_top_and_what_is_chosen_stays_chosen()
    {
        var rows = Rows();
        rows.Show(BridgeSamples.Five.All, _ => false, mayMove: false);
        rows.Chosen.Select(3);
        var chosen = rows.Chosen.SelectedItem;
        var added = new OwnBridge(BridgeSamples.Obfs4("198.51.100.61:443", 6));

        rows.Show([.. BridgeSamples.Five.All.Skip(1).Reverse(), added], _ => false, mayMove: false);
        Assert.Equal([added, .. BridgeSamples.Five.All.Skip(1)], rows.Shown.Select(row => row.Bridge));
        Assert.Same(chosen, Assert.Single(rows.Chosen.SelectedItems));

        rows.Show([added, .. BridgeSamples.Five.All], bridge => bridge == added, mayMove: true);
        Assert.Same(chosen, Assert.Single(rows.Chosen.SelectedItems));
    }

    [AvaloniaFact]
    public void Of_a_long_list_only_the_lines_that_somebody_sees_get_words()
    {
        var rows = Rows();

        rows.Show(OwnBridges.Read(BridgeSamples.Many(5000)), _ => false, mayMove: true);
        rows.Refresh();

        Assert.Equal((5000, 0), (rows.Shown.Count, _drawn));
    }

    private static string AddressOf(OwnBridge bridge) => bridge.Line is { } line ? BridgeAddress.Of(line) : "?";

    private BridgeRows Rows() => new(bridge =>
    {
        _drawn++;
        return new RowUi("", bridge.Text, "", "", "", false, true, false, $"{Homes.Noon}");
    });
}
