using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Tests.Engines;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Bridges.Supply;

public sealed class BridgeSupplyTests : IAsyncLifetime
{
    private static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(30);

    private SupplyBench _bench = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private BridgeSupply Supply => _bench.Supply;

    public async ValueTask InitializeAsync() => _bench = await SupplyBench.StartAsync();

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    /// <summary>
    /// In 3.x the lists were loaded at the start of the program, and the provider saw it. Every page is there, so whatever is
    /// asked for would be noticed.
    /// </summary>
    [Fact]
    public async Task Nothing_goes_out_by_itself_before_there_is_a_connection_3_9_3_11()
    {
        _bench.Everything();
        Assert.NotEmpty(Supply.Known.All);
        Assert.Null(Supply.RenewedAt);
        _bench.Time.Advance(TimeSpan.FromDays(3));
        await Task.Delay(50, Cancel);
        Assert.NotEmpty(Supply.Known.All);
        Assert.Empty(_bench.Asked);
        Assert.Empty(_bench.ProgramStarts);
        Assert.False(File.Exists(_bench.File));
    }

    [Fact]
    public async Task Once_connected_everything_is_renewed_through_Tor_and_nowhere_else()
    {
        _bench.Everything();
        using var connection = new CancellationTokenSource();
        var renewal = Supply.KeepFreshAsync(SupplyBench.Tor, "IR", connection.Token);

        // The first pages of the user go first.
        _bench.Time.Advance(HeadStart - TimeSpan.FromSeconds(1));
        await Task.Delay(50, Cancel);
        Assert.Empty(_bench.Asked);
        await RenewedAsync(TimeSpan.FromSeconds(1));

        Assert.All(_bench.Asked, asked => Assert.Same(SupplyBench.Tor, asked.Way));
        Assert.Equal(
            [SupplyBench.Map, $"{SupplyBench.GitHub}obfs4_tested.txt", $"{SupplyBench.GitHub}webtunnel_tested.txt", $"{SupplyBench.GitHub}vanilla_tested.txt", SupplyBench.BuiltIn, SupplyBench.Settings],
            _bench.AskedPages);
        Assert.All(PublicLists.Kinds, kind => Assert.Equal(BridgeList.Read(ListText.Of(kind, 60)).ToHashSet(), _bench.List(kind).ToHashSet()));
        Assert.Contains(Supply.Known.All, bridge => bridge.Raw == Sample.Snowflake(77));
        Assert.Equal(Sample.Obfs4(88), Assert.Single(Supply.Known.FromTor("IR")).Raw);
        Assert.Equal(_bench.Time.GetUtcNow(), Supply.Known.Advice.AsOf);
        Assert.Empty(_bench.ProgramStarts);

        await connection.CancelAsync();
        await renewal.WaitAsync(FakeTorLab.Patience, Cancel);
    }

