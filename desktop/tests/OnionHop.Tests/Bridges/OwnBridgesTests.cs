using OnionHop.Core.Bridges;

namespace OnionHop.Tests.Bridges;

public sealed class OwnBridgesTests
{
    private static readonly OwnBridges Three = OwnBridges.Empty.Add(OwnBridges.Read($"{Sample.Obfs4()}\n{Sample.WebTunnel()}\nno bridge"));

    [Fact]
    public void New_ones_are_only_added_and_nothing_is_replaced_issue_70()
    {
        var mine = Three.Change(Three.All[0].Identity, bridge => bridge with { IsOn = false, Name = "From Jane Doe", Test = new LastTest(DateTimeOffset.UnixEpoch, Worked: true, 40) });

        var more = mine.Add(OwnBridges.Read($"{Sample.Obfs4()}\nno bridge\n{Sample.Plain()}\n{Sample.Plain()}"));

        Assert.Equal(mine.All, more.All.Take(3));
        Assert.Equal([Sample.Plain()], more.All.Skip(3).Select(bridge => bridge.Text));
        Assert.Equal(more, more.Add(more.All));
    }

    [Fact]
    public void Only_bridges_that_are_on_and_whole_are_used()
    {
        Assert.Equal([Sample.Obfs4(), Sample.WebTunnel()], Three.Usable.Select(line => line.Raw));
        Assert.Equal([Sample.WebTunnel()], Three.Change(Three.All[0].Identity, bridge => bridge with { IsOn = false }).Usable.Select(line => line.Raw));
        Assert.Equal(BridgeProblem.NotABridge, Assert.IsType<BridgeCheck.Invalid>(Three.All[2].Check).Problem);
    }

    [Fact]
    public void The_order_is_the_choice_of_the_user()
    {
        Assert.Equal([1, 0, 2], Order(Three.Move(Three.All[0].Identity, 1)));
        Assert.Equal([2, 0, 1], Order(Three.Move(Three.All[2].Identity, -5)));
        Assert.Equal([1, 2, 0], Order(Three.Move(Three.All[0].Identity, 99)));
        Assert.Equal([0, 1, 2], Order(Three.Move("not there", 1)));
        Assert.Equal([0, 2], Order(Three.Remove(Three.All[1].Identity)));
    }

    /// <summary>The page Bridges keeps the bad lines in its field and names them.</summary>
    [Fact]
    public void A_pasted_text_says_what_is_wrong_in_which_line()
    {
        var read = OwnBridges.ReadLines($"{Sample.Obfs4()}\n\nno bridge\nconjure 192.0.2.1:443\n# {Sample.Plain()}\n{Sample.Obfs4()}");

        Assert.Equal([(1, null), (3, BridgeProblem.NotABridge), (4, BridgeProblem.NotSupportedAnyMore), (5, null)], read.Select(line => (line.Number, line.Problem)));
        Assert.Equal([Sample.Obfs4(), "no bridge", "conjure 192.0.2.1:443", Sample.Plain()], read.Select(line => line.Bridge.Text));
    }

    [Fact]
    public void Another_list_has_every_bridge_once_and_keeps_the_rest_of_the_file()
    {
        var newer = OwnBridges.FromJson(Three.ToJson().Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"groups\": [1]", StringComparison.Ordinal))!;

        var other = newer.With([Three.All[1], Three.All[0], Three.All[1]]);

        Assert.Equal([1, 0], Order(other));
        Assert.Contains("\"groups\": [", other.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_sign_for_a_comment_in_front_switches_a_bridge_off()
    {
        var read = OwnBridges.Read($"# from a friend\r\n#{Sample.Obfs4()}\r\n{Sample.Plain()}\r\n# {Sample.Plain()}\r\n  ## {Sample.Meek()}");

        Assert.Equal([(Sample.Obfs4(), false), (Sample.Plain(), true), (Sample.Meek(), false)], read.Select(bridge => (bridge.Text, bridge.IsOn)));
    }

    [Fact]
    public void Everything_comes_back_from_the_disk_with_what_a_newer_version_wrote()
    {
        var json = Three.Change(Three.All[1].Identity, bridge => bridge with { Name = "Spare", Test = new LastTest(DateTimeOffset.UnixEpoch, Worked: false) }).ToJson();
        var newer = json.Replace("\"name\": \"Spare\"", "\"name\": \"Spare\", \"colour\": \"red\"", StringComparison.Ordinal).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2, \"groups\": [1]", StringComparison.Ordinal);

        var read = OwnBridges.FromJson(newer)!;

        Assert.Equal(json, OwnBridges.FromJson(json)!.ToJson());
        Assert.Equal((false, "Spare", new LastTest(DateTimeOffset.UnixEpoch, Worked: false)), (read.All[1].Line is null, read.All[1].Name, read.All[1].Test));
        var saved = read.Change(read.All[1].Identity, bridge => bridge with { Name = "Mine" }).ToJson();
        Assert.All(["\"colour\": \"red\"", "\"schemaVersion\": 2", "\"groups\": [", "\"Mine\""], part => Assert.Contains(part, saved, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"bridges\":[null]}")]
    [InlineData("{\"bridges\":[{\"text\":null}]}")]
    [InlineData("{\"bridges\":[{\"isOn\":true}]}")]
    public void A_damaged_file_is_noticed(string json) => Assert.Null(OwnBridges.FromJson(json));

    [Fact]
    public void A_bridge_never_shows_itself_in_a_log() => Assert.Equal("Own bridge", $"{Three.All[0]}");

    private static IEnumerable<int> Order(OwnBridges bridges) => bridges.All.Select(bridge => Three.All.IndexOf(bridge));
}
