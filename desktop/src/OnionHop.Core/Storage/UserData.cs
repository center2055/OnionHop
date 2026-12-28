using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Onions;
using OnionHop.Core.Planning;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;

namespace OnionHop.Core.Storage;

/// <summary>Everything the user has chosen or added, from the files in their settings folder. Dispose it to finish the last save.</summary>
public sealed class UserData : IAsyncDisposable
{
    private const string OnionKey = "onion.";

    private readonly ImmutableArray<SafeFile> _files;
    private readonly SafeFile _window;
    private readonly SecretsFile _secrets;

    private UserData(ImmutableArray<SafeFile> files, SafeFile window, SecretsFile secrets, NetworkMemoryFile networks, SiteLists siteLists, Store<SavedLists> publicBridges, Store<RelayList> relays, Store<AppSettings> settings, Store<OwnBridges> bridges, Store<OnionAddresses> onions)
    {
        SiteLists = siteLists;
        _files = files;
        ClosedFiles = [.. files.Where(file => file.IsClosed).Select(file => file.Name)];
        _window = window;
        _secrets = secrets;
        Networks = networks;
        PublicBridges = publicBridges;
        Relays = relays;
        Settings = settings;
        Bridges = bridges;
        Onions = onions;
    }

    public Store<AppSettings> Settings { get; }

    public Store<OwnBridges> Bridges { get; }

    public Store<OnionAddresses> Onions { get; }

    /// <summary>The last list that a Tor has told. Only a copy too, like <see cref="PublicBridges"/>.</summary>
    public Store<RelayList> Relays { get; }

    /// <summary>For the rules for a country or a kind of websites. Copies as well.</summary>
    public SiteLists SiteLists { get; }

    /// <summary>Names of files that were damaged. Their last good content is used if there was one.</summary>
    public ImmutableArray<string> DamagedFiles => [.. _files.Where(file => file.WasDamaged).Select(file => file.Name)];

    /// <summary>
    /// Names of files that could not be opened at the start. What the user has chosen there does not count now, and with
    /// the default for the bridges Tor may be tried directly. So whoever connects has to ask before.
    /// </summary>
    public ImmutableArray<string> ClosedFiles { get; }

    internal NetworkMemoryFile Networks { get; }

    /// <summary>Only a copy of what can be loaded again, so nobody hears of it when it cannot be read or written.</summary>
    internal Store<SavedLists> PublicBridges { get; }