    [Fact]
    public async Task It_happens_once_a_day_and_the_next_start_knows_that()
    {
        _bench.Everything();
        await KeepFreshForAsync(HeadStart, renewals: 1);
        await _bench.OpenAsync();
        _bench.Asked.Clear();

        // A new connection a few hours later.
        _bench.Time.Advance(TimeSpan.FromHours(3));
        await KeepFreshForAsync(TimeSpan.FromHours(20), renewals: 0);
        Assert.Empty(_bench.Asked);

        // And one that lasts. The day is over 30 minutes after its begin.
        using var connection = new CancellationTokenSource();
        var renewal = Supply.KeepFreshAsync(SupplyBench.Tor, "IR", connection.Token);
        await RenewedAsync(TimeSpan.FromMinutes(61));
        Assert.Equal(6, _bench.Asked.Count);
        await Task.Delay(50, Cancel);

        // A click of the user two hours before the next one is as good, and the day begins anew.
        _bench.Time.Advance(TimeSpan.FromHours(22));
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(SupplyBench.Tor, "IR", Cancel));
        _bench.Time.Advance(TimeSpan.FromHours(2));
        await Task.Delay(50, Cancel);
        Assert.Equal(12, _bench.Asked.Count);
        await RenewedAsync(TimeSpan.FromHours(22));
        Assert.Equal(18, _bench.Asked.Count);
        await connection.CancelAsync();
        await renewal;
    }

    /// <summary>
    /// A new version can bring newer lists than the last renewal. And a time in the future was written with a wrong clock:
    /// without this check nothing would be renewed until then.
    /// </summary>
    [Theory]
    [InlineData(-4)]
    [InlineData(400)]
    public async Task A_renewal_at_an_impossible_time_does_not_count_3_13(int days)
    {
        _bench.Data.PublicBridges.Update(saved => saved with { RenewedAt = _bench.Time.GetUtcNow().AddDays(days) });
        if (days < 0) Assert.Null(Supply.RenewedAt);
        _bench.Everything();
        await KeepFreshForAsync(HeadStart, renewals: 1);
    }

    /// <summary>In 3.x a list counted as new after a request that failed, and stayed old for days (3.11).</summary>
    [Fact]
    public async Task A_failed_renewal_changes_no_date_and_no_bridge_3_11()
    {
        var before = Supply.Known;
        using var connection = new CancellationTokenSource();
        var renewal = Supply.KeepFreshAsync(SupplyBench.Tor, "IR", connection.Token);
        _bench.Time.Advance(HeadStart);

        // Two places for each of the three lists, and Tor's service three times.
        await EngineBench.UntilAsync(() => _bench.Asked.Count == 9);
        await Task.Delay(50, Cancel);
        Assert.Null(Supply.RenewedAt);
        Assert.Equal(before.All, Supply.Known.All);
        Assert.False(renewal.IsCompleted);

        // It is tried again the next day, or with the next connection.
        _bench.Time.Advance(TimeSpan.FromHours(23));
        await Task.Delay(50, Cancel);
        Assert.Equal(9, _bench.Asked.Count);
        _bench.Everything();
        await RenewedAsync(TimeSpan.FromHours(1));
        await connection.CancelAsync();
        await renewal;
    }

    /// <summary>The map alone is not enough, and neither are the lists alone, or plain bridges that Automatic never uses.</summary>
    [Theory]
    [InlineData("map", false)]
    [InlineData("builtin", true)]
    [InlineData("settings", true)]
    [InlineData("vanilla", true)]
    [InlineData("obfs4", true)]
    [InlineData("obfs4 webtunnel", false)]
    public async Task Half_a_renewal_is_done_again(string missing, bool isDone)
    {
        _bench.Everything();
        foreach (var page in _bench.Pages.Keys.Where(page => missing.Split(' ').Any(word => page.Contains(word, StringComparison.Ordinal)))) _bench.Pages.TryRemove(page, out _);
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(SupplyBench.Tor, "IR", Cancel));
        Assert.Equal(isDone, Supply.RenewedAt is not null);
    }

    [Fact]
    public async Task The_end_of_the_connection_ends_a_renewal()
    {
        _bench.Everything();
        _bench.Pages[$"{SupplyBench.GitHub}webtunnel_tested.txt"] = NeverAsync;
        using var connection = new CancellationTokenSource();
        var renewal = Supply.KeepFreshAsync(SupplyBench.Tor, "IR", connection.Token);
        _bench.Time.Advance(HeadStart);
        await EngineBench.UntilAsync(() => _bench.Asked.Count == 3);
        await connection.CancelAsync();
        await renewal.WaitAsync(FakeTorLab.Patience, Cancel);

        // What has come is kept, but the renewal is not done.
        Assert.Contains(BridgeList.Read(ListText.Line(Transport.Obfs4, 1, 1))[0], _bench.List(Transport.Obfs4));
        Assert.Null(Supply.RenewedAt);
    }

    /// <summary>The bridges of Tor's service are few, so only those get them who probably need them.</summary>
    [Theory]
    [InlineData("IR", true)]
    [InlineData("EG", true)]
    [InlineData("KZ", true)] // Not in Tor's map.
    [InlineData("DE", false)]
    [InlineData(null, false)]
    public async Task Only_where_Tor_is_blocked_bridges_for_the_country_are_fetched_by_itself(string? country, bool isAsked)
    {
        _bench.Everything();
        await Supply.LoadNewListsAsync(SupplyBench.Tor, country, Cancel);
        Assert.Equal(isAsked, _bench.AskedPages.Contains(SupplyBench.Settings));
        Assert.DoesNotContain(SupplyBench.Defaults, _bench.AskedPages);
        Assert.NotNull(Supply.RenewedAt);
    }

    /// <summary>Tor can know a new block earlier than the list of countries in the program.</summary>
    [Fact]
    public async Task A_country_that_is_new_in_the_map_gets_its_bridges_too()
    {
        _bench.Everything();
        var map = JsonNode.Parse(OnionHop.Tests.Bridges.Data.Read("circumvention-map.json"))!.AsObject();
        map["de"] = map["ir"]!.DeepClone();
        _bench.Says(SupplyBench.Map, map.ToJsonString());
        await Supply.LoadNewListsAsync(SupplyBench.Tor, "DE", Cancel);
        Assert.Contains(SupplyBench.Settings, _bench.AskedPages);
    }

    /// <summary>In 3.13 a list that was half as long took the place of the good one.</summary>
    [Fact]
    public async Task A_shorter_list_goes_in_front_and_old_bridges_fill_it_up()
    {
        var before = _bench.List(Transport.Obfs4);
        _bench.Says($"{SupplyBench.GitHub}obfs4_tested.txt", ListText.Of(Transport.Obfs4, 25));
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        var after = _bench.List(Transport.Obfs4);
        Assert.Equal(before.Length, after.Length);
        Assert.Equal(BridgeList.Read(ListText.Of(Transport.Obfs4, 25)).ToHashSet(), after.Take(25).ToHashSet());
        Assert.Equal(before.Take(before.Length - 25), after.Skip(25));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Blocked</body></html>")]
    [InlineData("short")]
    public async Task A_damaged_list_changes_nothing_and_the_second_place_is_asked(string text)
    {
        var before = _bench.List(Transport.Obfs4);
        _bench.Says($"{SupplyBench.GitHub}obfs4_tested.txt", text == "short" ? ListText.Of(Transport.Obfs4, 19) : text);
        Assert.Equal(LoadResult.Failed, await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel));
        Assert.Equal(before, _bench.List(Transport.Obfs4));

        _bench.Says($"{SupplyBench.SecondPlace}obfs4_tested.txt", ListText.Of(Transport.Obfs4, 60));
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel));
        Assert.Equal(BridgeList.Read(ListText.Of(Transport.Obfs4, 60)).ToHashSet(), _bench.List(Transport.Obfs4).ToHashSet());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ir\": ")]
    [InlineData("""{"ir": {"settings": [{"bridges": {"type": "obfs4"}}]}}""")]
    public async Task A_map_without_most_of_its_countries_is_not_believed(string text)
    {
        var before = Supply.Known.Advice.Codes.Order().ToList();
        _bench.Everything().Says(SupplyBench.Map, text);
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        Assert.Equal(before, Supply.Known.Advice.Codes.Order());
        Assert.Null(Supply.RenewedAt);
    }

    /// <summary>Losing a few countries each day would take all of them away in a week.</summary>
    [Fact]
    public async Task A_map_that_gets_smaller_every_day_does_not_shrink_to_nothing()
    {
        var full = Supply.Known.Advice.Codes.Length;
        for (var count = full; count > 0; count--)
        {
            _bench.Says(SupplyBench.Map, JsonSerializer.Serialize(Enumerable.Range(0, count).ToDictionary(number => $"a{(char)('a' + number)}", _ => new { settings = new[] { new { bridges = new { type = "obfs4" } } } })));
            await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
            _bench.Time.Advance(TimeSpan.FromDays(1));
        }

        Assert.Equal((full + 1) / 2, Supply.Known.Advice.Codes.Length);
    }

    /// <summary>The next answer can have fewer kinds than the last one.</summary>
    [Fact]
    public async Task New_built_in_bridges_stay_when_a_later_answer_has_none_of_their_kind()
    {
        _bench.Everything();
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        _bench.Time.Advance(TimeSpan.FromDays(1));
        _bench.Says(SupplyBench.BuiltIn, $$"""{"obfs4": ["{{Sample.Obfs4(78)}}"], "snowflake": null}""");
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        var known = Supply.Known.All.Select(bridge => bridge.Raw).ToHashSet();
        Assert.Equal((false, true, true), (known.Contains(Sample.Obfs4(77)), known.Contains(Sample.Obfs4(78)), known.Contains(Sample.Snowflake(77))));
    }

    [Fact]
    public async Task A_poorer_answer_with_built_in_bridges_goes_in_front_and_makes_them_no_fewer()
    {
        _bench.Everything().Says(SupplyBench.BuiltIn, $$"""{"obfs4": ["{{string.Join("\", \"", Enumerable.Range(60, 10).Select(number => Sample.Obfs4(number)))}}"]}""");
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        var before = Supply.Known.BuiltIn;
        Assert.Contains(before, bridge => bridge.Raw == Sample.Obfs4(69));

        _bench.Time.Advance(TimeSpan.FromDays(1));
        _bench.Says(SupplyBench.BuiltIn, $$"""{"obfs4": ["{{Sample.Obfs4(78)}}"]}""");
        await Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        Assert.Contains(Supply.Known.BuiltIn, bridge => bridge.Raw == Sample.Obfs4(78));
        Assert.Equal(before.Length, Supply.Known.BuiltIn.Length);
    }

    [Theory]
    [InlineData("""{"obfs4": null}""")]
    [InlineData("""{"obfs4": [null]}""")]
    [InlineData("""{"obfs4": "x"}""")]
    [InlineData("""[]""")]
    [InlineData("null")]
    public async Task A_damaged_answer_of_the_service_costs_only_itself(string text)
    {
        var before = Supply.Known.All.Where(bridge => bridge.Transport == Transport.Snowflake).ToList();
        _bench.Everything().Says(SupplyBench.BuiltIn, text);
        _bench.Says(SupplyBench.Settings, text);
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(SupplyBench.Tor, "IR", Cancel));
        Assert.Equal(before, Supply.Known.All.Where(bridge => bridge.Transport == Transport.Snowflake));
        Assert.Empty(Supply.Known.FromTor("IR"));
        Assert.NotNull(Supply.RenewedAt);
    }

    /// <summary>A click without a connection. The name of Tor's service alone would tell the provider what the user wants.</summary>
    [Fact]
    public async Task Without_Tor_only_the_public_lists_are_loaded()
    {
        _bench.Everything();
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, null, null);
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(WebWay.WithoutTor(proxy), "IR", Cancel));
        Assert.Equal(3, _bench.Asked.Count);
        Assert.All(_bench.Asked, asked => Assert.Equal((new WebWay.ThroughProxy(proxy), "raw.githubusercontent.com"), (asked.Way, asked.Question.Address.Host)));

        // Through Tor everything is still to be done, also a moment later.
        Assert.Null(Supply.RenewedAt);
        Assert.Contains(BridgeList.Read(ListText.Line(Transport.WebTunnel, 1, 1))[0], Supply.Known.All);
        await KeepFreshForAsync(HeadStart, renewals: 1);
    }

    /// <summary>What came two hours ago is no success of this click.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_click_that_brings_nothing_says_so(bool throughTor)
    {
        WebWay way = throughTor ? SupplyBench.Tor : new WebWay.Direct();
        await _bench.Everything().Supply.LoadNewListsAsync(way, null, Cancel);
        var renewed = Supply.RenewedAt;
        _bench.Time.Advance(TimeSpan.FromHours(2));
        foreach (var page in _bench.Pages.Keys.Where(page => page != SupplyBench.Map)) _bench.Pages.TryRemove(page, out _);
        Assert.Equal(LoadResult.Failed, await Supply.LoadNewListsAsync(way, null, Cancel));
        Assert.Equal(renewed, Supply.RenewedAt);
    }

    [Fact]
    public async Task While_one_list_is_missing_a_second_click_loads_again()
    {
        _bench.Everything().Pages.TryRemove($"{SupplyBench.GitHub}webtunnel_tested.txt", out _);
        await Supply.LoadNewListsAsync(new WebWay.Direct(), null, Cancel);
        _bench.Everything();
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(new WebWay.Direct(), null, Cancel));
        Assert.Contains(BridgeList.Read(ListText.Line(Transport.WebTunnel, 1, 1))[0], _bench.List(Transport.WebTunnel));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_click_a_moment_later_asks_nobody(bool throughTor)
    {
        _bench.Everything();
        WebWay way = throughTor ? SupplyBench.Tor : new WebWay.Direct();
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(way, null, Cancel));
        var asked = _bench.Asked.Count;
        _bench.Time.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(LoadResult.UpToDate, await Supply.LoadNewListsAsync(way, null, Cancel));
        Assert.Equal(asked, _bench.Asked.Count);
        _bench.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(way, null, Cancel));
    }

    /// <summary>The second one waits for the first one and then has nothing to do.</summary>
    [Fact]
    public async Task Two_renewals_never_run_at_the_same_time()
    {
        _bench.Everything();
        var go = new TaskCompletionSource();
        _bench.Pages[SupplyBench.Map] = async _ =>
        {
            await go.Task;
            return new WebAnswer(OnionHop.Tests.Bridges.Data.Read("circumvention-map.json"), null);
        };
        var first = Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        var second = Supply.LoadNewListsAsync(SupplyBench.Tor, null, Cancel);
        await Task.Delay(50, Cancel);
        Assert.Single(_bench.Asked);
        go.SetResult();
        Assert.Equal((LoadResult.Loaded, LoadResult.UpToDate), (await first, await second));
    }

    [Fact]
    public async Task When_it_takes_too_long_what_has_come_is_kept()
    {
        _bench.Everything();
        _bench.Pages[$"{SupplyBench.GitHub}webtunnel_tested.txt"] = NeverAsync;
        var load = Supply.LoadNewListsAsync(new WebWay.Direct(), null, Cancel);
        await EngineBench.UntilAsync(() => _bench.Asked.Count == 2);
        Assert.False(load.IsCompleted);
        _bench.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(LoadResult.Loaded, await load.WaitAsync(FakeTorLab.Patience, Cancel));
        Assert.Contains(BridgeList.Read(ListText.Line(Transport.Obfs4, 1, 1))[0], _bench.List(Transport.Obfs4));
    }

    [Fact]
    public async Task Only_the_user_cancels()
    {
        _bench.Pages[$"{SupplyBench.GitHub}obfs4_tested.txt"] = NeverAsync;
        using var stop = new CancellationTokenSource();
        var load = Supply.LoadNewListsAsync(new WebWay.Direct(), null, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load.WaitAsync(FakeTorLab.Patience, Cancel));

        // And the next one gets its turn.
        _bench.Everything();
        Assert.Equal(LoadResult.Loaded, await Supply.LoadNewListsAsync(new WebWay.Direct(), null, Cancel));
    }

    [Fact]
    public async Task Tor_is_asked_for_the_country_through_the_connection_if_there_is_one()
    {
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("webtunnel", Sample.WebTunnel(1), "webtunnel damaged", Sample.WebTunnel(2)), _bench.Time.GetUtcNow().AddMinutes(-50));
        var answer = Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel));

        // The lines go through the same check as a text that somebody pastes.
        Assert.Equal([Sample.WebTunnel(1), Sample.WebTunnel(2)], answer.Lines.Select(bridge => bridge.Raw));
        Assert.False(answer.IsClockWrong);
        Assert.Equal(answer.Lines, Supply.Known.FromTor("IR"));
        Assert.Empty(Supply.Known.FromTor("CN"));
        Assert.Empty(_bench.ProgramStarts);

        var (way, question) = Assert.Single(_bench.Asked);
        Assert.Same(SupplyBench.Tor, way);
        Assert.Equal("application/vnd.api+json", question.Body!.Type);
        Assert.Equal("""{"country":"ir","transports":["webtunnel","snowflake","obfs4"]}""", JsonSerializer.Serialize(JsonDocument.Parse(question.Body.Text)));
    }

    [Fact]
    public async Task Without_a_connection_the_question_goes_behind_a_large_website()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Https, "192.0.2.1", 8080, null, null);
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(5)));
        Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(null, proxy, "IR", Cancel));
        Assert.IsType<WebWay.BehindFront>(Assert.Single(_bench.Asked).Way);
        Assert.Equal(proxy, Assert.Single(_bench.ProgramStarts));
    }

    /// <summary>Without a country in the question the service would guess one from the address that it sees.</summary>
    [Theory]
    [InlineData(null, "")]
    [InlineData("DE", """{"errors": [{"code": 404, "detail": "No provider found"}]}""")]
    [InlineData("DE", """{"settings": null}""")]
    [InlineData("DE", """{"settings": []}""")]
    [InlineData("DE", "<html>")]
    public async Task Where_Tor_has_nothing_special_the_bridges_for_everybody_are_asked_for(string? country, string special)
    {
        _bench.Says(SupplyBench.Settings, special);
        _bench.Says(SupplyBench.Defaults, SupplyBench.Answer("obfs4", Sample.Obfs4(5)));
        var answer = Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(SupplyBench.Tor, null, country, Cancel));
        Assert.Equal(Sample.Obfs4(5), Assert.Single(answer.Lines).Raw);
        Assert.Equal(country is null ? [SupplyBench.Defaults] : [SupplyBench.Settings, SupplyBench.Defaults], _bench.AskedPages);
        Assert.Equal("""{"transports":["webtunnel","snowflake","obfs4"]}""", JsonSerializer.Serialize(JsonDocument.Parse(_bench.Asked.Last().Question.Body!.Text)));
        Assert.Equal(Sample.Obfs4(5), Assert.Single(Supply.Known.FromTor(country)).Raw);
    }

    [Theory]
    [InlineData(-51)]
    [InlineData(51)]
    public async Task A_wrong_clock_is_noticed_by_the_answer(int minutes)
    {
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(5)), _bench.Time.GetUtcNow().AddMinutes(minutes));
        Assert.True(Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel)).IsClockWrong);
    }

    [Fact]
    public async Task An_empty_answer_takes_nothing_away()
    {
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(5)));
        await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel);
        _bench.Says(SupplyBench.Settings, """{"settings": []}""");
        _bench.Says(SupplyBench.Defaults, """{"settings": []}""");
        Assert.Empty(Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel)).Lines);
        Assert.Single(Supply.Known.FromTor("IR"));
    }

    /// <summary>
    /// The daily renewal asks again. If Tor has nothing special that day, it gives the bridges that everybody has, and with
    /// them in the place of the good ones the user would have none left.
    /// </summary>
    [Fact]
    public async Task A_poorer_answer_for_the_country_goes_in_front_and_takes_nothing_away()
    {
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(1), Sample.Obfs4(2), Sample.Obfs4(3)));
        await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel);

        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(4), Sample.Obfs4(2)));
        await Supply.AskTorAsync(SupplyBench.Tor, null, "ir", Cancel);
        Assert.Equal([Sample.Obfs4(4), Sample.Obfs4(2), Sample.Obfs4(1)], Supply.Known.FromTor("IR").Select(bridge => bridge.Raw));

        _bench.Says(SupplyBench.Settings, """{"settings": []}""");
        _bench.Says(SupplyBench.Defaults, SupplyBench.Answer("obfs4", [.. BundledData.BuiltIn.Select(bridge => bridge.Raw)]));
        Assert.Equal(BundledData.BuiltIn.Length, Assert.IsType<TorsAnswer.Bridges>(await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel)).Lines.Length);
        Assert.Equal(3, Supply.Known.FromTor("IR").Length);

        // In another country they do not count.
        _bench.Says(SupplyBench.Settings, SupplyBench.Answer("obfs4", Sample.Obfs4(5)));
        await Supply.AskTorAsync(SupplyBench.Tor, null, "CN", Cancel);
        Assert.Equal(Sample.Obfs4(5), Assert.Single(Supply.Known.FromTor("CN")).Raw);
    }

    [Fact]
    public async Task No_answer_says_why_only_if_it_is_this_computer_74()
    {
        Assert.Null(Assert.IsType<TorsAnswer.NoAnswer>(await Supply.AskTorAsync(null, null, "IR", Cancel)).Why);
        _bench.WhyNoProgram = new Reason(ReasonCode.TransportDidNotStart, "Blocked");
        Assert.Equal(_bench.WhyNoProgram, Assert.IsType<TorsAnswer.NoAnswer>(await Supply.AskTorAsync(null, null, "IR", Cancel)).Why);

        // With a clock that is years behind, no certificate is good, and an answer that could tell the time never comes.
        _bench.WhyNoProgram = null;
        _bench.Pages[SupplyBench.Settings] = _ => throw new WebFailure("The certificate of the site is wrong") { IsDateWrong = true };
        Assert.Equal(ReasonCode.ClockWrong, Assert.IsType<TorsAnswer.NoAnswer>(await Supply.AskTorAsync(null, null, "IR", Cancel)).Why?.Code);

        // A service that says something else is no answer either.
        _bench.Says(SupplyBench.Settings, "x");
        _bench.Says(SupplyBench.Defaults, "x");
        Assert.Null(Assert.IsType<TorsAnswer.NoAnswer>(await Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel)).Why);
    }

    [Fact]
    public async Task A_service_that_says_nothing_is_not_waited_for_forever_65()
    {
        _bench.Pages[SupplyBench.Settings] = NeverAsync;
        var answer = Supply.AskTorAsync(SupplyBench.Tor, null, "IR", Cancel);
        _bench.Time.Advance(TimeSpan.FromSeconds(44));
        Assert.False(answer.IsCompleted);
        _bench.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.IsType<TorsAnswer.NoAnswer>(await answer.WaitAsync(FakeTorLab.Patience, Cancel));

        using var stop = new CancellationTokenSource();
        var cancelled = Supply.AskTorAsync(SupplyBench.Tor, null, "IR", stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(FakeTorLab.Patience, Cancel));
    }

    [Fact]
    public async Task The_log_has_no_bridge_no_address_and_no_country_81()
    {
        _bench.Everything().Pages.TryRemove($"{SupplyBench.GitHub}obfs4_tested.txt", out _);
        await Supply.LoadNewListsAsync(SupplyBench.Tor, "IR", Cancel);
        await Supply.AskTorAsync(null, null, "IR", Cancel);
        Assert.Equal(
            [
                "Loading the list of Obfs4 bridges failed: There is no connection to the site.",
                "Loading the list of Obfs4 bridges failed: There is no connection to the site.",
                "The bridge service of Tor has sent 1 bridges.",
            ],
            _bench.Log);
    }

    private static async Task<WebAnswer> NeverAsync(CancellationToken cancel)
    {
        await Task.Delay(Timeout.Infinite, cancel);
        throw new InvalidOperationException();
    }

    /// <summary>Lets this much time pass and waits for a whole renewal.</summary>
    private async Task RenewedAsync(TimeSpan passes)
    {
        _bench.Time.Advance(passes);
        await EngineBench.UntilAsync(() => Supply.RenewedAt == _bench.Time.GetUtcNow());
    }

    /// <summary>A connection that lasts for this time.</summary>
    private async Task KeepFreshForAsync(TimeSpan duration, int renewals)
    {
        using var connection = new CancellationTokenSource();
        var renewal = Supply.KeepFreshAsync(SupplyBench.Tor, "IR", connection.Token);
        if (renewals > 0) await RenewedAsync(duration);
        else _bench.Time.Advance(duration);
        await Task.Delay(50, Cancel);
        await connection.CancelAsync();
        await renewal.WaitAsync(FakeTorLab.Patience, Cancel);
    }
}
