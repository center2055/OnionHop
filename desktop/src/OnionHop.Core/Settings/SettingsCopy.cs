using System.Collections.Immutable;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Settings;

/// <summary>What stands in a file with settings.</summary>
/// <param name="Settings">All of them. Those that the file does not name have their default.</param>
/// <param name="Unread">Names in the file that this version does not know, and those with a value that it cannot use.</param>
public sealed record SettingsInFile(AppSettings Settings, ImmutableArray<string> Unread);

/// <summary>
/// The settings as a file that people keep or take to another computer. It never has a password in it, and own bridges are no
/// settings. It is written like our own file.
/// </summary>
public static class SettingsCopy
{
    public static string Write(AppSettings settings, SystemKind system) =>
        Shared.Aggregate(AppSettings.New(system), (copy, setting) => copy.WithText(setting, settings.TextOf(setting))!).ToJson();

    /// <summary>Null: these are no settings of OnionHop 4.</summary>
    public static SettingsInFile? Read(string text, SystemKind system)
    {
        if (AppSettings.FromJson(text, system) is not { } read || AppSettings.VersionIn(text) is null) return null;
        var settings = Shared.Aggregate(AppSettings.New(system), (copy, setting) => copy.WithText(setting, read.TextOf(setting))!);
        return new SettingsInFile(settings, AppSettings.Unread(text));
    }

    /// <summary>
    /// The settings of the file take the place of ours. The login for a proxy stays only with the same proxy: a file must not
    /// be able to send it to another one.
    /// </summary>
    public static AppSettings Take(AppSettings ours, AppSettings file)
    {
        var taken = Shared.Aggregate(ours, (settings, setting) => settings.WithText(setting, file.TextOf(setting))!);
        var isSameProxy = ours.Get(SettingsRegistry.UpstreamAddress) == taken.Get(SettingsRegistry.UpstreamAddress) && ours.Get(SettingsRegistry.UpstreamType) == taken.Get(SettingsRegistry.UpstreamType);
        return isSameProxy ? taken : taken.WithDefault(SettingsRegistry.UpstreamLogin);
    }

    /// <summary>What <see cref="Take"/> would change, in the order of the registry.</summary>
    public static ImmutableArray<Setting> Changes(AppSettings ours, AppSettings file)
    {
        var taken = Take(ours, file);
        return [.. SettingsRegistry.All.Where(setting => taken.TextOf(setting) != ours.TextOf(setting))];
    }

    private static IEnumerable<Setting> Shared => SettingsRegistry.All.Where(setting => !setting.IsSecret);
}
