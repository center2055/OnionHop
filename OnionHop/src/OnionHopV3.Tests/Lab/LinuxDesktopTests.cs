using System.Runtime.Versioning;
using OnionHopV3.Core.Platform.Linux;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>GNOME's proxy setting through the real gsettings, and the autostart entry through the desktop's own tools.</summary>
[Collection(LabComputer.OneAfterTheOther)]
[SupportedOSPlatform("linux")]
public sealed class LinuxDesktopTests : IDisposable
{
    private const int TorPort = 9050;
    private const int HttpPort = 9080;

    private static string ConfigFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

    private readonly string _folder = Directory.CreateTempSubdirectory("onionhop-lab-").FullName;
    private readonly Dictionary<string, string?> _environment = [];

    public LinuxDesktopTests()
    {
        // The tests have a home folder of their own (SandboxedUserFolders), and the service that D-Bus starts to
        // store the settings must use the same one.
        LabComputer.Run("dbus-update-activation-environment", "HOME", $"XDG_CONFIG_HOME={ConfigFolder}");
        ResetProxy();
        Set("org.gnome.system.proxy", "mode", "'auto'");
        Assert.True(Proxy().Contains("org.gnome.system.proxy mode 'auto'"), "The lab itself is broken: gsettings does not keep what is written to it.");
        ResetProxy();
    }

    public void Dispose()
    {
        foreach (var (name, value) in _environment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        ResetProxy();
        Directory.Delete(_folder, recursive: true);
    }

    [LabTheory("linux")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_session_that_ends_normally_puts_the_setting_from_before_back(bool foreignProxy)
    {
        if (foreignProxy)
        {
            SetForeignProxy();
        }

        var before = Proxy();
        var session = new LinuxProxyService();

        session.ApplyTorProxy(TorPort, HttpPort, _ => { });
        Assert.True(session.IsApplied, "OnionHop set GNOME's proxy and says it did not.");
        AssertIsOurs();

        session.RestorePreviousProxy(_ => { });
        Assert.True(Proxy() == before, $"The setting from before the session was not put back.\nBefore:\n{before}\nNow:\n{Proxy()}");
    }

    [LabFact("linux")]
    public void A_whole_session_after_a_crash_leaves_no_proxy_behind()
    {
        // The crash, or a logout while connected: nothing was switched off.
        new LinuxProxyService().ApplyTorProxy(TorPort, HttpPort, _ => { });

        var session = new LinuxProxyService();
        session.ClearStaleTorProxy(_ => { });
        session.ApplyTorProxy(TorPort, HttpPort, _ => { });
        AssertIsOurs();
        session.RestorePreviousProxy(_ => { });

        Assert.True(Get("org.gnome.system.proxy", "mode") == "'none'",
            "After a crash and a normal session GNOME still uses the proxy of the crashed session. Nobody listens there, so no website opens.");
    }

    [LabFact("linux")]
    public void The_proxy_of_another_program_is_left_alone()
    {
        SetForeignProxy();
        var before = Proxy();

        Assert.False(new LinuxProxyService().ClearStaleTorProxy(_ => { }), "OnionHop says it cleared a proxy that is not its own.");

        Assert.True(Proxy() == before, "A proxy that is not from OnionHop was changed.");
    }

    [LabTheory("linux")]
    [InlineData("PATH", "gsettings is not installed")]
    [InlineData("XDG_DATA_DIRS", "gsettings is there, but not GNOME's settings")]
    public void On_an_unsupported_desktop_OnionHop_does_not_say_that_the_proxy_is_on(string emptied, string desktop)
    {
        SetVariable(emptied, _folder);
        var log = new List<string>();
        var session = new LinuxProxyService();

        session.ApplyTorProxy(TorPort, HttpPort, log.Add);

        Assert.False(session.IsApplied, $"No proxy could be set ({desktop}), but OnionHop says it is on: {string.Join(" ", log)}");
        Assert.True(log.Count > 0, $"No proxy could be set ({desktop}), and OnionHop does not say so.");
    }

    [LabFact("linux")]
    public void The_autostart_entry_is_valid_and_starts_a_program_whose_path_has_spaces()
    {
        // As an AppImage: the entry has to name its file, not the program that runs right now.
        var appImage = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "My Apps (1)")).FullName, "OnionHop x86_64.AppImage");
        var started = Path.Combine(_folder, "started");
        File.WriteAllText(appImage, $"#!/bin/sh\necho \"$0 $*\" > '{started}'\n");
        File.SetUnixFileMode(appImage, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        SetVariable("APPIMAGE", appImage);
        SetVariable("APPDIR", Path.GetDirectoryName(Environment.ProcessPath));
        var log = new List<string>();

        LinuxAutoStartService.Update(enabled: true, startMinimized: true, log.Add);

        var entry = Path.Combine(ConfigFolder, "autostart", "onionhop.desktop");
        Assert.True(File.Exists(entry), "OnionHop wrote no autostart entry: " + string.Join(" ", log));
        var check = LabComputer.Run("desktop-file-validate", entry);
        Assert.True(check == (0, "", ""), $"desktop-file-validate objects to the autostart entry:\n{check.Output}{check.Errors}\n{File.ReadAllText(entry)}");

        var launch = LabComputer.Run("gio", "launch", entry);
        Assert.True(LabComputer.WaitFor(() => File.Exists(started) && File.ReadAllText(started).Length > 0, 15),
            $"The autostart entry is valid but does not start the program: {launch.Errors}\n{File.ReadAllText(entry)}");
        Assert.True(File.ReadAllText(started).Trim() == $"{appImage} --minimized", $"The autostart entry started something else: {File.ReadAllText(started)}");
    }

    private static void AssertIsOurs()
    {
        var proxy = Proxy();
        foreach (var expected in new[]
                 {
                     "org.gnome.system.proxy mode 'manual'",
                     "org.gnome.system.proxy.socks host '127.0.0.1'", $"org.gnome.system.proxy.socks port {TorPort}",
                     "org.gnome.system.proxy.http host '127.0.0.1'", $"org.gnome.system.proxy.http port {HttpPort}",
                     "org.gnome.system.proxy.https host '127.0.0.1'", $"org.gnome.system.proxy.https port {HttpPort}"
                 })
        {
            Assert.True(proxy.Contains(expected), $"GNOME's proxy is not set to OnionHop's Tor, this is missing: {expected}\n{proxy}");
        }
    }

    private static void SetForeignProxy()
    {
        Set("org.gnome.system.proxy.http", "host", "'proxy.example.com'");
        Set("org.gnome.system.proxy.http", "port", "8080");
        Set("org.gnome.system.proxy", "mode", "'manual'");
    }

    private static void ResetProxy() => LabComputer.Run("gsettings", "reset-recursively", "org.gnome.system.proxy");

    private static void Set(string schema, string key, string value) => LabComputer.Run("gsettings", "set", schema, key, value);

    private static string Get(string schema, string key) => LabComputer.Run("gsettings", "get", schema, key).Output;

    /// <summary>Every setting below GNOME's proxy, one per line.</summary>
    private static string Proxy() => LabComputer.Run("gsettings", "list-recursively", "org.gnome.system.proxy").Output;

    private void SetVariable(string name, string? value)
    {
        _environment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }
}
