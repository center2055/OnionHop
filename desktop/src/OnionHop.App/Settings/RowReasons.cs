using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>Why a row has no effect right now, and what has to be chosen so that it has one.</summary>
internal static class RowReasons
{
    /// <summary>Null: it counts.</summary>
    public static string? WhyNot(RowId row, AppSettings settings, SettingsFacts facts, Texts texts)
    {
        var mode = settings.Get(SettingsRegistry.Coverage);
        var isArtiHop = settings.Get(SettingsRegistry.Engine) == TorEngineKind.ArtiHop;
        return row switch
        {
            RowId.Previews when !settings.Get(SettingsRegistry.UpdateNotice) => OnlyWith("settings.checkUpdates"),
            RowId.SystemTitleBar when facts.System != SystemKind.Windows => texts["settings.titleBarAlways"],
            RowId.TorOnly when facts.System != SystemKind.Windows => texts["settings.torOnlySystem"],
            RowId.SystemProxy or RowId.OnlySocks when mode != CoverageMode.Browser => OnlyWith("mode.browser"),
            RowId.SystemProxy or RowId.OnlySocks when !facts.HasSystemProxy => texts.Say("protect.proxyMissing", HomeText.PlaceOfPort(settings.Get(SettingsRegistry.SocksPort))),
            RowId.OnlySocks when settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Local => OnlyWith("protect.proxy"),
            RowId.TryFirst or RowId.Fronts or RowId.AmpCache => AboutBridges(row, settings, texts),
            RowId.EntryCountry or RowId.EntryRelay => AboutFirstRelay(row, settings, isArtiHop, texts),
            RowId.ExitRelay when isArtiHop => NotWithArtiHop(settings.Get(SettingsRegistry.ExitRelay) is not null, texts),
            RowId.ExitMayChange when settings.Get(SettingsRegistry.ExitRelay) is null && settings.Get(SettingsRegistry.ExitCountry) is null => texts["settings.needsExit"],
            RowId.TorIpv6 when isArtiHop => texts["settings.artiDecides"],
            RowId.ShareInterface when !settings.Get(SettingsRegistry.ShareLan) => OnlyWith("protect.share"),
            RowId.ShareInterface when isArtiHop => NotWithArtiHop(settings.Get(SettingsRegistry.ShareInterface) is not null, texts),
            RowId.UpstreamType when isArtiHop => NotWithArtiHop(settings.Get(SettingsRegistry.UpstreamType) != UpstreamProxyType.None, texts),

            // Only Windows knows from which program a connection comes when it decides whether to block it.
            RowId.Block when mode == CoverageMode.Apps && facts.System != SystemKind.Windows => texts["protect.blockNot"],
            RowId.HomeNetwork when mode == CoverageMode.Browser && settings.Get(SettingsRegistry.ProxyScope) == ProxyScope.Local => OnlyWith("protect.proxy"),
            RowId.TunnelStack when facts.System == SystemKind.Windows => texts["settings.stackOnWindows"],
            RowId.Block or RowId.TunnelStack or RowId.TunnelMtu or RowId.TunnelIpv6 or RowId.OwnEndings or RowId.MyCountryDirect when mode == CoverageMode.Browser =>
                texts.Say("settings.onlyWithTwo", texts["mode.apps"], texts["mode.computer"]),
            RowId.OwnEndings when !settings.Get(SettingsRegistry.HomeNetwork) => OnlyWith("settings.homeNetwork"),
            _ => null,
        };

        string OnlyWith(string other) => texts.Say("settings.onlyWith", texts[other]);
    }

    /// <summary>The connection fails with a value that ArtiHop cannot follow, so it has to be said as long as there is one.</summary>
    private static string NotWithArtiHop(bool isSet, Texts texts) => isSet ? texts["settings.artiCannot"] : texts.Say("settings.onlyWith", texts["settings.classicTor"]);

    private static string? AboutBridges(RowId row, AppSettings settings, Texts texts)
    {
        var use = settings.Get(SettingsRegistry.Bridges);
        if (row == RowId.TryFirst) return use == BridgeUse.Automatic ? null : texts.Say("settings.onlyWith", texts["way.auto"]);
        if (use == BridgeUse.Never) return texts["settings.onlyWithBridge"];
        if (use == BridgeUse.Own) return texts["settings.ownStay"];
        if (use is BridgeUse.Automatic or BridgeUse.Always or BridgeUse.Snowflake)
        {
            return row == RowId.Fronts && use == BridgeUse.Snowflake && settings.Get(SettingsRegistry.AmpCache) ? texts["settings.ampFront"] : null;
        }

        if (row == RowId.AmpCache) return texts.Say("settings.onlyWith", NameOf(Transport.Snowflake));
        return use == BridgeUse.Meek ? null : texts.Say("settings.onlyWithTwo", NameOf(Transport.Snowflake), NameOf(Transport.Meek));

        string NameOf(Transport kind) => BridgeKinds.NameOf(kind, texts);
    }

    private static string? AboutFirstRelay(RowId row, AppSettings settings, bool isArtiHop, Texts texts)
    {
        var (country, relay) = (settings.Get(SettingsRegistry.EntryCountry), settings.Get(SettingsRegistry.EntryRelay));

        // With a bridge, the bridge is the first relay.
        if (settings.Get(SettingsRegistry.Bridges) is not (BridgeUse.Automatic or BridgeUse.Never)) return texts.Say("settings.onlyWithTwo", texts["way.auto"], texts["way.never"]);
        if (isArtiHop) return NotWithArtiHop((row == RowId.EntryRelay ? relay : country) is not null, texts);
        return row == RowId.EntryCountry && relay is not null ? texts["settings.relayChosen"] : null;
    }
}
