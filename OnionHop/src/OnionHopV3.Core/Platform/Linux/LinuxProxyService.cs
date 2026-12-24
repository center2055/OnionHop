using System;
using System.Collections.Generic;
using System.Linq;

namespace OnionHopV3.Core.Platform.Linux;

internal sealed class LinuxProxyService : IProxyService
{
    private static readonly string[] KdeKeys = ["ProxyType", "socksProxy", "httpProxy", "httpsProxy"];

    private readonly Func<string, string, string?> _run;
    private readonly bool _isKde;
    private readonly Dictionary<string, string> _previousKde = [];
    private bool _applied;
    private string? _previousMode;
    private string? _previousSocksHost;
    private string? _previousSocksPort;
    private string? _previousHttpHost;
    private string? _previousHttpPort;
    private string? _previousHttpsHost;
    private string? _previousHttpsPort;
    private bool _savedPrevious;

    public LinuxProxyService()
        : this((tool, args) => PlatformHelper.RunCommand(tool, args), Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"))
    {
    }

    /// <summary>Tests pass their own stand-in for the desktop's tools.</summary>
    internal LinuxProxyService(Func<string, string, string?> run, string? desktop)
    {
        _run = run;
        _isKde = (desktop ?? string.Empty).Split(':').Contains("KDE", StringComparer.OrdinalIgnoreCase);
    }

    public bool IsApplied => _applied;

    // Stale-leftover healing is Windows-specific for now (WinINET registry persists a crashed
    // session's proxy); gsettings/kwriteconfig state is restored via SavePreviousProxy instead.
    /// <summary>
    /// Not implemented here: the Windows registry case is the one that silently reverts. If this
    /// platform ever gains the same failure mode, mirror the Windows implementation.
    /// </summary>
    public bool ReapplyIfLost(int socksPort, int? httpPort, Action<string> log) => false;

    public bool ClearStaleTorProxy(Action<string> log) => false;
    public string? GetEnabledSystemProxy() => null;

    public void ApplyTorProxy(int socksPort, int? httpPort, Action<string> log)
    {
        if (!_savedPrevious)
        {
            SavePreviousProxy(socksPort);
            _savedPrevious = true;
        }

        // On KDE both: Chrome and KDE's own programs read KDE's setting there, Firefox reads GNOME's.
        var gnome = TryApplyGsettings(socksPort, httpPort, log);
        var kde = _isKde && TryApplyKdeProxy(socksPort, httpPort, log);
        _applied = gnome || kde;

        var addresses = httpPort.HasValue
            ? $"http/https=127.0.0.1:{httpPort.Value}, socks=127.0.0.1:{socksPort}"
            : $"socks=127.0.0.1:{socksPort}";
        if (!_applied)
        {
            log($"System proxy NOT set: found neither GNOME's nor KDE's proxy setting. Programs go out directly unless you set the proxy in them: {addresses}");
        }
        else if (_isKde && !kde)
        {
            log($"KDE's own proxy setting could not be changed, so Chrome and KDE's programs may go out directly. Set it in System Settings: {addresses}");
        }
    }

    public void RestorePreviousProxy(Action<string> log)
    {
        if (!_applied)
        {
            return;
        }

        TryRestoreGsettings(log);
        foreach (var (key, value) in _previousKde)
        {
            WriteKde(key, value);
        }

        _applied = false;
        log("Proxy disabled (restored previous settings).");
    }

    private bool TryApplyGsettings(int socksPort, int? httpPort, Action<string> log)
    {
        if (!IsGsettingsAvailable())
        {
            return false;
        }

        try
        {
            RunGsettings("set org.gnome.system.proxy mode 'manual'");
            RunGsettings($"set org.gnome.system.proxy.socks host '127.0.0.1'");
            RunGsettings($"set org.gnome.system.proxy.socks port {socksPort}");
            if (GetGsetting("get org.gnome.system.proxy mode") != "'manual'")
            {
                return false; // The tool is there, but not GNOME's settings.
            }

            if (httpPort.HasValue)
            {
                RunGsettings($"set org.gnome.system.proxy.http host '127.0.0.1'");
                RunGsettings($"set org.gnome.system.proxy.http port {httpPort.Value}");
                RunGsettings($"set org.gnome.system.proxy.https host '127.0.0.1'");
                RunGsettings($"set org.gnome.system.proxy.https port {httpPort.Value}");
                log($"Proxy enabled (GNOME gsettings): http/https=127.0.0.1:{httpPort.Value}, socks=127.0.0.1:{socksPort}");
            }
            else
            {
                // An address left in here would get the web traffic instead of Tor.
                RunGsettings("set org.gnome.system.proxy.http host ''");
                RunGsettings("set org.gnome.system.proxy.https host ''");
                log($"Proxy enabled (GNOME gsettings): socks=127.0.0.1:{socksPort}");
            }

            return true;
        }
        catch (Exception ex)
        {
            log($"GNOME proxy setup failed: {ex.Message}");
            return false;
        }
    }

    private bool TryApplyKdeProxy(int socksPort, int? httpPort, Action<string> log)
    {
        var http = httpPort.HasValue ? $"http://127.0.0.1:{httpPort.Value}" : string.Empty;
        WriteKde("socksProxy", KdeSocksProxy(socksPort));
        WriteKde("httpProxy", http);
        WriteKde("httpsProxy", http);
        WriteKde("ProxyType", "1");
        if (ReadKde("ProxyType") != "1")
        {
            return false;
        }

        log(httpPort.HasValue
            ? $"Proxy enabled (KDE kwriteconfig): http/https=127.0.0.1:{httpPort.Value}, socks=127.0.0.1:{socksPort}"
            : $"Proxy enabled (KDE kwriteconfig): socks=127.0.0.1:{socksPort}");
        return true;
    }

    // Our own Tor has this port now, so where it is already set, an earlier session left it behind when it crashed or
    // the user logged out while connected. "Restoring" that would leave a dead proxy, so it counts as no proxy.
    private void SavePreviousProxy(int socksPort)
    {
        if (_isKde)
        {
            foreach (var key in KdeKeys)
            {
                _previousKde[key] = ReadKde(key);
            }

            var type = _previousKde["ProxyType"];
            if (type.Length == 0 || (type == "1" && _previousKde["socksProxy"] == KdeSocksProxy(socksPort)))
            {
                _previousKde["ProxyType"] = "0";
            }
        }

        try
        {
            if (IsGsettingsAvailable())
            {
                _previousMode = GetGsetting("get org.gnome.system.proxy mode");
                _previousSocksHost = GetGsetting("get org.gnome.system.proxy.socks host");
                _previousSocksPort = GetGsetting("get org.gnome.system.proxy.socks port");
                _previousHttpHost = GetGsetting("get org.gnome.system.proxy.http host");
                _previousHttpPort = GetGsetting("get org.gnome.system.proxy.http port");
                _previousHttpsHost = GetGsetting("get org.gnome.system.proxy.https host");
                _previousHttpsPort = GetGsetting("get org.gnome.system.proxy.https port");
                if (_previousMode == "'manual'" && _previousSocksHost == "'127.0.0.1'" && _previousSocksPort == socksPort.ToString())
                {
                    _previousMode = "'none'";
                }
            }
        }
        catch
        {
        }
    }

    private void TryRestoreGsettings(Action<string> log)
    {
        if (!IsGsettingsAvailable())
        {
            return;
        }

        try
        {
            var mode = _previousMode ?? "'none'";
            RunGsettings($"set org.gnome.system.proxy mode {mode}");

            if (!string.IsNullOrWhiteSpace(_previousSocksHost))
            {
                RunGsettings($"set org.gnome.system.proxy.socks host {_previousSocksHost}");
            }
            if (!string.IsNullOrWhiteSpace(_previousSocksPort))
            {
                RunGsettings($"set org.gnome.system.proxy.socks port {_previousSocksPort}");
            }
            if (!string.IsNullOrWhiteSpace(_previousHttpHost))
            {
                RunGsettings($"set org.gnome.system.proxy.http host {_previousHttpHost}");
            }
            if (!string.IsNullOrWhiteSpace(_previousHttpPort))
            {
                RunGsettings($"set org.gnome.system.proxy.http port {_previousHttpPort}");
            }
            if (!string.IsNullOrWhiteSpace(_previousHttpsHost))
            {
                RunGsettings($"set org.gnome.system.proxy.https host {_previousHttpsHost}");
            }
            if (!string.IsNullOrWhiteSpace(_previousHttpsPort))
            {
                RunGsettings($"set org.gnome.system.proxy.https port {_previousHttpsPort}");
            }
        }
        catch (Exception ex)
        {
            log($"Failed to restore GNOME proxy settings: {ex.Message}");
        }
    }

    private bool IsAvailable(string tool) => !string.IsNullOrWhiteSpace(_run("which", tool));
    private bool IsGsettingsAvailable() => IsAvailable("gsettings");

    private void RunGsettings(string args) => _run("gsettings", args);
    private string? GetGsetting(string args) => _run("gsettings", args);

    private static string KdeSocksProxy(int socksPort) => $"socks://127.0.0.1:{socksPort}";
    private void WriteKde(string key, string value) => RunKdeConfig("kwriteconfig", $"{key} \"{value}\"");
    private string ReadKde(string key) => RunKdeConfig("kreadconfig", key) ?? string.Empty;

    // Only double quotes keep a name with a space together: .NET hands single quotes on as part of the word.
    private string? RunKdeConfig(string tool, string keyAndValue) =>
        _run(tool + (IsAvailable(tool + "6") ? "6" : "5"), $"--file kioslaverc --group \"Proxy Settings\" --key {keyAndValue}");
}
