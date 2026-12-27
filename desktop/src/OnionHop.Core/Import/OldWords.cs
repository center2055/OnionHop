using System.Globalization;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Core.Import;

/// <summary>The words that 3.x saved for its choices, in the words of V4. An unknown one counts as in 3.x: as never chosen.</summary>
internal static class OldWords
{
    public static OldValue? StartWithComputer(OldSettings old)
    {
        // Files from the time before the choice had three values have only the two switches.
        var (starts, isMinimized) = (old.Flag("StartWithWindows") == true, old.Flag("StartMinimized") == true);
        return (old.Text("AutoStartMode")?.ToLowerInvariant() ?? (!starts ? "off" : isMinimized ? "on (minimized)" : "on")) switch
        {
            "on" => Forms.WordOf(Settings.StartWithComputer.Window),
            "on (minimized)" => Forms.WordOf(Settings.StartWithComputer.Tray),
            _ => Forms.WordOf(Settings.StartWithComputer.Off),
        };
    }

    public static OldValue? Theme(OldSettings old)
    {
        var isDark = old.Flag("IsDarkMode");
        return old.Text("ThemeMode")?.ToLowerInvariant() switch
        {
            null => isDark == true ? "dark" : null,
            "dark" => "dark",
            "light" => "light",
            _ => "system",
        };
    }

    /// <summary>Up to version 2 of the old window the switch was on for everybody.</summary>
    public static OldValue? SystemTitleBar(OldSettings old) => old.Number("UiSchemaVersion") >= 3 ? old.Switch("UseNativeTheme") : null;

    /// <summary>3.x also had 115 and 130 percent. Both become 125, which looks the same to most people, so the report says nothing.</summary>
    public static OldValue? TextSize(OldSettings old) => old.Text("TextScalePercent") is "115" or "130" ? "125" : old.Text("TextScalePercent");

    public static OldValue? Language(OldSettings old)
    {
        if (old.Text("LanguageCode")?.ToLowerInvariant() is not { } code) return null;
        if (code.StartsWith("ku", StringComparison.Ordinal)) return "ckb";
        if (code.StartsWith("az", StringComparison.Ordinal)) return "azb";
        return Forms.Language.Words.FirstOrDefault(known => code.StartsWith(known, StringComparison.Ordinal)) ?? "en";
    }

    public static OldValue? Country(OldSettings old, string name) => old.Text(name) switch
    {
        null or "Automatic" => null,
        // Names from before 3.0.
        "United States" => "US",
        "United Kingdom" => "GB",
        "Germany" => "DE",
        "France" => "FR",
        "Switzerland" => "CH",
        "Netherlands" => "NL",
        "Canada" => "CA",
        "Singapore" => "SG",
        var code => code,
    };

