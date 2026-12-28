using System.Collections.Immutable;
using System.Net.NetworkInformation;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Platform.Linux;
using OnionHop.Platform.MacOS;
using OnionHop.Platform.Windows;

namespace OnionHop.Platform.Proxy;

internal enum PlaceRole
{
    /// <summary>The setting of this desktop. If it cannot be set, the proxy is not set.</summary>
    Decides,

    /// <summary>Some programs look here too. It is set if that works.</summary>
    AlsoSet,

    /// <summary>Belongs to another desktop on the same computer, where an earlier session can have left something.</summary>
    OnlyCleanedUp,
}

internal sealed record ProxyPlace(IProxyStore Store, PlaceRole Role);

/// <summary>
/// The proxy of the system, the same for all systems: write down what is there, change it, read it back, and at the end put
/// back every setting in which our own value still stands. What somebody else has changed meanwhile stays.
/// Never needs an administrator and never touches DNS (#84, 3.13).
/// </summary>
public sealed class SystemProxy : ISystemProxy, IDisposable
{
    /// <summary>A later version has to find the note of a version that has crashed.</summary>
    internal const string NoteFile = "system-proxy-before.txt";

    private const string HeldByAnother = "Another OnionHop that is running has set the proxy.";

    private static readonly ProxyState None = new(null, null, null);

    private readonly ImmutableArray<ProxyPlace> _places;
    private readonly string _notePath;
    private readonly Func<int, bool> _isListening;
    private readonly SemaphoreSlim _turn = new(1);

    // All three only while the proxy is set.
    private ProxyNote? _note;
    private OwnProxy? _own;
    private ImmutableArray<IProxyStore> _set = [];

    internal SystemProxy(ImmutableArray<ProxyPlace> places, string folder, Func<int, bool> isListening) =>
        (_places, _notePath, _isListening) = (places, Path.Combine(folder, NoteFile), isListening);

    /// <param name="folder">
    /// For the note about what was set before. It belongs to this computer, so not a folder that follows the user to others.
    /// </param>
    /// <param name="time">Gives the time limits of the programs that are started.</param>
    public static SystemProxy OfThisComputer(string folder, TimeProvider time) => new(PlacesHere(new ToolRunner(time)), folder, IsListening);

    /// <summary>While our proxy is set: ours only if it stands everywhere, else the first one that is different.</summary>
    public Task<ProxyState?> ReadAsync(CancellationToken cancel) => TakeTurnAsync(async () =>
    {
        var hasSetting = _own is not null;
        var stores = _own is null ? _places.Where(place => place.Role == PlaceRole.Decides).Select(place => place.Store) : _set;
        foreach (var store in stores)
        {
            var read = await store.ReadAsync(cancel).ConfigureAwait(false);
            hasSetting |= read is not null;
            var values = read ?? [];

            // Not every system gets both addresses, so it is compared with what this one looks like with our proxy.
            var expected = _own is null ? None : store.Describe(store.With(values, _own.SocksPort, _own.HttpPort)).FirstOrDefault();
            if (store.Describe(values).FirstOrDefault(state => state != expected) is { } other) return other;
        }

        return _own?.State ?? (hasSetting ? None : null);
    }, cancel);

    public Task<Reason?> SetAsync(LocalPorts ports, bool socksOnly, CancellationToken cancel) => TakeTurnAsync(async () =>
    {
        try
        {
            var own = new OwnProxy(SystemProxyGuard.Own(ports, socksOnly), ports.Socks, socksOnly ? null : ports.Http);

            // With other ports than before, or after a crash, the old values must not count as those of the user.
            if (_own != own && !await PutBackAsync().ConfigureAwait(false)) return NotSet(HeldByAnother);
            _note ??= ProxyNote.TryOpen(_notePath);
            if (_note is null) return NotSet(HeldByAnother);

            _own = own;
            foreach (var place in _places.Where(place => place.Role != PlaceRole.OnlyCleanedUp))
            {
                var problem = await ChangeAsync(place.Store, _note, now => place.Store.With(now, own.SocksPort, own.HttpPort), cancel).ConfigureAwait(false);
                if (problem is not null && place.Role == PlaceRole.Decides) return NotSet(problem);
            }

            return null;
        }
        catch (IOException error)
        {
            return NotSet(error.Message);
        }
    }, cancel);

