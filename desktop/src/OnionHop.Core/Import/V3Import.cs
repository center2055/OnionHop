using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Bridges;
using OnionHop.Core.Onions;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.Core.Import;

/// <summary>
/// Takes over what 3.x has saved. It only adds: what the user has set here stays, and nothing comes twice. The files of 3.x
/// are not changed, so 3.x can be used again at any time.
/// </summary>
/// <param name="folder">The settings folder of 3.x.</param>
/// <param name="system">The system decided what some of the values mean.</param>
/// <param name="protection">Opens the secrets.</param>
/// <param name="log">Gets numbers only: these files are full of private things.</param>
public sealed class V3Import(string folder, SystemKind system, ISecretProtection protection, Action<string> log)
{
    /// <summary>Null: there is nothing of 3.x, or this was not the first start.</summary>
    /// <param name="data">Where it goes.</param>
    /// <param name="installed">See <see cref="AgainAsync"/>.</param>
    public async Task<ImportReport?> AtFirstStartAsync(UserData data, Func<Task<ImmutableArray<string>>> installed)
    {
        // While our own files cannot be read, nobody knows whether this is the first start and what is new.
        if (data.Settings.Current.HasV3Import || !data.ClosedFiles.IsEmpty) return null;
        var report = await AgainAsync(data, installed).ConfigureAwait(false);

        // Also without anything of 3.x: whoever tries it later does not want its settings here all of a sudden.
        data.Settings.Update(current => current.WithImported([]));
        return report;
    }

    /// <summary>For the button "Import from 3.x again". Null: there is nothing of 3.x.</summary>
    /// <param name="data">Where it goes.</param>
    /// <param name="installed">
    /// File names of the programs on this computer, for the browsers among them. That takes a moment, so nobody is asked
    /// where 3.x has never been.
    /// </param>
    public async Task<ImportReport?> AgainAsync(UserData data, Func<Task<ImmutableArray<string>>> installed)
    {
        var files = new OldFiles(folder);
        var values = files.Read(Contracts.OldVersion.SettingsFile, OldSettings.Parse);
        var (saved, services) = (files.SavedBridges(), files.OnionServices());
        if (values is null && saved.IsEmpty && services.IsEmpty && files.Damaged.Count == 0) return null;

        var names = values is null ? [] : await installed().ConfigureAwait(false);
        var old = new OldSettings(values ?? ImmutableDictionary<string, JsonElement>.Empty, system, protection, names);
        var rows = ImmutableArray.CreateBuilder<ImportRow>();
        var (newBridges, unusable) = TakeBridges(data.Bridges, old, saved);
        var newOnions = TakeOnions(data.Onions, services, rows);
        TakeWindow(data, files);
        TakeNetworks(data, files);

        // The settings come last, because they say that this is done. After a power cut before that it starts again.
        await Task.WhenAll(data.Bridges.SavedAsync(), data.Onions.SavedAsync()).ConfigureAwait(false);
        TakeSettings(data.Settings, old, saved, rows);
        rows.AddRange(DroppedSettings.InUse(old));
        rows.AddRange(old.Unreadable.Select(name => new ImportRow(ImportOutcome.Unreadable, name)));

        var report = new ImportReport(rows.ToImmutable())
        {
            NewBridges = newBridges,
            UnusableBridges = unusable,
            NewOnionAddresses = newOnions,
            DamagedFiles = [.. files.Damaged],
        };
        log(report.ToString());
        return report;
    }

