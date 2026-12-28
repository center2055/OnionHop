using System.Collections.Immutable;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;

namespace OnionHop.Core.Bridges.Supply;

public enum LoadResult
{
    /// <summary>At least one list came.</summary>
    Loaded,

    /// <summary>They were loaded a moment ago. Asking again brings nothing new.</summary>
    UpToDate,

    /// <summary>What was there before still counts.</summary>
    Failed,
}

/// <summary>What came of asking Tor for bridges.</summary>
public abstract record TorsAnswer
{
    private TorsAnswer() { }

    /// <param name="Lines">Checked. They are kept for the next connect in this country. Empty: Tor has none to give.</param>
    /// <param name="IsClockWrong">The clock of this computer is so far off that many bridges do not talk to it.</param>
    public sealed record Bridges(ImmutableArray<BridgeLine> Lines, bool IsClockWrong) : TorsAnswer;

    /// <param name="Why">What is wrong here: the bridge program, the proxy or the clock. Null: the service was not reached.</param>
    public sealed record NoAnswer(Reason? Why) : TorsAnswer;
}

/// <summary>
/// Gets newer public bridges and Tor's advice. By itself it does that once a day and only through a connection to Tor. Without
/// one, something goes out only on the two clicks "Load new lists" and "Ask Tor for bridges" (3.9, 3.11).
/// </summary>
public sealed class BridgeSupply : IAsyncDisposable
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>The first pages of the user go first.</summary>
    private static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(30);

    /// <summary>Asking again within this time brings nothing new and only costs the servers something.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromHours(1);

    private static readonly TimeSpan TimeToLoad = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TimeToAsk = TimeSpan.FromSeconds(45);

    /// <summary>obfs4 bridges accept one hour of error.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(50);

    private readonly Store<SavedLists> _saved;
    private readonly AskWeb _ask;
    private readonly Func<UpstreamProxy?, CancellationToken, Task<BridgeProgram>> _startProgram;
    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly Action<string> _log;

    /// <summary>The daily renewal and a click never load at the same time.</summary>
    private readonly SemaphoreSlim _turn = new(1);

    private readonly Clicks _clicks = new();

    /// <param name="computer">Has the bridge program, which hides the question to Tor without a connection.</param>
    /// <param name="data">Has the copy of what was loaded before.</param>
    public BridgeSupply(ComputerParts computer, UserData data)
        : this(data.PublicBridges, new RouteClient(computer.Time).AskAsync, (proxy, cancel) => StartProgramAsync(computer, proxy, cancel), computer.Time, Random.Shared, computer.Log)
    {
    }

    internal BridgeSupply(
        Store<SavedLists> saved, AskWeb ask, Func<UpstreamProxy?, CancellationToken, Task<BridgeProgram>> startProgram, TimeProvider time, Random random, Action<string> log) =>
        (_saved, _ask, _startProgram, _time, _random, _log) = (saved, ask, startProgram, time, random, log);

    /// <summary>When everything was renewed through Tor. Null: never, or the lists of this version are newer.</summary>
    public DateTimeOffset? RenewedAt => _saved.Current.RenewedAt is { } at && at > BundledData.AsOf ? at : null;

    /// <summary>For a connect. Reads only what is here and asks nobody.</summary>
    internal KnownBridges Known => new(_saved.Current, _time.GetUtcNow());

    /// <summary>The public bridges of one kind that are here, for a test that the user starts. Asks nobody.</summary>
    public ImmutableArray<BridgeLine> ListOf(Transport kind) => [.. Known.All.Where(bridge => bridge.Transport == kind)];

    /// <summary>
    /// The click on "Start scan", which can come before the first connect. It goes past Tor, so the provider can see whom it
    /// asks.
    /// </summary>
    /// <param name="bridges">In the order in which they are asked.</param>
    /// <param name="limits">How much it may do.</param>
    /// <param name="proxy">The proxy of the user.</param>
    /// <param name="tell">Gets every bridge as soon as it is clear what it does. Called by one thread at a time.</param>
    /// <param name="cancel">When the user does not want it any more. What was told until then counts.</param>
    /// <exception cref="OperationCanceledException">The caller cancels, or the program ends.</exception>
    public Task<BridgeTestReport> TestAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, UpstreamProxy? proxy, Action<TestedBridge>? tell, CancellationToken cancel) =>
        _clicks.RunAsync(over => TesterThrough(proxy).TestAsync(bridges, limits, tell, over), cancel);

    /// <summary>The same for the command line, which waits for its test itself.</summary>
    /// <param name="proxy">The proxy of the user.</param>
    public BridgeTester TesterThrough(UpstreamProxy? proxy) => new(
        TestParts.Of(proxy, cancel => _startProgram(proxy, cancel), _time), _log, cancel => new InternetTest(InternetTest.Addresses, _time).AnybodyAnswersAsync(proxy, cancel));

    /// <summary>
    /// The daily renewal. To be started when Tor is connected, and ended together with the connection. Never fails.
    /// </summary>
    /// <param name="tor">The way through this connection. There is no other one for something that nobody has asked for.</param>
    /// <param name="country">Where the user is. Null: unknown.</param>
    /// <param name="connectionEnds">Also ends a renewal that is running.</param>
    public async Task KeepFreshAsync(WebWay.ThroughTor tor, string? country, CancellationToken connectionEnds)
    {
        try
        {
            var pause = Longer(UntilOld(), HeadStart);
            while (true)
            {
                await Task.Delay(pause, _time, connectionEnds).ConfigureAwait(false);
                if (UntilOld() == TimeSpan.Zero) await LoadAsync(tor, country, connectionEnds).ConfigureAwait(false);

                // After a failure the next connection tries it again, or the next day.
                pause = UntilOld() is { Ticks: > 0 } rest ? rest : Day;
            }
        }
        catch (OperationCanceledException) when (connectionEnds.IsCancellationRequested)
        {
            // The connection has ended.
        }
    }

    /// <summary>The click on "Load new lists". Without a connection the provider can see that they are loaded.</summary>
    /// <param name="way">Through Tor if there is a connection, else <see cref="WebWay.WithoutTor"/>.</param>
    /// <param name="country">Where the user is. Null: unknown.</param>
    /// <param name="cancel">When the user does not want it any more.</param>
    public Task<LoadResult> LoadNewListsAsync(WebWay way, string? country, CancellationToken cancel) => _clicks.RunAsync(over => LoadAsync(way, country, over), cancel);

    /// <summary>
    /// The click on "Ask Tor for bridges". Without a connection the question is hidden behind a large website, so it also gets
    /// out where Tor is blocked. The provider sees a visit to that website.
    /// </summary>
    /// <param name="way">Through Tor if there is a connection, else <see cref="WebWay.WithoutTor"/>.</param>
    /// <param name="country">Where the user is. Null: unknown.</param>
    /// <param name="cancel">When the user does not want it any more.</param>
    public Task<TorsAnswer> AskTorAsync(WebWay way, string? country, CancellationToken cancel) => _clicks.RunAsync(over => AskAsync(way, country, over), cancel);

    /// <summary>
    /// Whom a search for bridges that work here can ask: first those that Tor gave the user, then the public ones in a new
    /// order each time. Whoever asks the plain ones shows the provider that they use Tor.
    /// </summary>
    /// <param name="country">Where the user is. Null: unknown.</param>
    public ImmutableArray<BridgeLine> ToSearch(string? country)
    {
        var known = Known;
        var others = known.All.ToArray();
        _random.Shuffle(others);
        return [.. known.FromTor(country).Concat(others).DistinctBy(bridge => bridge.Identity)];
    }

    /// <summary>Ends what a click has begun and waits for it, so that no program and no question of it outlives OnionHop.</summary>
    public async ValueTask DisposeAsync()
    {
        await _clicks.DisposeAsync().ConfigureAwait(false);
        _turn.Dispose();
    }

    private async Task<TorsAnswer> AskAsync(WebWay way, string? country, CancellationToken cancel)
    {
        using var limit = new CancellationTokenSource(TimeToAsk, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
        BridgeProgram? program = null;
        try
        {
            if (way is not WebWay.ThroughTor) program = await _startProgram((way as WebWay.ThroughProxy)?.Proxy, over.Token).ConfigureAwait(false);
            var hidden = program?.WayBehind(BridgeService.Targets) ?? way;
            var (bridges, asOf) = await BridgeService.AskAsync(question => _ask(hidden, question, over.Token), country).ConfigureAwait(false);
            _log($"The bridge service of Tor has sent {bridges.Length} bridges.");
            Keep(country, bridges);
            return new TorsAnswer.Bridges(bridges, asOf is { } serverTime && (_time.GetUtcNow() - serverTime).Duration() > ClockTolerance);
        }
        catch (Exception error) when (error is WebFailure or ReasonException || error is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            _log($"The bridge service of Tor was not reached: {(error is OperationCanceledException ? "it took too long" : error.Message)}.");
            return new TorsAnswer.NoAnswer(error is WebFailure { IsDateWrong: true } ? new Reason(ReasonCode.ClockWrong, "The certificate of the service is from another time") : (error as ReasonException)?.Reason);
        }
        finally
        {
            if (program is not null) await program.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The click can come before the first connect, which else puts the programs into their folder. The place is held
    /// while the program runs, so that a connect does not take it for one that a crash has left behind.
    /// </summary>
    private static async Task<BridgeProgram> StartProgramAsync(ComputerParts computer, UpstreamProxy? proxy, CancellationToken cancel)
    {
        var place = await new RuntimeFiles(computer.Package, computer.Programs, computer.Time, computer.Log).PrepareAsync(cancel).ConfigureAwait(false);
        try
        {
            return (await BridgeProgram.StartAsync(new EngineParts(place.Folders, computer.TieToUs, computer.Time, computer.Log), proxy, cancel).ConfigureAwait(false)).Holding(place);
        }
        catch
        {
            place.Dispose();
            throw;
        }
    }

    private async Task<LoadResult> LoadAsync(WebWay way, string? country, CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var began = _time.GetUtcNow();
            var throughTor = way is WebWay.ThroughTor;
            if (throughTor ? IsYounger(RenewedAt, Recent) : PublicLists.Kinds.All(kind => IsYounger(_saved.Current.ListOf(kind)?.At, Recent))) return LoadResult.UpToDate;

            using var limit = new CancellationTokenSource(TimeToLoad, _time);
            using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
            try
            {
                await LoadAllAsync(question => _ask(way, question, over.Token), throughTor, country, HasCome).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                _log("Loading the lists took too long. What has come is kept.");
            }

            return PublicLists.Kinds.Any(HasCome) ? LoadResult.Loaded : LoadResult.Failed;

            bool HasCome(Transport kind) => _saved.Current.ListOf(kind)?.At >= began;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Tor's own service is only asked through Tor here, because its name alone tells the provider what the user wants.
    /// </summary>
    private async Task LoadAllAsync(Func<WebQuestion, Task<WebAnswer>> ask, bool throughTor, string? country, Func<Transport, bool> hasCome)
    {
        var hasMap = throughTor && await TryAsync("the map of the countries", async () => KeepMap((await ask(BridgeService.Map).ConfigureAwait(false)).Text)).ConfigureAwait(false);
        var place = 0;
        foreach (var kind in PublicLists.Kinds) place = await LoadListAsync(ask, kind, place).ConfigureAwait(false);
        if (!throughTor) return;

        await TryAsync("the built-in bridges", async () => KeepBuiltIn((await ask(BridgeService.BuiltIn).ConfigureAwait(false)).Text)).ConfigureAwait(false);

        // The bridges of this service are few, so only those get them who probably need them.
        if (country is not null && (BundledData.Countries.RiskOf(country) != Risk.Unknown || !Known.Advice.For(country).IsEmpty))
        {
            await TryAsync("the bridges for the country", async () => Keep(country, (await BridgeService.AskAsync(ask, country).ConfigureAwait(false)).Bridges)).ConfigureAwait(false);
        }

        // Last, because it says that all is done. One that was cut short begins again. Plain bridges do not count, they are
        // only for people who choose them.
        var now = _time.GetUtcNow();
        if (hasMap && (hasCome(Transport.Obfs4) || hasCome(Transport.WebTunnel))) _saved.Update(saved => saved with { RenewedAt = now });
    }

    /// <summary>
    /// Gives the place that it came from, where the next list begins. One that the network blocks often says nothing until its
    /// time is over, and that should happen only once.
    /// </summary>
    private async Task<int> LoadListAsync(Func<WebQuestion, Task<WebAnswer>> ask, Transport kind, int first)
    {
        var addresses = PublicLists.AddressesOf(kind).ToArray();
        for (var tries = 0; tries < addresses.Length; tries++)
        {
            var place = (first + tries) % addresses.Length;
            if (await TryAsync($"the list of {kind} bridges", async () => KeepList(kind, (await ask(new WebQuestion(addresses[place])).ConfigureAwait(false)).Text)).ConfigureAwait(false)) return place;
        }

        return first;
    }

    /// <summary>False: it did not come or it is not worth using.</summary>
    private async Task<bool> TryAsync(string what, Func<Task<bool>> load)
    {
        try
        {
            if (await load().ConfigureAwait(false)) return true;
            _log($"What came for {what} is worse than what is there.");
        }
        catch (WebFailure error)
        {
            _log($"Loading {what} failed: {error.Message}.");
        }

        return false;
    }

    /// <summary>
    /// A new list goes in front. If it is shorter, old bridges fill it up, so the choice never gets smaller.
    /// </summary>
    private bool KeepList(Transport kind, string text)
    {
        if (PublicLists.Choose(text, kind, _random) is not { } fresh) return false;
        var list = SavedList.Of(InFrontOf(Known.ListOf(kind), fresh), _time.GetUtcNow());
        _saved.Update(saved => saved.With(kind, list));
        return true;
    }

    /// <summary>
    /// One that has lost most of its countries is not believed. The one in the program counts too, else it could get smaller
    /// step by step.
    /// </summary>
    private bool KeepMap(string text)
    {
        var now = _time.GetUtcNow();
        if (CircumventionMap.Parse(text, now) is not { } fresh || fresh.Codes.Length * 2 < Math.Max(Known.Advice.Codes.Length, BundledData.Advice.Codes.Length)) return false;
        _saved.Update(saved => saved with { Map = new SavedMap(now, text) });
        return true;
    }

    /// <summary>As for a list: of each kind there are never fewer than before.</summary>
    private bool KeepBuiltIn(string text)
    {
        if (BridgeService.BuiltInBridges(text) is not { IsEmpty: false } fresh) return false;
        var (old, now) = (Known.BuiltIn, _time.GetUtcNow());
        var list = SavedList.Of(fresh.Concat(old).Select(bridge => bridge.Transport).Distinct().SelectMany(kind => InFrontOf([.. old.Where(bridge => bridge.Transport == kind)], [.. fresh.Where(bridge => bridge.Transport == kind)])), now);
        _saved.Update(saved => saved with { BuiltIn = list });
        return true;
    }

    /// <summary>
    /// Bridges that everybody has are no answer. If there are fewer new ones than the last time, old ones for this country
    /// fill them up.
    /// </summary>
    private bool Keep(string? country, ImmutableArray<BridgeLine> bridges)
    {
        var known = Known;
        if (bridges.Without(known.BuiltIn) is not { IsEmpty: false } fresh) return false;
        var answer = new SavedAnswer(country, SavedList.Of(InFrontOf(known.FromTor(country), fresh), _time.GetUtcNow()));
        _saved.Update(saved => saved with { FromTor = answer });
        return true;
    }

    /// <summary>As many as there were before, or more.</summary>
    private static IEnumerable<BridgeLine> InFrontOf(ImmutableArray<BridgeLine> old, ImmutableArray<BridgeLine> fresh) =>
        fresh.Concat(old.Without(fresh)).Take(Math.Max(fresh.Length, old.Length));

    private TimeSpan UntilOld() => IsYounger(RenewedAt, Day) ? RenewedAt!.Value + Day - _time.GetUtcNow() : TimeSpan.Zero;

    /// <summary>False for a time in the future: then the clock was wrong, and nobody knows how old it is.</summary>
    private bool IsYounger(DateTimeOffset? at, TimeSpan age) => _time.GetUtcNow() - at is { } passed && passed >= TimeSpan.Zero && passed < age;

    private static TimeSpan Longer(TimeSpan one, TimeSpan other) => one > other ? one : other;
}
