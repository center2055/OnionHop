using System.Reflection;
using OnionHopV3.App.ViewModels;
using OnionHopV3.Cli;
using OnionHopV3.Core.Models;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>Whatever replaces or empties the user's own bridge list first puts its bridges into the saved library.</summary>
[Collection(AppState)]
public sealed class OwnBridgesKeptTests
{
    /// <summary>For tests that build the whole view model: they share the settings and the library in the sandbox.</summary>
    internal const string AppState = "App state";

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Found = "obfs4 192.0.2.99:443 74FAD13168806246602538555B5521A0383A1875 cert=public iat-mode=0";

    private static string PrivateBridge(string name) =>
        $"obfs4 192.0.2.10:443 A143C79FF77B4354E98907944F8B1966C30DBC58 cert={name} iat-mode=0";

    private static void AssertInLibrary(string line) =>
        Assert.Contains(line, new SavedBridgeStore().Load().Select(entry => entry.Line));

    [Fact]
    public void Use_working_as_bridges_on_the_scanner_page()
    {
        using var state = new AppStateViewModel();
        var scanner = new BridgeScannerPageViewModel(state);
        ((List<string>)typeof(BridgeScannerPageViewModel).GetField("_workingLines", Hidden)!.GetValue(scanner)!).Add(Found);
        state.CustomBridges = PrivateBridge("scanner");

        scanner.ApplyWorkingAsCustomBridgesCommand.Execute(null);

        Assert.Equal(Found, state.CustomBridges);
        AssertInLibrary(PrivateBridge("scanner"));
        Assert.Contains(PrivateBridge("scanner"), scanner.Saved.Items.Select(row => row.Line));
        Assert.Equal("Scanner.AppliedAndKept", scanner.ProgressText); // The key: no language is loaded here.
    }

    [Fact]
    public void Restore_defaults()
    {
        // Only its part about the bridges: the whole of it also writes the system's autostart entry.
        using var state = new AppStateViewModel { CustomBridges = PrivateBridge("defaults") };

        state.EmptyOwnBridgeList();

        Assert.Equal(string.Empty, state.CustomBridges);
        AssertInLibrary(PrivateBridge("defaults"));
    }

    [Fact]
    public async Task Scan_use_in_the_command_line()
    {
        var settings = new SettingsService();
        settings.Save(new UserSettings { CustomBridges = PrivateBridge("cli") });
        await using var host = new CliHost();

        typeof(CliHost).GetMethod("ApplyBridgesAsCustom", Hidden)!.Invoke(host, [new[] { Found }]);

        Assert.Equal(Found, settings.Load()!.CustomBridges);
        AssertInLibrary(PrivateBridge("cli"));
    }
}