    private void TakeSettings(Store<AppSettings> settings, OldSettings old, ImmutableArray<OldSavedBridge> saved, ImmutableArray<ImportRow>.Builder rows)
    {
        var ours = settings.Current;
        var taken = ImmutableArray.CreateBuilder<KeyValuePair<Setting, string>>();
        foreach (var setting in SettingsRegistry.All)
        {
            var value = setting == SettingsRegistry.Fronts ? WithSavedFronts(setting.FromV3(old), saved) : setting.FromV3(old);
            if (value is null) continue;
            if (!value.More.IsDefault) rows.AddRange(value.More);

            var sorted = setting.Sort(value.Text);
            if (!sorted.Bad.IsEmpty) rows.Add(Row(setting, ImportOutcome.Unreadable, null, TextLines.Join(sorted.Bad)));
            if (sorted.Good is not { } text) continue;

            taken.Add(new(setting, text));
            var isOurs = ours.IsChanged(setting) && !setting.IsList || setting.OnlyTogetherWith is { } other && ours.IsChanged(other);
            var isNew = isOurs ? text != ours.TextOf(setting) : setting.IsList ? setting.Join(ours.TextOf(setting), text) != ours.TextOf(setting) : text != setting.DefaultTextOn(system);
            if (isOurs && isNew) rows.Add(Row(setting, ImportOutcome.Kept, null, text));
            else if (!isOurs && (isNew || value.Changed is not null)) rows.Add(Row(setting, value.Changed is null ? ImportOutcome.Taken : ImportOutcome.Changed, value.Changed, text));
        }

        // Whoever comes from 3.x is not new, so nobody asks them what they have chosen there.
        settings.Update(current => current.WithImported(taken).WithAnswered());
    }

    private static ImportRow Row(Setting setting, ImportOutcome outcome, ImportReason? reason, string text) => new(outcome, setting.Key, reason, setting.IsSecret ? "" : text);

    /// <summary>Names that were only saved are there to choose from. They are not switched on.</summary>
    private static OldValue? WithSavedFronts(OldValue? inUse, ImmutableArray<OldSavedBridge> saved)
    {
        var names = saved.Where(entry => entry.IsFront).SelectMany(entry => FrontRules.ReadNames(entry.Line ?? ""));
        var text = SettingsRegistry.Fronts.Join(inUse?.Text ?? "", TextLines.Join(names.Select(name => Forms.Front.Write(new OwnFront(name, IsOn: false)))));
        return text.Length > 0 ? new OldValue(text) : null;
    }

    private static (int New, int Unusable) TakeBridges(Store<OwnBridges> bridges, OldSettings old, ImmutableArray<OldSavedBridge> saved)
    {
        var library = saved.Select(entry => entry.ToOwnBridge()).OfType<OwnBridge>().ToList();
        var names = library.Where(bridge => bridge.Name.Length > 0).DistinctBy(bridge => bridge.Identity).ToDictionary(bridge => bridge.Identity, bridge => bridge.Name);

        // First those from the list that 3.x connected with. The others were only saved, so they are not switched on.
        ImmutableArray<OwnBridge> all =
        [
            .. OwnBridges.Read(old.Text("CustomBridges") ?? "").Select(bridge => bridge with { Name = names.GetValueOrDefault(bridge.Identity, "") }),
            .. library,
        ];
        var before = bridges.Current;
        var added = before.Add(all).All[before.All.Length..];
        bridges.Update(current => current.Add(all));
        return (added.Length, added.Count(bridge => bridge.Line is null));
    }

    private int TakeOnions(Store<OnionAddresses> onions, ImmutableArray<OldOnionService> services, ImmutableArray<ImportRow>.Builder rows)
    {
        var all = services.Select(service => service.ToOnionAddress(protection)).ToImmutableArray();
        var before = onions.Current;
        var added = before.Add(all).All[before.All.Length..];
        onions.Update(current => current.Add(all));

        // Without its key the address is lost for good, so the user has to know which one it is.
        rows.AddRange(services.Zip(all, (service, address) => (service, address))
            .Where(pair => !string.IsNullOrEmpty(pair.service.PrivateKey) && pair.address.Key is null && added.Contains(pair.address))
            .Select(pair => new ImportRow(ImportOutcome.Unreadable, "PrivateKey", Value: pair.address.Name)));
        return added.Length;
    }

    private static void TakeWindow(UserData data, OldFiles files)
    {
        if (data.WindowPlace() is null && files.Read(Contracts.OldVersion.WindowFile, WindowPlace.FromJson) is { } place) data.Remember(place);
    }

    private static void TakeNetworks(UserData data, OldFiles files)
    {
        var (winners, failures, country) = (
            files.Text(Contracts.OldVersion.NetworkMemoryFile), files.Text(Contracts.OldVersion.NetworkFailuresFile), files.Text(Contracts.OldVersion.CountryFile));
        if (winners is null && failures is null && country is null) return;
        data.Networks.Save(data.Networks.Load().WithOldVersion(winners, failures, country));
    }
}
