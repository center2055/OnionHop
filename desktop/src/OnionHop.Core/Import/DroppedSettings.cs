using System.Collections.Immutable;

namespace OnionHop.Core.Import;

/// <summary>
/// A name in the file of 3.x that V4 has nothing for.
/// </summary>
/// <param name="Name">As 3.x wrote it.</param>
/// <param name="Reason">Null: nobody could see it or would miss it, so the report does not name it.</param>
/// <param name="Unused">What stood there while nobody used it, as JSON has it. Then the report does not name it either.</param>
internal sealed record DroppedSetting(string Name, ImportReason? Reason = null, string Unused = "")
{
    /// <summary>A switch without which this one did nothing.</summary>
    public string? OnlyWith { get; init; }
}

internal static class DroppedSettings
{
    public static ImmutableArray<DroppedSetting> All { get; } =
    [
        // Tor itself calls it experimental and warns about it.
        new("MiddleNodeFingerprint", ImportReason.MiddleRelay),
        new("UseCensoredMode", ImportReason.PlannerDoesIt, "false"),
        new("SnowflakeAmpCache", ImportReason.AmpCacheIsFixed),
        new("HardwareAccelerationMode", ImportReason.GraphicsChooseThemselves, "Default"),
        new("SelectedDnsProvider", ImportReason.NamesGoToTor, "Cloudflare (DoH)"),
        new("TunCoreMode", ImportReason.OnlyOneTunnelProgram, "sing-box"),
        new("OnionDnsProxyEnabled", ImportReason.WholeComputerDoesIt, "false"),
        new("DnsLeakProtectionEnabled", ImportReason.WholeComputerDoesIt, "false") { OnlyWith = "SystemProxyEnabledByDefault" },
        new("ShowAdvancedHomeConnectionDetails", ImportReason.HomeShowsIt, "false"),
        new("OpenConnectedPageEnabled", ImportReason.LinkOnHome, "false"),
        new("OpenDisconnectedPageEnabled", ImportReason.LinkOnHome, "false"),
        new("EnableDiscordStatus", ImportReason.TellsOthersAboutTor, "false"),
        new("HybridBlockQuicForTorApps", ImportReason.UdpNeverLeaves, "true"),
        new("BlockUdpTraffic", ImportReason.UdpNeverLeaves, "true"),
        new("TunStrictRoute", ImportReason.StrictRouteStaysOn, "true"),
        new("AccentColor", ImportReason.ColoursHaveAMeaning, "violet"),
        new("RelayRefreshInterval", ImportReason.RefreshesItself, "12h"),
        new("PersistentAdminHelperEnabled", ImportReason.HelperStartsWhenNeeded, "false"),

        // Parts of others in this list.
        new("CustomDohHost"),
        new("CustomDohPath"),
        new("ConnectedPageUrl"),
        new("DisconnectedPageUrl"),

        // Tor has nothing like it for these two, so the switches never did anything.
        new("StrictManualEntryNodeFingerprint"),
        new("StrictManualMiddleNodeFingerprint"),

        // What 3.x knew about its own updates.
        new("LatestReleaseTag"),
        new("HiddenReleaseTag"),
        new("LastUpdateCheckUtc"),
    ];

    /// <summary>One row for each thing that was in use.</summary>
    public static IEnumerable<ImportRow> InUse(OldSettings old) =>
        from dropped in All
        where dropped.Reason is not null && (dropped.OnlyWith is not { } other || old.Raw(other) == bool.TrueString)
        let value = old.Raw(dropped.Name)
        where value.Length > 0 && !value.Equals(dropped.Unused, StringComparison.OrdinalIgnoreCase)
        select new ImportRow(ImportOutcome.Gone, dropped.Name, dropped.Reason, value);
}
