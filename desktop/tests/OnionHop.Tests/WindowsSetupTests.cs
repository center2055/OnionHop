using System.Text.RegularExpressions;
using OnionHop.Core;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.Guards;
using OnionHop.Tunnel;

namespace OnionHop.Tests;

/// <summary>
/// The setup is written in a language of its own and cannot take its names from <see cref="Contracts"/>. What it does is
/// tried on GitHub, see ci/setup-preview.ps1, ci/setup-real.ps1 and ci/setup-turns.ps1.
/// </summary>
public sealed partial class WindowsSetupTests
{
    private static readonly string Script = Read("OnionHop.iss");
    private static readonly string Code = Read("common.iss") + Read("old-version.iss");

    /// <summary>The real form takes the place of an OnionHop 3, which has these names.</summary>
    [Fact]
    public void The_real_form_has_the_names_of_3_x() => Assert.Equal(
        new Dictionary<string, string>
        {
            ["Program"] = Contracts.Programs.App + ".exe",
            ["Helper"] = ProtectedFolders.HelperName,
            ["Tunnel"] = ProtectedFolders.TunnelProgramName,
            ["Mark"] = Contracts.WindowsHelper.SetupMark,
            ["Id"] = Contracts.WindowsSetup.AppId,
            ["Name"] = "OnionHop V3",
            ["Folder"] = $@"{{localappdata}}\{Contracts.WindowsSetup.AppFolder}",
            ["Shortcut"] = @"{group}\OnionHop V3",
            ["DesktopShortcut"] = @"{userdesktop}\OnionHop V3",
            ["SetupFile"] = Path.GetFileNameWithoutExtension(Contracts.Releases.WindowsSetup),
            ["AutoStart"] = Contracts.AutoStart.WindowsValueName,
        },
        Defined(preview: false));

    /// <summary>With one name in common it would take something away from an OnionHop 3 on the same computer.</summary>
    [Fact]
    public void The_preview_shares_no_name_with_3_x()
    {
        const string name = Contracts.WindowsSetup.PreviewName;

        var preview = Defined(preview: true);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Id"] = Contracts.WindowsSetup.PreviewId,
                ["Name"] = name,
                ["Folder"] = $@"{{commonpf}}\{name}",
                ["Shortcut"] = $@"{{commonprograms}}\{name}",
                ["DesktopShortcut"] = $@"{{commondesktop}}\{name}",
                ["SetupFile"] = "OnionHop-Preview-Setup-",
                ["AutoStart"] = Contracts.AutoStart.WindowsValueName + "-preview",
            },
            preview);
        Assert.Empty(preview.Values.Intersect(Defined(preview: false).Values));
    }

    [Fact]
    public void It_uses_the_places_that_the_program_uses()
    {
        Assert.Contains($@"{{commonpf}}\{Contracts.WindowsHelper.ProgramsFolder}\{{#Version}}""; Flags: ignoreversion", Script);
        Assert.Contains(Contracts.WindowsSetup.UninstallKey + "{#Id}" + Contracts.WindowsSetup.UninstallKeySuffix, Script);
        Assert.Contains($"RunKey = '{Contracts.AutoStart.WindowsRunKey}'", Script);
        Assert.Contains($@"'{{commonappdata}}\{Contracts.TorOnlyMode.StateFile}'", Code);
        Assert.Contains($"'\"{Contracts.TorOnlyMode.EnabledByField}\": \"{Contracts.TorOnlyMode.EnabledByUs}\"'", Code);
        Assert.Contains($"'{BlockSign.Key}'", Code);
        Assert.Contains($@"'\{Contracts.Folders.Data}\{SystemProxy.NoteFile}'", Code);
        Assert.Contains($"'{Contracts.OldVersion.HelperTaskPrefix}'", Code);
        Assert.Contains($@"'{{userappdata}}\{Contracts.Folders.Data}\'", Code);
        Assert.Contains($"'{Contracts.OldVersion.OnionServicesFile}'", Code);
        Assert.Contains($"'{Contracts.OldVersion.SettingsFile}'", Code);
        foreach (var argument in (string[])[Contracts.StartArguments.ShutdownExisting, Contracts.StartArguments.DisableTorOnlyMode, Contracts.StartArguments.RemoveLeftovers])
        {
            Assert.Contains($"AskOnionHop('{argument}')", Code);
        }
    }

    /// <summary>Whoever copies one by hand into the folder of the user makes a way to administrator rights for every program there.</summary>
    [Fact]
    public void What_runs_as_administrator_lies_where_nobody_else_can_write()
    {
        var files = SourceLine().Matches(Script);

        Assert.Equal([@"{app}", @"{app}\licences"], files.Select(file => file.Groups["target"].Value).Where(target => !target.StartsWith("{commonpf}", StringComparison.Ordinal)));
        Assert.Contains(@"\{#Helper},\vpn""", files[0].Value);
    }

    /// <summary>
    /// Whoever ends OnionHop by force while it is connected leaves its block. The setup of 3.x did so when it was asked in vain,
    /// and it ended an older OnionHop with all programs that this one had started (3.13).
    /// </summary>
    [Fact]
    public void It_ends_no_program_by_force() =>
        Assert.DoesNotMatch(new Regex("taskkill|Stop-Process|TerminateProcess|wmic", RegexOptions.IgnoreCase), Script + Code);

    [Fact]
    public void Everything_is_said_in_English_and_German()
    {
        var words = Read("words.iss");
        var english = Words("en");

        Assert.NotEmpty(english);
        Assert.Equal(english, Words("de"));
        Assert.All(CustomMessage().Matches(Script + Code).Select(call => call.Groups["name"].Value), name => Assert.Contains(name, english));

        IEnumerable<string> Words(string language) => words.Split('\n').Where(line => line.StartsWith($"{language}.", StringComparison.Ordinal)).Select(line => line[3..line.IndexOf('=', StringComparison.Ordinal)]);
    }

    private static string Read(string name) => File.ReadAllText(Path.Combine(SourceTree.Desktop, "packaging", "windows", name)).ReplaceLineEndings("\n");

    /// <summary>The names at the top of the script. Those of the preview are set in.</summary>
    private static Dictionary<string, string> Defined(bool preview) => Definition().Matches(Script)
        .Where(line => line.Groups["indent"].Length > 0 == preview)
        .ToDictionary(line => line.Groups["name"].Value, line => line.Groups["value"].Value);

    [GeneratedRegex("""^(?<indent> *)#define (?<name>\w+) "(?<value>[^"]*)""", RegexOptions.Multiline)]
    private static partial Regex Definition();

    [GeneratedRegex("""^Source: .*DestDir: "(?<target>[^"]*)".*$""", RegexOptions.Multiline)]
    private static partial Regex SourceLine();

    [GeneratedRegex(@"CustomMessage\('(?<name>\w+)'\)")]
    private static partial Regex CustomMessage();
}