    /// <summary>
    /// Always succeeds: what is missing or damaged is replaced by a copy or by the defaults.
    /// </summary>
    /// <param name="folder">The settings folder of the user.</param>
    /// <param name="system">Some defaults depend on it.</param>
    /// <param name="protection">For the secrets.</param>
    /// <param name="time">For waiting while another program saves.</param>
    /// <param name="log">Gets the names of files, but never a value or a path.</param>
    public static async Task<UserData> OpenAsync(string folder, SystemKind system, ISecretProtection protection, TimeProvider time, Action<string> log)
    {
        SafeFile File(string name, bool isSecret = false) => new(Path.Combine(folder, name), log, isSecret);
        var (settingsFile, bridgesFile, onionsFile, window) = (
            File(Contracts.SettingsFiles.Preferences), File(Contracts.SettingsFiles.Bridges), File(Contracts.SettingsFiles.OnionAddresses), File(Contracts.SettingsFiles.WindowState));
        var secretsFile = File(Contracts.SettingsFiles.Secrets, isSecret: true);
        var secrets = new SecretsFile(secretsFile, protection, log);
        var turns = new FolderLock(folder, time);
        ImmutableArray<SafeFile> files = [settingsFile, bridgesFile, onionsFile, window, secretsFile];

        using var turn = await EnterAsync(turns).ConfigureAwait(false);
        await turns.PatientlyAsync(() => !files.Any(file => file.IsClosed)).ConfigureAwait(false);
        var settings = new Store<AppSettings>(
            turns,
            AppSettings.New(system),
            () => settingsFile.Read(json => AppSettings.FromJson(json, system))?.WithSecrets(secrets.Read()),
            value =>
            {
                // The secrets come first: if they cannot be saved, a new proxy must not get the old login at the next start.
                secrets.Write(name => SettingsRegistry.Find(name) is not null, value.Secrets());
                settingsFile.Write(value.ToJson());
            },
            log);
        var bridges = new Store<OwnBridges>(turns, OwnBridges.Empty, () => bridgesFile.Read(OwnBridges.FromJson), value => bridgesFile.Write(value.ToJson()), log);
        var onions = new Store<OnionAddresses>(
            turns,
            OnionAddresses.Empty,
            () => onionsFile.Read(OnionAddresses.FromJson) is { } addresses ? WithKeys(addresses, secrets.Read()) : null,
            value =>
            {
                // The keys come first, because an address without its key is lost. A key without its address stays if the list
                // was damaged: the file that was put aside still names it.
                secrets.Write(
                    name => name.StartsWith(OnionKey, StringComparison.Ordinal) && !onionsFile.WasDamaged,
                    value.All.ToDictionary(address => OnionKey + address.Id, address => address.Key));
                onionsFile.Write(value.ToJson());
            },
            log);

        var networks = new NetworkMemoryFile(Path.Combine(folder, Contracts.SettingsFiles.Networks));
        var publicFile = File(Contracts.SettingsFiles.PublicBridges);
        var publicBridges = new Store<SavedLists>(turns, SavedLists.Empty, () => publicFile.Read(SavedLists.FromJson), value => publicFile.Write(value.ToJson()), log);
        var relaysFile = File(Contracts.SettingsFiles.Relays);
        var relays = new Store<RelayList>(turns, RelayList.None, () => relaysFile.Read(RelayList.Parse), value => relaysFile.Write(value.ToText()), log);
        return new UserData(files, window, secrets, networks, new SiteLists(Path.Combine(folder, Contracts.Folders.SiteLists), time, log), publicBridges, relays, settings, bridges, onions);
    }

    /// <summary>Settings and ids of onion addresses whose secret is there but cannot be opened, so the user has to enter it again.</summary>
    public ImmutableArray<string> LostSecrets() => Quietly(_secrets.Unreadable, []);

    public WindowPlace? WindowPlace() => Quietly(() => _window.Read(Core.Settings.WindowPlace.FromJson), null);

    /// <summary>It changes with every move of the window and is worth no message if it cannot be saved.</summary>
    public void Remember(WindowPlace place) => Quietly(
        () =>
        {
            _window.Write(place.ToJson());
            return true;
        },
        false);

    /// <summary>Waits until everything is on the disk. False: something could not be written.</summary>
    public async Task<bool> SavedAsync()
    {
        await Task.WhenAll(PublicBridges.SavedAsync(), Relays.SavedAsync()).ConfigureAwait(false);
        var saved = await Task.WhenAll(Settings.SavedAsync(), Bridges.SavedAsync(), Onions.SavedAsync()).ConfigureAwait(false);
        return saved.All(isSaved => isSaved);
    }

    public async ValueTask DisposeAsync() => await SavedAsync().ConfigureAwait(false);

    /// <summary>Null: another program hangs, or the folder is read only. Reading works all the same.</summary>
    private static async Task<IDisposable?> EnterAsync(FolderLock folder)
    {
        try
        {
            return await folder.EnterAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            return null;
        }
    }

    private static OnionAddresses WithKeys(OnionAddresses addresses, IReadOnlyDictionary<string, string> secrets) =>
        new([.. addresses.All.Select(address => address with { Key = secrets.GetValueOrDefault(OnionKey + address.Id) })]);

    private static T Quietly<T>(Func<T> work, T otherwise)
    {
        try
        {
            return work();
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            return otherwise;
        }
    }
}
