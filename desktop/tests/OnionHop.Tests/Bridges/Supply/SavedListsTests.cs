using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;

namespace OnionHop.Tests.Bridges.Supply;

public sealed class SavedListsTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Everything_comes_back_as_it_was_saved()
    {
        var list = new SavedList(Now, [Sample.Obfs4()]);
        var saved = new SavedLists(Now, list, list with { Lines = [Sample.WebTunnel()] }, list with { Lines = [] }, list, new SavedMap(Now, "{}"), new SavedAnswer("IR", list));
        var read = SavedLists.FromJson(saved.ToJson());
        Assert.Equal(saved, read);
        Assert.Equal(saved.GetHashCode(), read!.GetHashCode());
        Assert.NotEqual(saved, saved with { Obfs4 = list with { Lines = [Sample.Obfs4(2)] } });
        Assert.Equal(SavedLists.Empty, SavedLists.FromJson(SavedLists.Empty.ToJson()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"obfs4": {"at": "2027-01-15T12:00:00Z"}}""")]
    [InlineData("""{"obfs4": {"at": "2027-01-15T12:00:00Z", "lines": null}}""")]
    [InlineData("""{"fromTor": {"country": "IR"}}""")]
    [InlineData("""{"map": {"at": "yesterday", "text": ""}}""")]
    public void A_damaged_file_is_nothing(string json) => Assert.Null(SavedLists.FromJson(json));

    [Fact]
    public async Task The_supply_lives_on_when_its_file_is_damaged()
    {
        await using var bench = await SupplyBench.StartAsync();
        await bench.Everything().Supply.LoadNewListsAsync(SupplyBench.Tor, "IR", TestContext.Current.CancellationToken);
        var known = bench.Supply.Known.All;
        await bench.OpenAsync();
        Assert.Equal(known, bench.Supply.Known.All);
        Assert.NotNull(bench.Supply.RenewedAt);

        await bench.Data.DisposeAsync();
        await File.WriteAllTextAsync(bench.File, "{\"obfs4\": ", TestContext.Current.CancellationToken);
        foreach (var copy in Directory.EnumerateFiles(Path.GetDirectoryName(bench.File)!, $"{Path.GetFileName(bench.File)}*").Where(file => file != bench.File)) File.Delete(copy);
        await bench.OpenAsync();
        Assert.Equal(60, bench.List(Transport.Obfs4).Length);
        Assert.Null(bench.Supply.RenewedAt);
        Assert.Empty(bench.Data.DamagedFiles);
    }
}
