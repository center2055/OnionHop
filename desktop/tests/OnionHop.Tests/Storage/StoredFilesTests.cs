using System.Reflection;
using OnionHop.Core;
using OnionHop.Core.Storage;

namespace OnionHop.Tests.Storage;

public sealed class StoredFilesTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("onionhop-test-");

    private string Settings => Path.Combine(_root.FullName, "settings");

    private string Programs => Path.Combine(_root.FullName, "programs");

    public void Dispose() => _root.Delete(recursive: true);

    /// <summary>The folders are those of 3.x, and whoever goes back to it must find everything.</summary>
    [Fact]
    public void Everything_of_V4_is_deleted_and_nothing_of_3x()
    {
        Put(Settings, "preferences.json", "preferences.json.last-good", "bridges.json.broken", "secrets.json", "secrets.json.new", "secrets.json.last-good", "write.lock", "crash-report.txt");
        Put(Path.Combine(Programs, "tor-data-4", "keys"), "state");
        Put(Path.Combine(Programs, "tor-data-4-2"), "state");
        Put(Path.Combine(Settings, "site-lists"), "geoip-de.srs");
        Put(Settings, "settings.json", "saved-bridges.json", "onion-services.json", "system-proxy-before.txt");
        Put(Path.Combine(Programs, "tor-data"), "state");
        Put(Path.Combine(Programs, "tor-data-40"), "of somebody else");
        Put(Path.Combine(Programs, "tor"), "tor.exe");

        Assert.Empty(StoredFiles.Delete(Settings, Programs));

        Assert.Equal(["onion-services.json", "saved-bridges.json", "settings.json", "system-proxy-before.txt"], Names(Directory.GetFiles(Settings)));
        Assert.Empty(Directory.GetDirectories(Settings));
        Assert.Equal(["tor", "tor-data", "tor-data-40"], Names(Directory.GetDirectories(Programs)));
    }

    [Fact]
    public void No_file_of_V4_is_forgotten() => Assert.Equal(
        typeof(Contracts.SettingsFiles).GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (string)field.GetValue(null)!).Order(StringComparer.Ordinal),
        StoredFiles.Names.Order(StringComparer.Ordinal));

    [Fact]
    public void Nothing_that_was_stored_is_no_mistake() => Assert.Empty(StoredFiles.Delete(Settings, Programs));

    /// <summary>Only Windows keeps a file that somebody has open.</summary>
    [Fact]
    public void What_cannot_be_deleted_is_named_and_the_rest_goes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file that somebody has open");
        Put(Settings, "preferences.json", "bridges.json", "secrets.json");
        using var held = new FileStream(Path.Combine(Settings, "bridges.json"), FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Equal([Path.Combine(Settings, "bridges.json")], StoredFiles.Delete(Settings, Programs));
        Assert.Equal(["bridges.json"], Names(Directory.GetFiles(Settings)));
    }

    private static void Put(string folder, params string[] names)
    {
        Directory.CreateDirectory(folder);
        foreach (var name in names) File.WriteAllText(Path.Combine(folder, name), "content");
    }

    private static IEnumerable<string> Names(IEnumerable<string> paths) => paths.Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal);
}
