using System.Collections.Immutable;
using System.Net.Sockets;
using System.Security.Authentication;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>One test from its first contact to its last. Two tests at the same time share nothing.</summary>
internal sealed class TestRun(TestDoor door, ServerCheck servers, Func<CancellationToken, Task<BridgeProgram>> startProgram, TimeProvider time, CancellationToken over) : IAsyncDisposable
{
    /// <summary>More at the same time disturb each other on a slow line, and look strange to the provider.</summary>
    private const int AtOnce = 8;

    /// <summary>A bridge that needs longer for a few small messages is of no use.</summary>
    private static readonly TimeSpan TimeForOne = TimeSpan.FromSeconds(5);

    /// <summary>So many obfs4 bridges without an answer are a reason to look at the bridge program itself.</summary>
    private const int Suspicious = 3;

    /// <summary>One is not enough: by chance lyrebird 0.10 refuses about one WebTunnel connection in six (measured).</summary>
    private const int TriesForProgram = 3;

    private Task<BridgeProgram>? _program;
    private Reason? _problem;

    /// <summary>Gives what is wrong with this computer. Null: nothing was seen.</summary>
    public async Task<Reason?> AskAllAsync(ImmutableArray<Contact> contacts, int enough, TestNotes notes)
    {
        if (contacts.IsEmpty) return null;
        if (await WhyNoProxyAsync().ConfigureAwait(false) is { } noProxy) return noProxy;
        var open = new List<Task<ContactResult?>>();
        for (var next = 0; ;)
        {
            // Never more than answers are missing, so nobody is contacted for nothing.
            while (next < contacts.Length && open.Count < Math.Min(AtOnce, enough - notes.Works) && !over.IsCancellationRequested) open.Add(AskAsync(contacts[next++]));
            if (open.Count == 0) break;
            var done = await Task.WhenAny(open).ConfigureAwait(false);
            open.Remove(done);
            if (await done.ConfigureAwait(false) is { } result) notes.Add(result);
        }

        return _problem ?? await WhyNoObfs4Async(notes.All).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        // The exception was seen by the contact that wanted the program.
        if (_program is not null) await ((Task)_program).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_program?.IsCompletedSuccessfully == true) await (await _program.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Without its proxy this computer reaches nobody, and all bridges would look dead (#88).</summary>
    private async Task<Reason?> WhyNoProxyAsync()
    {
        using var limit = new CancellationTokenSource(TimeForOne, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(over, limit.Token);
        try
        {
            await door.CheckProxyAsync(both.Token).ConfigureAwait(false);
            return null;
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException)
        {
            return over.IsCancellationRequested ? null : new Reason(ReasonCode.UpstreamProxyFailed, "The bridge test does not reach it");
        }
    }

    /// <summary>Never fails. Null: the test was over before the answer, so nobody knows.</summary>
    private async Task<ContactResult?> AskAsync(Contact contact)
    {
        try
        {
            // Its start takes a moment, for which the bridge can do nothing.
            var program = contact.Kind == Transport.Obfs4 ? await ProgramAsync().ConfigureAwait(false) : null;
            using var limit = new CancellationTokenSource(TimeForOne, time);
            using var both = CancellationTokenSource.CreateLinkedTokenSource(over, limit.Token);
            var began = time.GetTimestamp();
            await (contact switch
            {
                Contact.Bridge { Line: { Transport: Transport.Obfs4 } line } => door.MayContact(line.Host) ? ShakeHandsAsync(program!, line, both.Token) : throw new NotAskedException("It is an address at home"),
                Contact.Bridge { Line: { Transport: Transport.WebTunnel } line } => servers.WebTunnelAsync(line, both.Token),
                Contact.Bridge { Line: var line } => servers.RelayAsync(line, both.Token),
                Contact.Front { Check: var check } => servers.FrontAsync(check, "/", both.Token),
                Contact.Cache { Check: var check, Path: var path } => servers.FrontAsync(check, path, both.Token),
                Contact.Host { Name: var name } => servers.HostAsync(name, both.Token),
                _ => throw new NotAskedException("Nobody knows how"),
            }).ConfigureAwait(false);
            return new ContactResult(contact, TestAnswer.Works, (int)time.GetElapsedTime(began).TotalMilliseconds);
        }
        catch (Exception) when (over.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is NotAskedException or ReasonException)
        {
            _problem ??= (error as ReasonException)?.Reason;
            return new ContactResult(contact, TestAnswer.NotAsked);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or SocketException or AuthenticationException or RefusedException)
        {
            return new ContactResult(contact, TestAnswer.Silent, IsDateWrong: error is WrongDateException);
        }
    }

    /// <summary>The contacts begin one after the other, so there is never a second program.</summary>
    private Task<BridgeProgram> ProgramAsync() => _program ??= startProgram(over);

    private static async Task ShakeHandsAsync(BridgeProgram program, BridgeLine bridge, CancellationToken cancel) =>
        await (await program.ConnectAsync(bridge, cancel).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);

    /// <summary>
    /// If no obfs4 bridge answers the program, but WebTunnel bridges have just answered OnionHop itself, the program goes to
    /// those. If it gets nothing there either, it is this computer that does not let it out (#74).
    /// </summary>
    private async Task<Reason?> WhyNoObfs4Async(ImmutableArray<TestedBridge> tested)
    {
        var obfs4 = tested.Where(one => one.Bridge.Transport == Transport.Obfs4 && one.Answer != TestAnswer.NotAsked).ToList();
        var others = tested.Where(one => one.Bridge.Transport == Transport.WebTunnel && one.Answer == TestAnswer.Works).Select(one => one.Bridge).ToList();
        if (obfs4.Count < Suspicious || obfs4.Exists(one => one.Answer == TestAnswer.Works) || others.Count == 0) return null;

        var program = await ProgramAsync().ConfigureAwait(false);
        using var limit = new CancellationTokenSource(TimeForOne, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(over, limit.Token);
        try
        {
            var tries = Enumerable.Range(0, TriesForProgram).Select(number => ReachesAsync(program, others[number % others.Count], both.Token));
            var reached = await Task.WhenAll(tries).ConfigureAwait(false);
            return reached.Contains(true) || over.IsCancellationRequested ? null : new Reason(ReasonCode.TransportBlockedLocally, "Bridges answer OnionHop, but not the bridge program");
        }
        catch (ReasonException error)
        {
            return error.Reason;
        }
    }

    private static async Task<bool> ReachesAsync(BridgeProgram program, BridgeLine bridge, CancellationToken cancel)
    {
        try
        {
            await ShakeHandsAsync(program, bridge, cancel).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is OperationCanceledException or IOException)
        {
            return false;
        }
    }
}
