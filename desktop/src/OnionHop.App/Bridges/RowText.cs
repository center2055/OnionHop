using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>One line of the list, as it is drawn.</summary>
/// <param name="Kind">obfs4 and the others.</param>
/// <param name="Address">Read from left to right in every language.</param>
/// <param name="Aside">In small letters beside it: its name, or that it is switched off.</param>
/// <param name="Ping">What the last test said.</param>
/// <param name="Tested">When that was, or that it is in use right now.</param>
/// <param name="IsInUse">The connection goes through it.</param>
/// <param name="IsUsable">No connection can use the others, or the user does not want it.</param>
/// <param name="IsCopied">Just now.</param>
/// <param name="Name">All of it, for a screen reader.</param>
internal sealed record RowUi(string Kind, string Address, string Aside, string Ping, string Tested, bool IsInUse, bool IsUsable, bool IsCopied, string Name);

/// <summary>What is true for one bridge right now.</summary>
/// <param name="Bridge">With its last test, also one of a scan that still runs.</param>
/// <param name="IsInUse">The connection goes through it.</param>
/// <param name="IsTesting">The scan has it and knows nothing yet.</param>
/// <param name="IsCopied">Just now.</param>
/// <param name="DaysSinceTest">Counted in days of the calendar.</param>
internal sealed record RowCase(OwnBridge Bridge, bool IsInUse, bool IsTesting, bool IsCopied, int DaysSinceTest);

internal static class RowText
{
    public static RowUi Of(RowCase row, Texts texts)
    {
        var (bridge, line) = (row.Bridge, UsableLine(row.Bridge));
        var ui = new RowUi(
            KindOf(bridge) is { } kind ? BridgeKinds.NameOf(kind, texts) : "?",
            bridge.Line is { } known ? BridgeAddress.Of(known) : bridge.Text,
            string.Join(", ", new[] { bridge.Name, bridge.IsOn || line is null ? "" : texts["bridge.off"] }.Where(part => part.Length > 0)),
            line is null ? texts["bridge.unusable"] : row.IsTesting ? texts["bridge.testing"] : PingOf(bridge, texts),
            row.IsInUse ? texts["bridge.inUse"] : bridge.Test is null || row.IsTesting ? "" : DayOf(row.DaysSinceTest, texts),
            row.IsInUse,
            IsUsable: bridge.IsOn && line is not null,
            row.IsCopied,
            "");
        return ui with { Name = string.Join(", ", new[] { $"{ui.Kind} {texts.Language.Isolated(ui.Address)}", ui.Aside, ui.Ping, ui.Tested }.Where(part => part.Length > 0)) };
    }

    /// <summary>Null: it is damaged, or this version has no program for its kind.</summary>
    public static BridgeLine? UsableLine(OwnBridge bridge) => bridge.Line is { Transport: not Transport.Dnstt } line ? line : null;

    /// <summary>
    /// How long the bridge itself took. For Snowflake and meek only a large website in front of them has answered, so its time
    /// would say nothing about them.
    /// </summary>
    public static int? TimeOf(OwnBridge bridge) => KindOf(bridge) is Transport.Snowflake or Transport.Meek ? null : bridge.Test?.Milliseconds;

    public static Transport? KindOf(OwnBridge bridge) => bridge.Check switch
    {
        BridgeCheck.Valid valid => valid.Line.Transport,
        BridgeCheck.Invalid invalid => invalid.Transport,
        _ => null,
    };

    private static string PingOf(OwnBridge bridge, Texts texts) => bridge.Test switch
    {
        null => texts["bridge.untested"],
        { Worked: false } => texts["bridge.silent"],
        _ => TimeOf(bridge) is { } time ? texts.Language.Milliseconds(time) : texts["bridge.answers"],
    };

    private static string DayOf(int days, Texts texts) => days switch
    {
        <= 0 => texts["bridge.today"],
        1 => texts["bridge.yesterday"],
        _ => texts.Say("bridge.daysAgo", days),
    };
}
