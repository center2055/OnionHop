using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.App.Languages;
using OnionHop.App.Settings;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Settings;

/// <summary>A setting that nobody can find does not exist. So each one needs a place, a name and words that people know.</summary>
public sealed class SettingsTableTests
{
    /// <summary>What it does comes in this step of the plan. Until then a switch for it would do nothing.</summary>
    private static readonly ImmutableArray<(Setting Setting, int Step)> Later =
    [
        (SettingsRegistry.Apps, 22),
        (SettingsRegistry.Sites, 22),
        (SettingsRegistry.MyCountryDirect, 22),
        (SettingsRegistry.Volunteer, 25),
        (SettingsRegistry.VolunteerCapacity, 25),

        // The plan names no step for it. Nothing in V4 sends a notification yet.
        (SettingsRegistry.Notifications, 0),
    ];

    /// <summary>Rows whose title says everything.</summary>
    private static readonly ImmutableArray<RowId> TitleIsEnough =
    [
        RowId.ConnectAtStart, RowId.Theme, RowId.Language, RowId.TextSize, RowId.SystemTitleBar, RowId.ReduceMotion, RowId.Timeout, RowId.AllowedPorts,
        RowId.SocksPort, RowId.HttpPort, RowId.ShareInterface, RowId.UpstreamAddress, RowId.CircuitMinutes, RowId.TorIpv6, RowId.TorPadding,
        RowId.TunnelStack, RowId.TunnelMtu, RowId.TunnelIpv6,
    ];

    public static TheoryData<string> Languages => [.. Language.All.Select(language => language.Code)];

    /// <summary>3.x had them in its file, but no page of it ever showed them.</summary>
    private static readonly ImmutableArray<Setting> NeverOnAPage = [SettingsRegistry.AllowedPorts, SettingsRegistry.TorIpv6, SettingsRegistry.TorPadding, SettingsRegistry.CircuitMinutes];

    /// <summary>With everything on, so that no row gives a reason instead of its hint.</summary>
    private static AppSettings Everything { get; } = AppSettings.New(SystemKind.Linux)
        .With(SettingsRegistry.Coverage, CoverageMode.Computer)
        .With(SettingsRegistry.ShareLan, true)
        .With(SettingsRegistry.ExitCountry, "AT");

    [Fact]
    public void Every_setting_has_a_place_or_waits_for_its_step()
    {
        var shown = SettingsTable.Rows.Select(row => row.Setting).OfType<Setting>().Distinct().ToList();

        Assert.Empty(SettingsRegistry.All.Except(shown).Except(Later.Select(later => later.Setting)).Select(setting => setting.Key));
        Assert.Empty(shown.Intersect(Later.Select(later => later.Setting)).Select(setting => setting.Key));
    }

    [Fact]
    public void Every_row_stands_there_once() => Assert.Equal(Enum.GetValues<RowId>(), SettingsTable.Rows.Select(row => row.Id).Order());

    /// <summary>A group that is torn apart would get two cards with the same heading.</summary>
    [Fact]
    public void Rows_of_a_group_stand_together_and_the_parts_come_one_after_the_other()
    {
        var groups = SettingsTable.Rows.Select(row => row.Group).ToList();

        Assert.Equal(groups.Order(), groups);
        Assert.Equal(Enum.GetValues<SettingsTab>(), groups.Select(SettingsTable.TabOf).Distinct());
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_setting_has_a_name_also_one_that_only_a_file_can_have(string language)
    {
        var texts = Texts.Of(Language.All.First(known => known.Code == language));

        Assert.All(SettingsRegistry.All, setting => Assert.True(SettingsTable.NameOf(setting) is { } key && texts[key].Length > 0, setting.Key));
    }

    [Fact]
    public void Every_row_says_what_it_does_if_its_title_does_not()
    {
        var texts = Texts.Of(Language.English);
        var facts = new SettingsFacts(SystemKind.Linux, UpdateChannel.Stable);

        var silent = SettingsTable.Rows.Where(row => SettingsText.Of(row, Everything, facts, texts).Hint is null).Select(row => row.Id);

        Assert.Equal(TitleIsEnough.Order(), silent.Order());
    }

    /// <summary>The names stand in the help, in forums and in the heads of people. They were in eight languages.</summary>
    [Fact]
    public void Every_setting_of_3x_has_its_old_name_in_every_language()
    {
        var known = SettingNames.All.Where(name => name.Names.Length == 8).Select(name => name.Key).ToHashSet();
        var had = SettingsRegistry.All.Where(WasIn3x).Except(Later.Select(later => later.Setting)).Except(NeverOnAPage).ToList();

        Assert.True(had.Count > 30, "A test that looks at nothing is always green.");
        Assert.Empty(had.Select(setting => setting.Key).Except(known));
    }

    /// <summary>Whoever takes over a setting asks the old file for its name.</summary>
    private static bool WasIn3x(Setting setting)
    {
        var old = new OldSettings(ImmutableDictionary<string, JsonElement>.Empty, SystemKind.Windows, new AppBench.NoProtection(), ImmutableArray<string>.Empty);
        setting.FromV3(old);
        return old.Asked.Count > 0;
    }
}
