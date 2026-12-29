using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Platform;
using OnionHop.Platform.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>Only looks at this computer.</summary>
public sealed class InstalledAppsTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("onionhop-apps-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task The_programs_in_the_menu_of_the_system_are_found()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "There is no tunnel on macOS yet.");
        Assert.SkipWhen(OperatingSystem.IsLinux() && !File.Exists("/usr/share/applications/firefox.desktop") && !File.Exists("/var/lib/snapd/desktop/applications/firefox_firefox.desktop"), "This Linux has no Firefox in a menu.");
        var apps = await new InstalledApps([]).ListAsync(TestContext.Current.CancellationToken).InTimeAsync();

        // The settings of Windows are an app of this kind, on every computer.
        if (OperatingSystem.IsWindows()) Assert.Contains(apps, app => app.Matcher == new AppMatcher(MatchKind.StorePackage, "windows.immersivecontrolpanel_cw5n1h2txyewy") && app.Program is null);
        else Assert.Contains(apps, app => app.Name.StartsWith("Firefox", StringComparison.Ordinal) && app.Matcher.Value.Contains("firefox", StringComparison.Ordinal));
        Assert.All(apps, app => Assert.True(PlanCheck.IsApp(app.Matcher)));
        Assert.DoesNotContain(apps, app => app.Program?.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task OnionHop_itself_is_not_offered()
    {
        using var ours = Process.GetCurrentProcess();
        var folder = Path.GetDirectoryName(ours.MainModule!.FileName)!;
        Assert.DoesNotContain(await new InstalledApps([folder]).ListAsync(TestContext.Current.CancellationToken), app => app.Program?.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>The tunnel compares with the real path of a program that runs, so a link would fit nothing.</summary>
    [Fact]
    public async Task A_chosen_file_is_known_by_its_real_path()
    {
        var real = Directory.CreateDirectory(Path.Combine(_folder.FullName, "real"));
        var file = Path.Combine(real.FullName, "tool.exe");
        File.WriteAllBytes(file, OperatingSystem.IsWindows() ? "MZ and more"u8 : "\u007fELF and more"u8);
        var link = Path.Combine(_folder.FullName, "link");
        if (OperatingSystem.IsWindows()) await JoinAsync(link, real.FullName);
        else Directory.CreateSymbolicLink(link, real.FullName);

        var app = await new InstalledApps([]).ReadAsync(Path.Combine(link, "tool.exe")).InTimeAsync();
        Directory.Delete(link);
        Assert.Equal(MatchKind.ExactPath, app!.Matcher.Kind);
        Assert.EndsWith(Path.Combine("real", "tool.exe"), app.Matcher.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("link", app.Matcher.Value, StringComparison.Ordinal);
        Assert.Equal("tool", app.Name);
    }

    /// <summary>The rule for a script would do nothing, and nobody would hear of it.</summary>
    [Theory]
    [InlineData("#!/bin/sh\nexec /opt/chat/chat\n")]
    [InlineData("\u007fELF\u0002\u0001\u0001\0AI\u0002")]
    [InlineData("")]
    public async Task A_file_that_only_starts_a_program_is_none(string content)
    {
        var file = Path.Combine(_folder.FullName, "start");
        File.WriteAllText(file, content);
        Assert.Null(await new InstalledApps([]).ReadAsync(file));
    }

    [Fact]
    public async Task A_file_that_is_gone_is_said() => await Assert.ThrowsAnyAsync<IOException>(() => new InstalledApps([]).ReadAsync(Path.Combine(_folder.FullName, "gone.exe")));

    /// <summary>On a stick that is not there, or in a folder that an update has renamed.</summary>
    [Fact]
    public async Task A_rule_whose_file_or_folder_is_not_there_is_found()
    {
        var file = Path.Combine(_folder.FullName, "tool");
        File.WriteAllText(file, "");
        AppMatcher here = new(MatchKind.ExactPath, file), folder = new(MatchKind.AppFolder, _folder.FullName);
        AppMatcher gone = new(MatchKind.ExactPath, $"{file}2"), noFolder = new(MatchKind.AppFolder, Path.Combine(_folder.FullName, "old"));

        // Nobody can look for a name, and a Flatpak sees its files where nobody else does.
        AppMatcher byName = new(MatchKind.Name, "nobody-has-this"), flatpak = new(MatchKind.AppFolder, "/app/nobody-has-this");
        Assert.Equal([gone, noFolder], (await new InstalledApps([]).FindMissingAsync([here, gone, folder, noFolder, byName, flatpak])).OrderBy(app => app.Kind));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Windows_says_who_has_started_a_program()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has WebView2.");
        using var program = Process.Start(new ProcessStartInfo("cmd.exe", ["/k"]) { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.Equal(Environment.ProcessId, WindowsProcess.ParentOf(program.Id));
        }
        finally
        {
            program.StandardInput.Close();
            await program.WaitForExitAsync(TestContext.Current.CancellationToken).InTimeAsync();
        }

        Assert.Null(WindowsProcess.ParentOf(-4));
    }

    /// <summary>The only kind of link on Windows that needs no admin rights.</summary>
    private static async Task JoinAsync(string link, string folder)
    {
        using var command = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, folder]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        await command.WaitForExitAsync().InTimeAsync();
        Assert.Equal(0, command.ExitCode);
    }
}
