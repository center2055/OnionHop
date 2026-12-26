using OnionHop.Core.Bridges;
using OnionHop.Core.Settings;

namespace OnionHop.Core.Import;

/// <summary>
/// In 3.x four settings together said how bridges are used: Smart Connect, the switch for bridges, the kind and the source.
/// Here it is one, and sometimes the kind to begin with.
/// </summary>
internal sealed record OldBridgeChoice(BridgeUse Is, Transport? First = null, ImportReason? Changed = null)
{
    private const string OwnList = "Custom list";

    public static OldValue? Use(OldSettings old)
    {
        var choice = Read(old);
        var source = old.Text("BridgeSourceMode");
        var isOtherSource = source is not null && source != OwnList && !source.StartsWith("Auto", StringComparison.Ordinal);

        // The reason belongs to the kind if that is what it is about, see TryFirst.
        return new OldValue(
            Forms.WordOf(choice.Is),
            choice.Changed is ImportReason.BridgeKindWasNoChoice ? null : choice.Changed,
            isOtherSource ? [new ImportRow(ImportOutcome.Gone, "BridgeSourceMode", ImportReason.OneBridgeSource, source!)] : []);
    }

    public static OldValue? TryFirst(OldSettings old) => Read(old) switch
    {
        { Changed: ImportReason.BridgeKindWasNoChoice } => new OldValue(Forms.Auto, ImportReason.BridgeKindWasNoChoice),
        { First: { } kind } => Forms.WordOf(kind),
        _ => null,
    };

    /// <summary>These names were in use. Those that were only saved come with the saved bridges and are not switched on.</summary>
    public static OldValue? Fronts(OldSettings old) =>
        old.Text("CustomSniHosts") is { } names ? TextLines.Join(FrontRules.ReadNames(names).Select(name => Forms.Front.Write(new OwnFront(name, IsOn: true)))) : null;

    private static OldBridgeChoice Read(OldSettings old)
    {
        var isSmart = old.Flag("SmartConnectEnabled") ?? true;
        var isOn = old.Flag("UseTorBridges") ?? false;
        var kind = old.Text("SelectedBridgeType")?.ToLowerInvariant();
        var kindWasChosen = old.HasMark(Contracts.OldVersion.BridgeTypeMark);

        // Lines of a list, of which some can be switched off.
        var hasOwn = TextLines.Of(old.Text("CustomBridges") ?? "").Any(line => line[0] != '#');
        var ownIsSource = old.Text("BridgeSourceMode") == OwnList;
        var ownWasAlwaysUsed = old.Flag(Contracts.OldVersion.OwnBridgesMark) != true;

        if (!isSmart && !isOn) return new OldBridgeChoice(BridgeUse.Never);
        if (hasOwn && ownIsSource) return new OldBridgeChoice(BridgeUse.Own);
        if (hasOwn && ownWasAlwaysUsed) return new OldBridgeChoice(BridgeUse.Own, Changed: ImportReason.OwnBridgesWereInUse);
        if (!isOn) return new OldBridgeChoice(BridgeUse.Automatic);

        var any = isSmart ? BridgeUse.Automatic : BridgeUse.Always;
        if (kind is null or "automatic" or "custom") return new OldBridgeChoice(any);
        if (KindOf(kind) is not { } known) return new OldBridgeChoice(any, Changed: ImportReason.BridgeKindIsGone);
        if (!isSmart) return new OldBridgeChoice(known.Only);

        // With Smart Connect on, obfs4 was saved for everyone and did nothing.
        return known.First == Transport.Obfs4 && !kindWasChosen
            ? new OldBridgeChoice(any, Changed: ImportReason.BridgeKindWasNoChoice)
            : new OldBridgeChoice(any, known.First);
    }

    /// <summary>Null: conjure and dnstt, which V4 does not have as a choice.</summary>
    private static (BridgeUse Only, Transport First)? KindOf(string name) => name switch
    {
        "obfs4" => (BridgeUse.Obfs4, Transport.Obfs4),
        "webtunnel" => (BridgeUse.WebTunnel, Transport.WebTunnel),
        "snowflake" => (BridgeUse.Snowflake, Transport.Snowflake),
        "meek" or "meek-azure" or "meek_lite" => (BridgeUse.Meek, Transport.Meek),
        "vanilla" => (BridgeUse.Plain, Transport.Plain),
        _ => null,
    };
}