    public Task<Reason?> StopSearchAsync(CancellationToken cancel) => TakeTurnAsync(async () =>
    {
        try
        {
            foreach (var store in _places.Where(place => place.Role == PlaceRole.Decides).Select(place => place.Store))
            {
                // Mostly there is nothing to do. Then no other OnionHop has to wait for the note.
                if (await store.ReadAsync(cancel).ConfigureAwait(false) is not { } now || store.WithoutSearch(now).SequenceEqual(now)) continue;
                if (_note is null && !await PutBackAsync().ConfigureAwait(false)) return NotSet(HeldByAnother);
                _note ??= ProxyNote.TryOpen(_notePath);
                if (_note is null) return NotSet(HeldByAnother);
                if (await ChangeAsync(store, _note, store.WithoutSearch, cancel).ConfigureAwait(false) is { } problem) return NotSet(problem);
            }

            return null;
        }
        catch (IOException error)
        {
            return NotSet(error.Message);
        }
    }, cancel);

    /// <summary>
    /// Also for the start of the program: it removes what a crashed OnionHop has left, V4 or 3.x. That is needed at the end
    /// too, if such a proxy was what stood there before.
    /// </summary>
    /// <exception cref="IOException">Something of ours is still set. The note stays, so that the next call tries it again.</exception>
    public Task RestoreAsync() => TakeTurnAsync(async () =>
    {
        var own = _own;

        // False: it is the proxy of another OnionHop that is running, and none of our business.
        if (!await PutBackAsync().ConfigureAwait(false)) return false;
        await InEachStoreAsync(async store =>
        {
            if (await store.ReadAsync(CancellationToken.None).ConfigureAwait(false) is not { } now) return;
            var clean = now.GroupBy(value => value.Part).SelectMany(part => WithoutLeftover(store, [.. part], own));
            await WriteAsync(store, now, clean.Reverse(), CancellationToken.None).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return true;
    }, CancellationToken.None);

    /// <summary>Does not put anything back. The note stays for the next start.</summary>
    public void Dispose()
    {
        _note?.Dispose();
        _turn.Dispose();
    }

    private static ImmutableArray<ProxyPlace> PlacesHere(ToolRunner tools)
    {
        if (OperatingSystem.IsWindows()) return [new ProxyPlace(new WindowsProxyStore(new WinInet()), PlaceRole.Decides)];
        if (OperatingSystem.IsMacOS()) return [new ProxyPlace(new MacProxyStore(tools), PlaceRole.Decides)];
        return LinuxDesktops.Places(tools, Environment.GetEnvironmentVariable);
    }

    /// <summary>Whether any program on this computer listens at this port.</summary>
    internal static bool IsListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(listener => listener.Port == port);

    private static Reason NotSet(string detail) => new(ReasonCode.SystemProxyNotSet, detail);

    /// <summary>Null: it is set and was read back.</summary>
    private async Task<string?> ChangeAsync(IProxyStore store, ProxyNote note, Func<ImmutableArray<ProxyValue>, ImmutableArray<ProxyValue>> change, CancellationToken cancel)
    {
        try
        {
            if (await store.ReadAsync(cancel).ConfigureAwait(false) is not { } now) return "There is no desktop here with a proxy setting.";

            var own = change(now);
            note.Add(
            [
                .. from pair in now.Zip(own)
                   where pair.First != pair.Second && !note.Values.Any(noted => IsAbout(noted, store, pair.First))
                   select new NotedValue(store.Name, pair.First.Part, pair.First.Name, pair.First.Value, pair.Second.Value),
            ]);
            await WriteAsync(store, now, own, cancel).ConfigureAwait(false);
            if (!_set.Contains(store)) _set = _set.Add(store);
            return null;
        }
        catch (IOException error)
        {
            return error.Message;
        }
    }

    /// <summary>False: there is a note, but an OnionHop that is running holds it.</summary>
    private async Task<bool> PutBackAsync()
    {
        if (_note is null && !File.Exists(_notePath)) return true;
        var note = _note ?? ProxyNote.TryOpen(_notePath);
        if (note is null) return false;
        try
        {
            // What is not there right now, such as another desktop or a network service, can come back with our proxy in it.
            var missing = ImmutableArray.CreateBuilder<NotedValue>();
            await InEachStoreAsync(async store => missing.AddRange(await PutBackAsync(store, note).ConfigureAwait(false))).ConfigureAwait(false);
            note.KeepOnly(missing.ToImmutable());
            (_own, _set, _note) = (null, [], null);
            return true;
        }
        finally
        {
            // Kept only if it is the note of this session and something of it is still to be done.
            if (_note is null) note.Dispose();
        }
    }

    /// <summary>A problem in one of them does not keep the others from being cleaned up. It is thrown at the end.</summary>
    private async Task InEachStoreAsync(Func<IProxyStore, Task> work)
    {
        IOException? problem = null;
        foreach (var store in _places.Select(place => place.Store))
        {
            try
            {
                await work(store).ConfigureAwait(false);
            }
            catch (IOException error)
            {
                problem ??= error;
            }
        }

        if (problem is not null) throw new IOException(problem.Message, problem);
    }

    /// <returns>What could not be put back, because it is not there.</returns>
    private async Task<IEnumerable<NotedValue>> PutBackAsync(IProxyStore store, ProxyNote note)
    {
        var noted = note.Values.Where(value => value.Place == store.Name).ToList();
        if (noted.Count == 0) return [];
        if (await store.ReadAsync(CancellationToken.None).ConfigureAwait(false) is not { } now)
        {
            return _set.Contains(store) ? throw new IOException("The setting of the desktop is gone.") : noted;
        }

        var before = now.GroupBy(value => value.Part).SelectMany(part => Before(store, [.. part], noted));
        await WriteAsync(store, now, before.Reverse(), CancellationToken.None).ConfigureAwait(false);
        return noted.Where(old => !now.Any(value => IsAbout(old, store, value)));
    }

    /// <summary>
    /// Each value that is still ours as it was before. The switch at the end needs a closer look: it says "by hand" for our
    /// proxy and also for the one that the user has entered meanwhile, and that one has to stay on.
    /// </summary>
    private static IEnumerable<ProxyValue> Before(IProxyStore store, ImmutableArray<ProxyValue> part, List<NotedValue> noted)
    {
        var ours = part.Select(value => Noted(value) is { } old ? value with { Value = old.Own } : value);
        var isOurs = store.Describe(part).SequenceEqual(store.Describe([.. ours]));
        return part.Select(value => Noted(value) is { } old && old.Own == value.Value && (isOurs || value != part[^1]) ? value with { Value = old.Before } : value);

        NotedValue? Noted(ProxyValue value) => noted.Find(old => IsAbout(old, store, value));
    }

    /// <summary>
    /// Writes what is different and looks whether it stands there. The switch is the last one in the order of a store. So a
    /// proxy goes on in this order and off in the reverse one, and never points at half an address.
    /// </summary>
    private static async Task WriteAsync(IProxyStore store, ImmutableArray<ProxyValue> now, IEnumerable<ProxyValue> wanted, CancellationToken cancel)
    {
        ImmutableArray<ProxyValue> changes = [.. wanted.Except(now)];
        if (changes.IsEmpty) return;
        await store.WriteAsync(changes, cancel).ConfigureAwait(false);
        var after = await store.ReadAsync(cancel).ConfigureAwait(false) ?? [];
        if (changes.Except(after).Any()) throw new IOException($"{store.Name} did not keep the change.");
    }

    private static bool IsAbout(NotedValue noted, IProxyStore store, ProxyValue value) =>
        noted.Place == store.Name && noted.Part == value.Part && noted.Name == value.Name;

    /// <param name="store">Where it stands.</param>
    /// <param name="part">What stands there now.</param>
    /// <param name="own">
    /// The proxy of the session that ends. Its ports are open until Tor is gone, which is a moment later, so they do not
    /// count: a crashed 3.x mostly had the same ones.
    /// </param>
    private ImmutableArray<ProxyValue> WithoutLeftover(IProxyStore store, ImmutableArray<ProxyValue> part, OwnProxy? own)
    {
        return store.Describe(part).All(state => SystemProxyGuard.OwnerOf(state, own: null, IsAlive) == ProxyOwner.OwnOld) ? store.Without(part) : part;

        bool IsAlive(int port) => port != own?.SocksPort && port != own?.HttpPort && _isListening(port);
    }

    private sealed record OwnProxy(ProxyState State, int SocksPort, int? HttpPort);

    /// <summary>One after the other, and never on the thread of the caller: every system can take its time here.</summary>
    private Task<T> TakeTurnAsync<T>(Func<Task<T>> work, CancellationToken cancel) => Task.Run(async () =>
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }, cancel);
}
