using System;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

/// <summary>
/// The apps picked for split tunneling have to be found whatever their upper and lower case and with
/// spaces in the name: an app no rule matches connects directly, without a word to the user.
/// </summary>
public sealed class SplitTunnelAppMatchTests
{
    private static JsonElement[] Rules(string torApp, string section)
    {
        using var doc = JsonDocument.Parse(VpnConfigBuilder.BuildJson(
            hybridRouting: true, secureDns: true, socksPort: 9050,
            torAppProcessNames: [torApp], bypassAppProcessNames: [],
            routeAllWebTrafficThroughTor: false, blockQuicForTorApps: false, blockUdpTraffic: true,
            dohServer: null, dohServerPort: 443, dohPath: null, tunStack: "mixed", tunMtu: null, tunStrictRoute: true));
        return doc.RootElement.GetProperty(section).GetProperty("rules").EnumerateArray().Select(r => r.Clone()).ToArray();
    }

    [Theory]
    [InlineData("Discord.exe", @"C:\Users\Jane Doe\AppData\Local\Discord\discord.exe")]
    [InlineData("chrome.exe", @"C:\Program Files\Google\Chrome\Application\Chrome.EXE")]
    [InlineData("Epic Games Launcher.exe", @"D:\Epic Games\Epic Games Launcher.exe")]
    [InlineData("Google Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome")]
    [InlineData("Google Chrome", "/Applications/Google Chrome.app/Contents/Frameworks/Google Chrome Framework.framework/Versions/130.0.0.0/Helpers/Google Chrome Helper.app/Contents/MacOS/Google Chrome Helper")]
    [InlineData("firefox", "/Applications/Firefox.app/Contents/MacOS/plugin-container.app/Contents/MacOS/plugin-container")]
    [InlineData("Notepad++ (x64) [2]{3}.exe", @"C:\Tools\notepad++ (x64) [2]{3}.exe")]
    [InlineData("Телеграм.exe", @"C:\Tools\телеграм.exe")]
    public void An_app_goes_through_tor_with_its_lookups_and_udp_blocked(string picked, string path)
    {
        var route = Rules(picked, "route").Where(r => r.IsForApp(path)).ToArray();

        Assert.Equal(["block", "tor"], route.Select(r => r.GetProperty("outbound").GetString()));
        Assert.Equal("remote-tor", Assert.Single(Rules(picked, "dns"), r => r.IsForApp(path)).GetProperty("server").GetString());
    }

    [Theory]
    [InlineData("chrome.exe", @"C:\Tools\notchrome.exe")]
    [InlineData("chrome.exe", @"C:\chrome.exe\other.exe")]
    [InlineData("chrome.exe", @"C:\Tools\chromeXexe")]
    [InlineData("Google Chrome", "/Applications/Google Chrome Canary.app/Contents/MacOS/Google Chrome Canary")]
    [InlineData("Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome")]
    [InlineData("steam", "/home/jane/steam.apps/other")]
    public void Other_apps_are_left_alone(string picked, string path)
    {
        Assert.DoesNotContain(Rules(picked, "route"), r => r.IsForApp(path));
    }
}

internal static class SplitTunnelRuleExtensions
{
    /// <summary>Reads a rule the way sing-box does: any of the patterns, somewhere in the program's full path.</summary>
    public static bool IsForApp(this JsonElement rule, string programPath) =>
        rule.TryGetProperty("process_path_regex", out var patterns)
        && patterns.EnumerateArray().Any(p => Regex.IsMatch(programPath, p.GetString()!));
}
