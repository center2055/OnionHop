using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>
/// The only way for a text to become a <see cref="BridgeLine"/>. One bad line makes Tor refuse its whole start, and some
/// snowflake lines end the bridge program that all kinds share, so every line from any source passes here.
/// </summary>
internal static partial class BridgeValidator
{
    public static BridgeCheck Check(string line, int lineNumber)
    {
        var text = BridgeParser.Clean(line);
        if (text.Any(c => char.IsControl(c) && c != '\t')) return new BridgeCheck.Invalid(lineNumber, BridgeProblem.ForbiddenCharacter);

        var parts = BridgeParser.Split(text);
        if (KindOf(parts.Kind) is not { } transport) return new BridgeCheck.Invalid(lineNumber, ProblemOfKind(parts));

        // Every text without the name of a kind has come so far as a plain bridge.
        var isBridge = transport != Transport.Plain || IsFingerprint(parts.Fingerprint);
        if (parts.Endpoint is not { } endpoint)
        {
            return isBridge ? new BridgeCheck.Invalid(lineNumber, BridgeProblem.Address, transport) : new BridgeCheck.Invalid(lineNumber, BridgeProblem.NotABridge);
        }

        if (ProblemOf(transport, parts.Fingerprint, parts.Arguments) is { } problem) return new BridgeCheck.Invalid(lineNumber, problem, transport);
        return new BridgeCheck.Valid(new BridgeLine(transport, endpoint.Host, endpoint.Port, parts.Fingerprint, Pairs(parts.Arguments)));
    }

    /// <summary>The same bridge with other settings. Null if Tor or the bridge program would refuse them.</summary>
    public static BridgeLine? WithArguments(BridgeLine line, IEnumerable<KeyValuePair<string, string>> arguments)
    {
        ImmutableArray<string> texts = [.. arguments.Select(a => $"{a.Key}={a.Value}")];
        return ProblemOf(line.Transport, line.Fingerprint, texts) is null
            ? new BridgeLine(line.Transport, line.Host, line.Port, line.Fingerprint, Pairs(texts))
            : null;
    }

    private static Transport? KindOf(string name) => name switch
    {
        "obfs4" => Transport.Obfs4,
        "webtunnel" => Transport.WebTunnel,
        "snowflake" => Transport.Snowflake,
        "meek_lite" => Transport.Meek,
        "dnstt" => Transport.Dnstt,
        BridgeParser.PlainKind => Transport.Plain,
        _ => null,
    };

    private static BridgeProblem ProblemOfKind(BridgeParts parts)
    {
        if (parts.Endpoint is null) return BridgeProblem.NotABridge;
        if (parts.Kind == "conjure") return BridgeProblem.NotSupportedAnyMore;
        return KindName().IsMatch(parts.Kind) ? BridgeProblem.UnknownTransport : BridgeProblem.ForbiddenCharacter;
    }

    private static BridgeProblem? ProblemOf(Transport transport, string? fingerprint, ImmutableArray<string> arguments)
    {
        // Only the public meek bridge is published without a fingerprint.
        if (fingerprint is null ? transport != Transport.Meek : !IsFingerprint(fingerprint)) return BridgeProblem.Fingerprint;

        // In Tor's configuration '#' starts a comment, and '\' at the end of a line joins the next option to it.
        if (arguments.Any(a => a.Any(c => c is < '!' or > '~' or '#' or '\\' or '"'))) return BridgeProblem.ForbiddenCharacter;
        if (!arguments.All(a => Argument().IsMatch(a))) return BridgeProblem.Argument;

        var pairs = Pairs(arguments);
        if (pairs.DistinctBy(pair => pair.Key).Count() < pairs.Length) return BridgeProblem.Argument;
        if (BridgeArguments.Bytes(arguments) > BridgeArguments.MostBytes) return BridgeProblem.TooLong;

        return transport switch
        {
            Transport.Obfs4 => HasObfs4Keys(pairs) ? null : BridgeProblem.Cert,
            Transport.WebTunnel => WebAddress.HostOf(pairs.Value("url")) is null ? BridgeProblem.Url : null,
            Transport.Meek => HasMeekTargets(pairs) ? null : BridgeProblem.Url,
            Transport.Snowflake => HasOneRendezvous(pairs) ? null : BridgeProblem.Rendezvous,
            Transport.Dnstt => HasDnsTunnel(pairs) ? null : BridgeProblem.Argument,
            _ => pairs.IsEmpty ? null : BridgeProblem.Argument,
        };
    }

    private static bool IsFingerprint(string? text) => text is { Length: 40 } && text.All(char.IsAsciiHexDigit);

    private static bool HasObfs4Keys(ImmutableArray<KeyValuePair<string, string>> arguments) =>
        arguments.Value("cert") is { } cert && Obfs4Cert().IsMatch(cert) && arguments.Value("iat-mode") is "0" or "1" or "2";

    private static bool HasMeekTargets(ImmutableArray<KeyValuePair<string, string>> arguments)
    {
        if (arguments.Value("targets") is { } targets)
        {
            return MeekTarget.Parse(targets) is { } read && read.All(t => WebAddress.HostOf(t.Url) is not null && t.Fronts.All(WebAddress.IsHostName));
        }

        return WebAddress.HostOf(arguments.Value("url")) is not null && (arguments.Value("front") is not { } front || WebAddress.IsHostName(front));
    }

    /// <summary>Two ways to the broker at once, or a queue that is not at Amazon, end the bridge program.</summary>
    private static bool HasOneRendezvous(ImmutableArray<KeyValuePair<string, string>> arguments)
    {
        if (arguments.Value("sqsqueue") is { } queue)
        {
            return !arguments.Has("url") && !arguments.Has("ampcache") && arguments.Has("sqscreds")
                && WebAddress.HostOf(queue) is { } host && AmazonQueue().IsMatch(host);
        }

        var fronts = (arguments.Value("fronts") ?? arguments.Value("front"))?.Split(',') ?? [];
        return WebAddress.HostOf(arguments.Value("url")) is not null && fronts.All(WebAddress.IsHostName)
            && (!arguments.Has("ampcache") || WebAddress.HostOf(arguments.Value("ampcache")) is not null);
    }

    private static bool HasDnsTunnel(ImmutableArray<KeyValuePair<string, string>> arguments) =>
        arguments.Value("domain") is { } domain && WebAddress.IsHostName(domain)
        && arguments.Value("pubkey") is { Length: 64 } key && key.All(char.IsAsciiHexDigit)
        && (WebAddress.HostOf(arguments.Value("doh")) is not null || arguments.Value("dot") is { } dot && Resolver().IsMatch(dot));

    private static ImmutableArray<KeyValuePair<string, string>> Pairs(ImmutableArray<string> arguments) =>
        [.. arguments.Select(a => a.Split('=', 2)).Select(pair => KeyValuePair.Create(pair[0], pair[1]))];

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex KindName();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+=.+\z")]
    private static partial Regex Argument();

    [GeneratedRegex(@"^[A-Za-z0-9+/]{70}\z")]
    private static partial Regex Obfs4Cert();

    [GeneratedRegex(@"^sqs\.[A-Za-z0-9_-]+\.amazonaws\.com\z")]
    private static partial Regex AmazonQueue();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.-]*:[0-9]{1,5}\z")]
    private static partial Regex Resolver();
}
