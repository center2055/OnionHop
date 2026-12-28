using OnionHop.Core.Connecting;
using OnionHop.Tunnel;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>"tor-only on, off, status" with the words and the codes of 3.13 (#94).</summary>
public sealed class TorOnlyCommandTests : IAsyncDisposable
{
    private const string IsOff = "Tor-only mode is OFF.\n";

    private readonly CliBench _bench = new();

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Theory]
    [InlineData(TorOnlyState.Off, IsOff)]
    [InlineData(TorOnlyState.On, "Tor-only mode is ON: Windows Firewall lets only Tor's programs reach the internet, connected or not.\n")]
    [InlineData(TorOnlyState.Damaged, "Tor-only mode is switched on, but a part of it is missing, so programs may get out past Tor. Switch it on again with `tor-only on`, or off with `tor-only off`.\n")]
    public async Task Status_says_what_the_firewall_does_and_asks_for_no_rights_94(TorOnlyState mode, string said)
    {
        _bench.Connection.Helper.Switch(mode);

        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("tor-only", "status"));
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("toronly"));

        Assert.Equal(said + said, _bench.Output);
        Assert.Empty(_bench.Calls.All);
    }

    [Fact]
    public async Task On_lets_only_the_programs_of_Tor_out_and_off_undoes_it_94()
    {
        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("tor-only on", "tor-only off"));

        Assert.Equal(
            """
            Turning Tor-only mode on (Windows Firewall)...
            Tor-only mode is ON: only Tor's programs can reach the internet, also while disconnected. Turn it off with `tor-only off`.
            Windows still looks up the names of websites past Tor. With `connect --mode tun` it does that through Tor too.
            Turning Tor-only mode off...
            Tor-only mode is OFF.

            """.ReplaceLineEndings("\n"),
            _bench.Output);
        Assert.Contains("Tor-only on", _bench.Calls.All);
        Assert.Contains("Tor-only off", _bench.Calls.All);
        Assert.Equal(TorOnlyState.Off, _bench.Connection.Helper.Look().TorOnly);
    }

    [Fact]
    public async Task Off_asks_nobody_when_it_is_off()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("tor-only", "off"));

        Assert.EndsWith(IsOff, _bench.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ask for rights", _bench.Calls.All);
    }

    /// <summary>An uninstaller and a script believe the code.</summary>
    [Theory]
    [InlineData("on", ReasonCode.AdminDeclined, "Changing Windows Firewall needs an Administrator terminal. Start it as Administrator and run this again.\n")]
    [InlineData("off", ReasonCode.NoRightsHere, "Changing Windows Firewall needs an Administrator terminal. Start it as Administrator and run this again.\n")]
    [InlineData("on", ReasonCode.TorOnlyRefused, "Windows refused the Tor-only mode. (The Windows firewall is off (Public).)\n")]
    public async Task What_does_not_work_ends_with_1_and_says_why_94(string word, ReasonCode code, string said)
    {
        if (word == "off") _bench.Connection.Helper.Switch(TorOnlyState.On);
        _bench.Connection.Helper.AnswerToTorOnly = new Reason(code, code == ReasonCode.TorOnlyRefused ? "The Windows firewall is off (Public)." : null);

        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("tor-only", word));

        Assert.Equal(said, _bench.Errors);
        Assert.DoesNotContain("Tor-only mode is", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>Only this makes the internet work again, so nothing else may stand in its way.</summary>
    [Fact]
    public async Task Off_also_works_when_the_settings_cannot_be_read()
    {
        _bench.Connection.Helper.Switch(TorOnlyState.On);
        Directory.CreateDirectory(Path.Combine(_bench.Folder, SettingsFiles.Preferences));

        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("tor-only", "off"));

        Assert.Equal(TorOnlyState.Off, _bench.Connection.Helper.Look().TorOnly);
    }

    [Theory]
    [InlineData("on")]
    [InlineData("status")]
    public async Task Other_systems_do_not_have_it(string word)
    {
        _bench.HasWindowsFirewall = false;

        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("tor-only", word));

        Assert.Equal("Tor-only mode works through Windows Firewall, so it is only available on Windows.\n", _bench.Errors);
    }

    [Fact]
    public async Task Another_word_is_a_typing_mistake()
    {
        Assert.Equal(ExitCodes.WrongUsage, await _bench.RunAsync("tor-only", "maybe"));

        Assert.Contains("tor-only <on|off|status>", _bench.Errors, StringComparison.Ordinal);
        Assert.Empty(_bench.Calls.All);
    }
}
