using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;

namespace OnionHop.Cli;

/// <summary>What scan was asked for.</summary>
/// <param name="Kind">In the words of --bridge-type.</param>
/// <param name="Most">So many bridges at the most.</param>
/// <param name="IsToUse">Whether the next connect uses what has answered.</param>
/// <param name="IsJson">The result as one JSON object.</param>
internal sealed record ScanOrder(string Kind, int Most, bool IsToUse, bool IsJson)
{
    private const int UsualCount = 200, HighestCount = 1000;

    /// <summary>The kinds that a connect tries by itself.</summary>
    private static readonly ImmutableArray<Transport> Usual = [Transport.Obfs4, Transport.WebTunnel, Transport.Snowflake, Transport.Meek];

    /// <summary>3.x had bridges of these kinds, and this version has no program for them.</summary>
    public bool IsGone => Kind is "conjure" or "dnstt";

    public bool IsOwn => Kind == "custom";

    /// <summary>In the words of 3.13, because scripts compare it.</summary>
    public string JsonKind => Kind switch
    {
        "meek" => "meek-azure",
        "plain" => "vanilla",
        _ => Kind,
    };

    /// <summary>For a sentence, such as "obfs4 bridges".</summary>
    public string Bridges => Kind switch
    {
        "custom" => "bridges of your own",
        "automatic" => "bridges",
        _ => $"{Kind} bridges",
    };

    /// <summary>As 3.13 takes them: the kind first, then the rest in any order and with or without dashes. Null: a mistake.</summary>
    public static ScanOrder? Read(ImmutableArray<string> words)
    {
        if (words.IsEmpty || ConnectOptions.All.First(option => option.Name == "bridge-type").Read(words[0].Trim()) is not { } kind) return null;
        var order = new ScanOrder(kind, UsualCount, IsToUse: false, IsJson: false);
        foreach (var word in words.Skip(1))
        {
            if (int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count)) order = order with { Most = Math.Clamp(count, 1, HighestCount) };
            else if (word.Trim().TrimStart('-').Equals("use", StringComparison.OrdinalIgnoreCase)) order = order with { IsToUse = true };
            else if (word.Trim().TrimStart('-').Equals("json", StringComparison.OrdinalIgnoreCase)) order = order with { IsJson = true };
            else return null;
        }

        return order;
    }

    /// <summary>The first ones of the lists. With several kinds they take turns.</summary>
    public ImmutableArray<BridgeLine> Choose(BridgeSupply supply, OwnBridges own)
    {
        IEnumerable<BridgeLine> all = Kind switch
        {
            "custom" => own.All.Select(bridge => bridge.Line).OfType<BridgeLine>(),
            "automatic" => Usual.SelectMany(kind => supply.ListOf(kind).Index()).OrderBy(bridge => bridge.Index).Select(bridge => bridge.Item),
            "meek" => supply.ListOf(Transport.Meek),
            "plain" => supply.ListOf(Transport.Plain),
            _ => Usual.Where(kind => kind.TorName() == Kind).SelectMany(kind => supply.ListOf(kind)),
        };
        return [.. all.Take(Most)];
    }

    /// <summary>
    /// The next connect uses these and no others. The other own ones stay in the list and are only switched off: 3.x threw
    /// away what somebody had collected.
    /// </summary>
    public static OwnBridges OnlyThese(IReadOnlyCollection<BridgeLine> answered, OwnBridges own)
    {
        var used = answered.Select(line => line.Identity).ToHashSet();
        var all = own.Add(answered.Select(line => new OwnBridge(line.Raw)));
        return all.All.Aggregate(all, (list, bridge) => list.Change(bridge.Identity, one => one with { IsOn = used.Contains(one.Identity) }));
    }
}
