using OnionHop.App.Settings;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Settings;

/// <summary>Something else for every row, as a person would choose or type it.</summary>
internal static class Changes
{
    private const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";

    /// <summary>What has to be chosen before the row counts.</summary>
    public static AppSettings Ready(SettingsRow row, AppSettings settings) => row.Id switch
    {
        RowId.ShareInterface => settings.With(SettingsRegistry.ShareLan, true),
        RowId.OnlySomePorts or RowId.AllowedPorts => settings,
        RowId.UpstreamType => settings.With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)),
        RowId.UpstreamAddress or RowId.UpstreamUser or RowId.UpstreamPassword => settings.With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("other.example", 1080)),
        RowId.Block or RowId.TunnelStack or RowId.TunnelMtu or RowId.TunnelIpv6 or RowId.OwnEndings => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer),
        RowId.AppRules or RowId.SiteRules => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer),
        RowId.MyCountryDirect => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.BridgeCountry, "AT"),
        _ => settings,
    };

    public static AppSettings With(SettingsRow row, AppSettings settings) =>
        RowValues.Write(row, Typed(row, settings), settings).Settings ?? throw new InvalidOperationException($"{row.Id} does not take what the test gives it.");

    private static string Typed(SettingsRow row, AppSettings settings) => row.Id switch
    {
        _ when row.Kind == RowKind.Switch => RowValues.Read(row, settings, UpdateChannel.Stable) == RowValues.On ? RowValues.Off : RowValues.On,
        RowId.StartWithComputer => "tray",
        RowId.Theme => "dark",
        RowId.Language => "de",
        RowId.TextSize => "150",
        RowId.Coverage => "computer",
        RowId.ExitCountry or RowId.BridgeCountry or RowId.EntryCountry => "AT",
        RowId.Engine => "artihop",
        RowId.Bridges => "always",
        RowId.TryFirst => "webtunnel",
        RowId.Fronts => "front.example",
        RowId.Timeout => "60",
        RowId.AllowedPorts => "443",
        RowId.SocksPort => "9150",
        RowId.HttpPort => "9180",
        RowId.ShareInterface => "192.0.2.7",
        RowId.UpstreamType => "socks5",
        RowId.UpstreamAddress => "proxy.example:1080",
        RowId.UpstreamUser => "jane",
        RowId.EntryRelay or RowId.ExitRelay => Fingerprint,
        RowId.CircuitMinutes => "30",
        RowId.TorIpv6 or RowId.TorPadding => "on",
        RowId.TunnelStack => "mixed",
        RowId.TunnelMtu => "1400",
        RowId.OwnEndings => "corp.example",
        RowId.AppRules => "direct name:game.exe",
        RowId.SiteRules => "direct domain:example.org",
        _ => throw new ArgumentOutOfRangeException(nameof(row), row.Id, "Nobody has said what to type here."),
    };
}
