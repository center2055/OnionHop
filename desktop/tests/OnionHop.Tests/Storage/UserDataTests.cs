using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Bridges;
using OnionHop.Core.Onions;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Storage;

public sealed class UserDataTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("onionhop-test-");
    private readonly FakeSecretProtection _protection = new();
    private readonly List<string> _log = [];

    private string Folder => Path.Combine(_root.FullName, "OnionHop");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task Everything_is_there_again_after_a_restart()
    {
        await using (var data = await OpenAsync())
        {
            data.Settings.Update(settings => settings.With(SettingsRegistry.Block, false).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word")));
            data.Bridges.Update(bridges => bridges.Add(OwnBridges.Read(Sample.Obfs4())));
            data.Onions.Update(onions => onions.Add([Onion("1")]));
            data.Remember(new WindowPlace(-10, 20, 1100, 700.5, Maximized: true));
        }

        await using var again = await OpenAsync();
        Assert.False(again.Settings.Current.IsChanged(SettingsRegistry.UpstreamAddress));
        Assert.Equal(new ProxyLogin("jane", "secret word"), again.Settings.Current.Get(SettingsRegistry.UpstreamLogin));
        Assert.Equal(Sample.Obfs4(), Assert.Single(again.Bridges.Current.Usable).Raw);
        Assert.Equal([Onion("1")], again.Onions.Current.All);
        Assert.Equal(new WindowPlace(-10, 20, 1100, 700.5, Maximized: true), again.WindowPlace());
        Assert.Empty(again.DamagedFiles);
        Assert.Empty(again.LostSecrets());
        Assert.Empty(_log);
    }

    [Fact]
    public async Task Secrets_stand_in_one_file_only_and_never_as_they_are()
    {
        await using (var data = await OpenAsync())
        {
            data.Settings.Update(settings => settings.With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word")));
            data.Onions.Update(onions => onions.Add([Onion("1")]));
        }

        Assert.All(Directory.GetFiles(Folder), path =>
        {
            Assert.DoesNotContain("secret word", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.DoesNotContain("key of 1", File.ReadAllText(path), StringComparison.Ordinal);
        });
        Assert.Contains("onion.1", File.ReadAllText(Path.Combine(Folder, "secrets.json")), StringComparison.Ordinal);
    }

    /// <summary>For example after somebody has given the user a new Windows password.</summary>
    [Fact]
    public async Task A_secret_that_cannot_be_opened_is_named_and_kept()
    {
        await using (var data = await OpenAsync()) data.Onions.Update(onions => onions.Add([Onion("1"), Onion("2")]));
        var before = File.ReadAllText(Path.Combine(Folder, "secrets.json"));
        _protection.Refuses = true;

        await using (var data = await OpenAsync())
        {
            Assert.Equal(["onion.1", "onion.2"], data.LostSecrets().Order(StringComparer.Ordinal));
            Assert.All(data.Onions.Current.All, onion => Assert.Null(onion.Key));
            data.Onions.Update(onions => onions.Add([Onion("3")]));
            await data.SavedAsync();
            Assert.Equal(before, File.ReadAllText(Path.Combine(Folder, "secrets.json")));
            Assert.Equal("key of 3", data.Onions.Current.All[2].Key);
        }

        _protection.Refuses = false;
        await using var again = await OpenAsync();
        Assert.Equal(["key of 1", "key of 2", null], again.Onions.Current.All.Select(onion => onion.Key));
        Assert.DoesNotContain(_log, line => line.Contains("key of", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_removed_address_takes_its_key_with_it()
    {
        await using (var data = await OpenAsync())
        {
            data.Onions.Update(onions => onions.Add([Onion("1"), Onion("2")]));
            await data.SavedAsync();
            data.Onions.Update(onions => new OnionAddresses(onions.All.RemoveAll(onion => onion.Id == "1")));
        }

        Assert.DoesNotContain("onion.1", File.ReadAllText(Path.Combine(Folder, "secrets.json")), StringComparison.Ordinal);
        Assert.DoesNotContain("onion.1", File.ReadAllText(Path.Combine(Folder, "secrets.json.last-good")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keys_outlive_a_damaged_list_of_addresses()
    {
        await using (var data = await OpenAsync()) data.Onions.Update(onions => onions.Add([Onion("1")]));
        File.WriteAllText(Path.Combine(Folder, "onion-addresses.json"), "");

        await using (var data = await OpenAsync())
        {
            Assert.Equal(["onion-addresses.json"], data.DamagedFiles);
            data.Onions.Update(onions => onions.Add([Onion("2")]));
        }

        Assert.Contains("onion.1", File.ReadAllText(Path.Combine(Folder, "secrets.json")), StringComparison.Ordinal);
    }

    /// <summary>In 3.x the app and the command line overwrote each other's settings.</summary>
    [Fact]
    public async Task Two_programs_at_the_same_time_lose_nothing()
    {
        await using (var app = await OpenAsync())
        await using (var commandLine = await OpenAsync())
        {
            Parallel.For(1, 41, number => (number % 2 == 0 ? app : commandLine).Bridges.Update(bridges => bridges.Add(OwnBridges.Read(Sample.Obfs4(number)))));
            app.Settings.Update(settings => settings.With(SettingsRegistry.Block, false));
            commandLine.Settings.Update(settings => settings.With(SettingsRegistry.ShareLan, true));
            Assert.True(await app.SavedAsync());
            Assert.True(await commandLine.SavedAsync());
        }

        await using var again = await OpenAsync();
        Assert.Equal(40, again.Bridges.Current.All.Length);
        Assert.False(again.Settings.Current.Get(SettingsRegistry.Block));
        Assert.True(again.Settings.Current.Get(SettingsRegistry.ShareLan));
    }

    /// <summary>After a start with sudo, for example, the file belongs to somebody else.</summary>
    [Fact]
    public async Task Secrets_that_cannot_be_read_cost_no_other_setting()
    {
        await using (var data = await OpenAsync())
        {
            data.Settings.Update(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.Always).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word")));
            data.Onions.Update(onions => onions.Add([Onion("1")]));
        }

        using (Hold("secrets.json"))
        {
            await using var data = await OpenAsync();
            Assert.Equal(["secrets.json"], data.ClosedFiles);
            Assert.Equal(BridgeUse.Always, data.Settings.Current.Get(SettingsRegistry.Bridges));
            Assert.Null(Assert.Single(data.Onions.Current.All).Key);

            data.Settings.Update(settings => settings.With(SettingsRegistry.ShareLan, true));
            Assert.True(await data.SavedAsync());
            data.Settings.Update(settings => settings.With(SettingsRegistry.UpstreamAddress, new ProxyAddress("other.example", 1080)).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "new word")));
            Assert.False(await data.SavedAsync());
        }

        // Nobody has removed the key, it was only not there for a while. And the old login does not go to a new proxy.
        await using var again = await OpenAsync();
        Assert.Empty(again.ClosedFiles);
        Assert.True(again.Settings.Current.Get(SettingsRegistry.ShareLan));
        Assert.False(again.Settings.Current.IsChanged(SettingsRegistry.UpstreamAddress));
        Assert.Equal(new ProxyLogin("jane", "secret word"), again.Settings.Current.Get(SettingsRegistry.UpstreamLogin));
        Assert.Equal([Onion("1")], again.Onions.Current.All);
    }

    [Fact]
    public async Task A_running_program_keeps_its_secrets_while_the_file_cannot_be_read()
    {
        await using var data = await OpenAsync();
        data.Settings.Update(settings => settings.With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word")));
        await data.SavedAsync();

        using (Hold("secrets.json"))
        {
            data.Settings.Update(settings => settings.With(SettingsRegistry.ShareLan, true));
            Assert.True(await data.SavedAsync());
        }

        Assert.Equal(new ProxyLogin("jane", "secret word"), data.Settings.Current.Get(SettingsRegistry.UpstreamLogin));
    }

    /// <summary>With the defaults Tor may be tried directly, although the user has chosen bridges.</summary>
    [Fact]
    public async Task A_file_that_is_held_during_the_start_is_waited_for()
    {
        await using (var data = await OpenAsync()) data.Settings.Update(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.Always));
        var time = new FakeTimeProvider();
        var held = Hold("preferences.json");

        var opening = UserData.OpenAsync(Folder, SystemKind.Windows, _protection, time, _log.Add);
        Assert.False(opening.IsCompleted);
        held.Dispose();
        while (!opening.IsCompleted) time.Advance(TimeSpan.FromMilliseconds(100));

        await using var late = await opening.InTimeAsync();
        Assert.Equal(BridgeUse.Always, late.Settings.Current.Get(SettingsRegistry.Bridges));
        Assert.Empty(late.ClosedFiles);
    }

    [Fact]
    public async Task A_file_that_stays_closed_is_named()
    {
        await using (var data = await OpenAsync()) data.Settings.Update(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.Always));
        using var held = Hold("preferences.json");

        await using var late = await OpenAsync();

        Assert.Equal(["preferences.json"], late.ClosedFiles);
        Assert.Empty(late.DamagedFiles);
    }

    /// <summary>For example after somebody has edited it by hand.</summary>
    [Fact]
    public async Task A_file_that_is_damaged_while_the_program_runs_gets_everything_it_knows()
    {
        await using (var data = await OpenAsync())
        {
            data.Settings.Update(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.Always));
            await data.SavedAsync();
            data.Settings.Update(settings => settings.With(SettingsRegistry.Block, false));
            await data.SavedAsync();
            File.AppendAllText(Path.Combine(Folder, "preferences.json"), "}");
            data.Settings.Update(settings => settings.With(SettingsRegistry.ShareLan, true));
        }

        await using var again = await OpenAsync();
        Assert.Equal(BridgeUse.Always, again.Settings.Current.Get(SettingsRegistry.Bridges));
        Assert.False(again.Settings.Current.Get(SettingsRegistry.Block));
        Assert.True(again.Settings.Current.Get(SettingsRegistry.ShareLan));
    }

    [Fact]
    public async Task A_copied_address_without_an_id_of_its_own_does_not_stop_the_saving()
    {
        await using (var data = await OpenAsync()) data.Onions.Update(onions => onions.Add([Onion("1"), Onion("2")]));
        var file = Path.Combine(Folder, "onion-addresses.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"id\": \"2\"", "\"id\": \"1\"", StringComparison.Ordinal));

        await using var again = await OpenAsync();
        again.Onions.Update(onions => onions.Add([Onion("3")]));

        Assert.True(await again.SavedAsync());
        Assert.Equal(["1", "3"], again.Onions.Current.All.Select(onion => onion.Id));
    }

    [Fact]
    public async Task Damaged_files_never_stop_the_start()
    {
        Directory.CreateDirectory(Folder);
        string[] names = ["preferences.json", "bridges.json", "onion-addresses.json", "secrets.json", "window-state.json", "networks.json"];
        foreach (var name in names) File.WriteAllText(Path.Combine(Folder, name), "{ \"bridges\": 5");

        await using var data = await OpenAsync();

        Assert.Null(data.WindowPlace());
        Assert.Empty(data.LostSecrets());
        Assert.Equal(AppSettings.New(SystemKind.Windows), data.Settings.Current);
        Assert.Equal(OwnBridges.Empty, data.Bridges.Current);
        Assert.Equal(names.SkipLast(1).Order(StringComparer.Ordinal), data.DamagedFiles.Order(StringComparer.Ordinal));
        data.Settings.Update(settings => settings.With(SettingsRegistry.Block, false));
        Assert.True(await data.SavedAsync());
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("-700", false)]
    [InlineData("1e999", false)]
    [InlineData("700", true)]
    public async Task A_window_that_nobody_could_see_does_not_count(string height, bool counts)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "window-state.json"), $$"""{ "x": 1, "y": 2, "width": 900, "height": {{height}}, "maximized": false }""");

        await using var data = await OpenAsync();

        Assert.Equal(counts, data.WindowPlace() is not null);
    }

    /// <summary>The file of 3.x, and that of a V4 before this was saved.</summary>
    [Fact]
    public async Task In_a_file_that_says_nothing_about_the_menu_it_is_open()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "window-state.json"), """{ "x": 1, "y": 2, "width": 900, "height": 700, "maximized": false }""");

        await using var data = await OpenAsync();

        Assert.Equal(new WindowPlace(1, 2, 900, 700, false), data.WindowPlace());
        Assert.False(data.WindowPlace()!.MenuFolded);
    }

    /// <summary>A file with the name of the folder: nothing can be read or written there.</summary>
    [Fact]
    public async Task Without_a_folder_the_settings_count_until_the_program_ends()
    {
        File.WriteAllText(Folder, "");

        await using var data = await OpenAsync();
        data.Settings.Update(settings => settings.With(SettingsRegistry.Block, false));

        Assert.False(await data.SavedAsync());
        Assert.False(data.Settings.Current.Get(SettingsRegistry.Block));
        data.Remember(new WindowPlace(0, 0, 1, 1, Maximized: false));
        Assert.Null(data.WindowPlace());
        Assert.Empty(data.LostSecrets());
    }

    /// <summary>Windows closes the file for others, elsewhere .NET does it for programs like this one.</summary>
    private FileStream Hold(string name) => new(Path.Combine(Folder, name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    private static OnionAddress Onion(string id) => new(id, "My site", 80, "127.0.0.1", 8080, "abc") { Key = $"key of {id}" };

    private Task<UserData> OpenAsync() => UserData.OpenAsync(Folder, SystemKind.Windows, _protection, TimeProvider.System, _log.Add);
}
