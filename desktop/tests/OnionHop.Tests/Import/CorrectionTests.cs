using System.Text.Json.Nodes;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Tests.Import;

/// <summary>
/// Values that 3.x saved without anybody choosing them: each gets the same correction as in 3.13, once and with a line in
/// the report. The marks of 3.13 say which value was chosen.
/// </summary>
public sealed class CorrectionTests
{
    private const string OwnLine = "203.0.113.1:9001 0123456789ABCDEF0123456789ABCDEF01234567";

    [Theory]
    [InlineData(null, "system", ImportReason.SystemProxyWasNoChoice)]
    [InlineData(0, "system", ImportReason.SystemProxyWasNoChoice)]
    [InlineData(1, "local", null)]
    public Task System_proxy_off_only_counts_with_the_mark_since_3_13(int? mark, string expected, ImportReason? reason) =>
        CheckAsync(SystemKind.Windows, SettingsRegistry.ProxyScope, expected, reason, ("SystemProxyEnabledByDefault", false), ("SystemProxyDefaultsVersion", mark));

    [Theory]
    [InlineData("System proxy (all apps)", true, "system")]
    [InlineData("System proxy (SOCKS browser/.onion)", true, "socks")]
    [InlineData("Local proxy only (manual apps)", true, "local")]
    [InlineData("Local proxy only (manual apps)", false, "local")]
    [InlineData(null, null, "system")]
    public Task A_chosen_scope_needs_no_correction(string? scope, bool? isOn, string expected) =>
        CheckAsync(SystemKind.Windows, SettingsRegistry.ProxyScope, expected, null, ("ProxyScopeMode", scope), ("SystemProxyEnabledByDefault", isOn));

    [Theory]
    [InlineData(null, "auto", ImportReason.BridgeKindWasNoChoice)]
    [InlineData(1, "obfs4", null)]
    public Task Obfs4_next_to_Smart_Connect_only_counts_with_the_mark(int? mark, string expected, ImportReason? reason) =>
        CheckAsync(SystemKind.Windows, SettingsRegistry.TryFirst, expected, reason, ("UseTorBridges", true), ("SelectedBridgeType", "obfs4"), ("BridgeTypeDefaultsVersion", mark));

    [Theory]
    [InlineData(false, null, "on", ImportReason.UpdateNoticeWasNoChoice)]
    [InlineData(false, 1, "off", null)]
    [InlineData(true, null, "on", null)]
    public Task Update_notice_off_only_counts_with_the_mark(bool isOn, int? mark, string expected, ImportReason? reason) =>
        CheckAsync(SystemKind.Windows, SettingsRegistry.UpdateNotice, expected, reason, ("AutoUpdate", isOn), ("UpdateCheckDefaultsVersion", mark));

    [Theory]
    [InlineData(SystemKind.Linux, "Mixed (recommended)", null, "gvisor", ImportReason.TunnelStackWasNoChoice)]
    [InlineData(SystemKind.Linux, "Mixed (recommended)", 1, "mixed", null)]
    [InlineData(SystemKind.Linux, "System", null, "system", null)]
    [InlineData(SystemKind.Windows, "Mixed (recommended)", null, "mixed", null)]
    [InlineData(SystemKind.Windows, "gVisor", null, "gvisor", null)]
    [InlineData(SystemKind.MacOS, "System", null, "system", null)]
    public Task An_old_mixed_stack_is_changed_once_on_Linux_issue_97(SystemKind system, string stack, int? mark, string expected, ImportReason? reason) =>
        CheckAsync(system, SettingsRegistry.TunnelStack, expected, reason, ("TunStackMode", stack), ("TunStackDefaultsVersion", mark));

    [Theory]
    [InlineData(null, "own", ImportReason.OwnBridgesWereInUse)]
    [InlineData(false, "own", ImportReason.OwnBridgesWereInUse)]
    [InlineData(true, "automatic", null)]
    public Task Own_bridges_were_used_whatever_the_source_said_issue_70(bool? mark, string expected, ImportReason? reason) =>
        CheckAsync(SystemKind.Windows, SettingsRegistry.Bridges, expected, reason, ("CustomBridges", OwnLine), ("CustomBridgeSourceMigrated", mark));

    [Fact]
    public async Task Files_of_3_0_have_no_marks_at_all()
    {
        using var lab = new ImportLab(SystemKind.Linux);
        lab.WithSettings("3.0", ("SystemProxyEnabledByDefault", false));

        var (report, _) = await lab.RunAsync();

        Assert.Equal(
            [
                ImportReason.BrowsersHaveLines, ImportReason.OwnBridgesWereInUse, ImportReason.SystemProxyWasNoChoice, ImportReason.TunnelStackWasNoChoice,
                ImportReason.UpdateNoticeWasNoChoice,
            ],
            report.Rows.Where(row => row.Outcome == ImportOutcome.Changed).Select(row => row.Reason));
    }

    private static async Task CheckAsync(SystemKind system, Setting setting, string expected, ImportReason? reason, params (string, JsonNode?)[] changes)
    {
        using var lab = new ImportLab(system);
        lab.WithSettings("3.12.2", changes);

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(expected, settings.TextOf(setting));
        var row = report.Rows.SingleOrDefault(row => row.Name == setting.Key);
        Assert.Equal(reason, row?.Reason);
        if (reason is not null) Assert.Equal((ImportOutcome.Changed, expected), (row!.Outcome, row.Value));
    }
}
