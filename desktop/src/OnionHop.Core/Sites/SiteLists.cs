using System.Collections.Concurrent;
using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

namespace OnionHop.Core.Sites;

/// <summary>What is known about one list.</summary>
public enum SiteListState
{
    /// <summary>It is on the disk and counts in every tunnel that starts from now on.</summary>
    Here,

    /// <summary>It comes through Tor while a connection stands.</summary>
    NotYet,

    /// <summary>The public collection has none with this name.</summary>
    DoesNotExist,
}

/// <summary>
/// The public lists that say which addresses belong to a country and which websites to a kind. They stay on the disk, and
/// newer ones come only through Tor. Without its list a rule does nothing, and that never stops a connect (#68).
/// </summary>
public sealed class SiteLists
{
    /// <summary>The pages of the user go first.</summary>
    internal static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(10);

    /// <summary>After a list did not come.</summary>
    internal static readonly TimeSpan UntilNextTry = TimeSpan.FromMinutes(15);

    /// <summary>The collection changes about once a week.</summary>
    internal static readonly TimeSpan OldAfter = TimeSpan.FromDays(7);

    private const string Ending = ".srs";

    private static readonly DateTime LongAgo = DateTime.UnixEpoch.AddDays(1);

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;

    /// <summary>What the collection does not have. Forgotten at the next start, because it can have it then.</summary>
    private readonly ConcurrentDictionary<string, bool> _unknown = new();

    internal SiteLists(string folder, TimeProvider time, Action<string> log) => (_folder, _time, _log) = (folder, time, log);

    /// <summary>Something else is known about a list. Comes on any thread.</summary>
    public event Action? Changed;

    /// <summary>Asks nobody.</summary>
    /// <param name="name">See <see cref="SiteList.NameFor"/>.</param>
    public SiteListState StateOf(string name) =>
        File.Exists(FileOf(name)) ? SiteListState.Here : _unknown.ContainsKey(name) ? SiteListState.DoesNotExist : SiteListState.NotYet;

    /// <summary>For the plan of a tunnel. Null: this rule needs none, or it is not here.</summary>
    internal SiteList? ListOf(SiteRule rule)
    {
        if (SiteList.NameFor(rule.Kind, rule.Value) is not { } name) return null;
        try
        {
            if (!File.Exists(FileOf(name))) return null;
            var content = File.ReadAllBytes(FileOf(name));
            if (IsList(content)) return new SiteList(name, content);
            _log($"{name} is damaged and is loaded anew.");
            File.Delete(FileOf(name));
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            _log($"{name} could not be read ({error.GetType().Name}).");
        }

        return null;
    }

    /// <summary>The program of the tunnel does not take it. A newer one can be better, so it counts as old.</summary>
    internal void Doubt(string name) => TryOnDisk(name, () =>
    {
        if (File.Exists(FileOf(name))) File.SetLastWriteTimeUtc(FileOf(name), LongAgo);
    });

    /// <summary>
    /// Loads what these rules need and what is missing or old. To be started when Tor is connected, and ended together with
    /// the connection. Never fails. Without such a rule nobody is asked.
    /// </summary>
    /// <param name="ask">Asks a website.</param>
    /// <param name="tor">The way through this connection. There is no other one.</param>
    /// <param name="rules">All rules for websites.</param>
    /// <param name="connectionEnds">Also ends a question that is on its way.</param>
    internal async Task KeepFreshAsync(AskWeb ask, WebWay.ThroughTor tor, ImmutableArray<SiteRule> rules, CancellationToken connectionEnds)
    {
        string[] names = [.. rules.Select(rule => SiteList.NameFor(rule.Kind, rule.Value)).OfType<string>().Distinct()];
        try
        {
            for (var pause = HeadStart; names.Length > 0; pause = UntilNextTry)
            {
                await Task.Delay(pause, _time, connectionEnds).ConfigureAwait(false);
                foreach (var name in names.Where(IsWanted)) await LoadAsync(ask, tor, name, connectionEnds).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (connectionEnds.IsCancellationRequested)
        {
            // The connection has ended.
        }
    }

    private bool IsWanted(string name) => StateOf(name) switch
    {
        SiteListState.Here => _time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(FileOf(name)) > OldAfter,
        SiteListState.NotYet => true,
        _ => false,
    };

    private async Task LoadAsync(AskWeb ask, WebWay.ThroughTor tor, string name, CancellationToken cancel)
    {
        try
        {
            var content = await FindAsync(question => ask(tor, question, cancel), name).ConfigureAwait(false);
            if (content is null) _log($"There is no public list {name}. Its rule does nothing.");
            else if (!IsList(content.Value.Span)) _log($"What came for {name} is no list.");
            else Keep(name, content.Value);
            if (content is null) _unknown[name] = true;
        }
        catch (WebFailure error)
        {
            _log($"Loading {name} failed: {error.Message}.");
        }

        Changed?.Invoke();
    }

    /// <summary>People write "ir" for what the collection calls "category-ir", and 3.x took that.</summary>
    /// <returns>Null: there is none.</returns>
    private static async Task<ReadOnlyMemory<byte>?> FindAsync(Func<WebQuestion, Task<WebAnswer>> ask, string name)
    {
        const string Kind = "geosite-", Longer = "geosite-category-";
        var others = name.StartsWith(Kind, StringComparison.Ordinal) && !name.StartsWith(Longer, StringComparison.Ordinal) ? [Longer + name[Kind.Length..]] : Array.Empty<string>();
        foreach (var candidate in others.Prepend(name))
        {
            try
            {
                return (await ask(new WebQuestion(AddressOf(candidate)) { MostBytes = SiteList.MaxBytes }).ConfigureAwait(false)).Content;
            }
            catch (WebFailure error) when (error.IsNotThere)
            {
                // The next name, if there is one.
            }
        }

        return null;
    }

    internal static Uri AddressOf(string name) =>
        new($"https://raw.githubusercontent.com/SagerNet/sing-{(name.StartsWith("geoip-", StringComparison.Ordinal) ? "geoip" : "geosite")}/rule-set/{name}{Ending}");

    /// <summary>These letters stand in front of every list for the tunnel program. A page with an error has none.</summary>
    private static bool IsList(ReadOnlySpan<byte> content) => content.Length is > 4 and <= SiteList.MaxBytes && content.StartsWith("SRS"u8);

    /// <summary>In one step, so that nobody ever reads half of it.</summary>
    private void Keep(string name, ReadOnlyMemory<byte> content) => TryOnDisk(name, () =>
    {
        Directory.CreateDirectory(_folder);
        var fresh = FileOf(name) + ".new";
        File.WriteAllBytes(fresh, content.Span);
        File.SetLastWriteTimeUtc(fresh, _time.GetUtcNow().UtcDateTime);
        File.Move(fresh, FileOf(name), overwrite: true);
        _log($"The list {name} has come. It counts from the next connect on.");
    });

    private void TryOnDisk(string name, Action change)
    {
        try
        {
            change();
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            _log($"{name} could not be written ({error.GetType().Name}).");
        }
    }

    private string FileOf(string name) => Path.Combine(_folder, name + Ending);
}