    public static OldValue? Timeout(OldSettings old) => old.Number("ConnectionTimeoutSeconds") switch
    {
        null => null,
        <= 0 => "0",
        { } seconds => Math.Clamp(seconds, 10, 3600).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The list only counted with its switch.</summary>
    public static OldValue? AllowedPorts(OldSettings old)
    {
        var ports = (old.Text("AllowedPorts") ?? "").Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (old.Flag("RestrictedFirewallMode") != true) return null;
        return TextLines.Join(ports.Any(port => Forms.Port.TryRead(port, out _)) ? ports : ["80", "443"]);
    }

    /// <summary>
    /// "Off" and "only local ports" were two settings for the same thing. The "off" was saved for nearly everyone, also after
    /// each session with the tunnel, so it is switched on once, as 3.13 does.
    /// </summary>
    public static OldValue? ProxyScope(OldSettings old)
    {
        var scope = old.Text("ProxyScopeMode") switch
        {
            "Local proxy only (manual apps)" => Settings.ProxyScope.Local,
            "System proxy (SOCKS browser/.onion)" => Settings.ProxyScope.Socks,
            _ => Settings.ProxyScope.System,
        };
        var isOff = old.Flag("SystemProxyEnabledByDefault") == false;
        var wasChosen = old.HasMark(Contracts.OldVersion.SystemProxyMark);
        if (!isOff || scope == Settings.ProxyScope.Local) return Forms.WordOf(scope);
        return wasChosen ? Forms.WordOf(Settings.ProxyScope.Local) : new OldValue(Forms.WordOf(scope), ImportReason.SystemProxyWasNoChoice);
    }

    public static OldValue? UpstreamAddress(OldSettings old)
    {
        var (host, port) = (old.Text("UpstreamProxyHost"), old.Text("UpstreamProxyPort"));
        if (host is null) return null;
        return host.Contains(':', StringComparison.Ordinal) && host[0] != '[' ? $"[{host}]:{port}" : $"{host}:{port}";
    }

    public static OldValue? UpstreamType(OldSettings old)
    {
        var type = old.Flag("UpstreamProxyUseHttps") == true ? UpstreamProxyType.Https : UpstreamProxyType.Socks5;
        return old.Flag("UpstreamProxyEnabled") == true ? Forms.WordOf(type) : null;
    }

    public static OldValue? UpstreamLogin(OldSettings old)
    {
        var (user, password) = (old.Text("UpstreamProxyUsername"), old.Secret("UpstreamProxyPassword"));
        if (user is null) return null;

        // Here a colon ends the name, so nobody could tell the two apart. An empty text is reported as not readable.
        return user.Contains(':', StringComparison.Ordinal) ? "" : ProxyForms.Login.Write(new ProxyLogin(user, password));
    }

    public static OldValue? TunnelStack(OldSettings old)
    {
        var stack = old.Text("TunStackMode")?.ToLowerInvariant();
        var wasChosen = old.HasMark(Contracts.OldVersion.TunnelStackMark);
        if (stack is null || old.System != SystemKind.Linux) return null;
        if (stack is "system" or "gvisor") return stack;
        return !wasChosen
            ? new OldValue(Forms.WordOf(StackKind.Gvisor), ImportReason.TunnelStackWasNoChoice)
            : Forms.WordOf(StackKind.Mixed);
    }

    public static OldValue? Engine(OldSettings old) => old.Text("TorEngineMode")?.ToLowerInvariant() switch
    {
        null => null,
        "artihop" => Forms.WordOf(TorEngineKind.ArtiHop),
        "arti" => new OldValue(Forms.WordOf(TorEngineKind.Classic), ImportReason.ClassicTorInsteadOfArti),
        _ => Forms.WordOf(TorEngineKind.Classic),
    };

    public static OldValue? OnOffOrAuto(OldSettings old, string name) => old.Text(name) switch
    {
        "Enabled" => "on",
        "Disabled" => "off",
        _ => null,
    };

    public static OldValue? CircuitMinutes(OldSettings old) => old.Number("MaxCircuitInactivityMinutes") is > 0 and var minutes
        ? Math.Clamp(minutes, 5, 120).ToString(CultureInfo.InvariantCulture)
        : null;

    public static OldValue? UpdateNotice(OldSettings old)
    {
        var wasChosen = old.HasMark(Contracts.OldVersion.UpdateCheckMark);
        return old.Flag("AutoUpdate") switch
        {
            null => null,
            false when !wasChosen => new OldValue("on", ImportReason.UpdateNoticeWasNoChoice),
            false => "off",
            true => "on",
        };
    }

    /// <summary>"stable" was saved for everybody.</summary>
    public static OldValue? UpdateChannel(OldSettings old) =>
        old.Text("UpdateChannel")?.ToLowerInvariant() == "preview" ? Forms.WordOf(Settings.UpdateChannel.Preview) : null;

    public static OldValue? VolunteerCapacity(OldSettings old) => old.Number("SnowflakeProxyCapacity") is > 0 and var people
        ? Math.Min(people, 1000).ToString(CultureInfo.InvariantCulture)
        : null;
}
