using System.Text.Json.Serialization;

namespace OnionHop.Tunnel.SingBox;

// The configuration file of sing-box 1.14.9, only with the fields that OnionHop uses. The names of the fields are the ones
// in the file, written small and with underscores.

internal sealed record ConfigFile(
    LogPart Log,
    CertificatePart Certificate,
    NamePart Dns,
    IReadOnlyList<Inbound> Inbounds,
    IReadOnlyList<Outbound> Outbounds,
    RoutePart Route,
    ExtraPart? Experimental);

internal sealed record LogPart(string Level, bool Timestamp);

internal sealed record CertificatePart(string Store);

internal sealed record NamePart(IReadOnlyList<NameServer> Servers, IReadOnlyList<Rule> Rules, string Final);

internal sealed record NameServer(string Type, string Tag)
{
    public string? Inet4Range { get; init; }
    public string? Inet6Range { get; init; }
    public string? Server { get; init; }
    public int? ServerPort { get; init; }
    public string? Detour { get; init; }
}

internal sealed record Inbound(string Type, string Tag)
{
    public string? InterfaceName { get; init; }
    public IReadOnlyList<string>? Address { get; init; }
    public bool? AutoRoute { get; init; }
    public bool? StrictRoute { get; init; }
    public int? Iproute2TableIndex { get; init; }
    public int? Iproute2RuleIndex { get; init; }
    public IReadOnlyList<string>? RouteAddress { get; init; }
    public string? Stack { get; init; }
    public int? Mtu { get; init; }
    public string? Listen { get; init; }
    public int? ListenPort { get; init; }
}

internal sealed record Outbound(string Type, string Tag)
{
    public string? Server { get; init; }
    public int? ServerPort { get; init; }
    public string? Version { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }
}

internal sealed record RoutePart(
    bool AutoDetectInterface,
    bool FindProcess,
    Resolver DefaultDomainResolver,
    IReadOnlyList<Rule> Rules,
    string Final,
    IReadOnlyList<ListPart>? RuleSet);

internal sealed record Resolver(string Server);

internal sealed record ListPart(string Type, string Tag, string Format, string Path);

internal sealed record ExtraPart(ControlPort ClashApi);

internal sealed record ControlPort(string ExternalController, string Secret, string DefaultMode);

/// <summary>
/// One rule for connections or for names: first what it fits, then what happens. Within a field one value is enough, but
/// all fields have to fit.
/// </summary>
internal sealed record Rule
{
    public string? Type { get; init; }
    public string? Mode { get; init; }
    public IReadOnlyList<Rule>? Rules { get; init; }
    public bool? Invert { get; init; }
    public IReadOnlyList<string>? Inbound { get; init; }
    public IReadOnlyList<string>? QueryType { get; init; }
    public string? ClashMode { get; init; }
    public bool? MatchResponse { get; init; }
    public string? ResponseRcode { get; init; }
    public IReadOnlyList<string>? ProcessPath { get; init; }
    public IReadOnlyList<string>? ProcessPathRegex { get; init; }
    public IReadOnlyList<int>? UserId { get; init; }
    public IReadOnlyList<string>? Domain { get; init; }
    public IReadOnlyList<string>? DomainSuffix { get; init; }
    public IReadOnlyList<string>? DomainRegex { get; init; }
    public IReadOnlyList<string>? RuleSet { get; init; }
    public bool? IpIsPrivate { get; init; }
    public IReadOnlyList<string>? IpCidr { get; init; }
    public IReadOnlyList<string>? Network { get; init; }
    public IReadOnlyList<int>? Port { get; init; }
    public IReadOnlyList<string>? PortRange { get; init; }

    public string? Action { get; init; }
    public string? Outbound { get; init; }
    public string? Server { get; init; }
    public int? RewriteTtl { get; init; }
    public string? Rcode { get; init; }
    public bool? NoDrop { get; init; }
    public IReadOnlyList<string>? Sniffer { get; init; }
    public string? Timeout { get; init; }

    public Rule To(string outbound) => this with { Action = "route", Outbound = outbound };

    /// <summary>With an answer every time. Without "no drop" the program falls silent after 50 refusals, and others wait for nothing.</summary>
    public Rule Refused() => this with { Action = "reject", NoDrop = true };
}

/// <summary>Written out by the compiler: the helper is a native program without reflection.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ConfigFile))]
internal sealed partial class ConfigJson : JsonSerializerContext;
