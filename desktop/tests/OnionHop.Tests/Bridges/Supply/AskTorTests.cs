using System.Text.Json;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Bridges.Supply;

/// <summary>The click on "Ask Tor for bridges".</summary>
public sealed class AskTorTests : IAsyncLifetime
{
    private SupplyBench _bench = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private BridgeSupply Supply => _bench.Supply;

    public async ValueTask InitializeAsync() => _bench = await SupplyBench.StartAsync();

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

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
        _bench.Pages[SupplyBench.Settings] = SupplyBench.NeverAsync;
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
}
