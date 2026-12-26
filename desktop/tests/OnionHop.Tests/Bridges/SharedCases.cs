using System.Text.Json;
using System.Text.Json.Serialization;
using OnionHop.Core.Bridges;
using OnionHop.Tests.Guards;

namespace OnionHop.Tests.Bridges;

/// <summary>The cases in data/bridge-cases.json, which the Android app has as Kotlin tests.</summary>
internal sealed record SharedCases(
    LineCase[] Lines, TextCase[] Texts, NewBridgesCase NewBridges, EndpointCases Endpoints, AddressCases Addresses,
    ArgumentCase[] ArgumentBytes, HostCase[] ContactHosts, DeadFrontCase[] WithoutFronts, LineCase[] ViaAmpCache, FrontCheckCase[] FrontChecks)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static SharedCases All { get; } = JsonSerializer.Deserialize<SharedCases>(Data.Read("bridge-cases.json"), Options)!;

    /// <summary>So that a broken loader cannot make every test green.</summary>
    public static TheoryData<int> Numbers(int count, int atLeast)
    {
        Assert.True(count >= atLeast, $"Only {count} cases.");
        return [.. Enumerable.Range(0, count)];
    }
}

internal sealed record LineCase(string? Why, string Line, string? Raw, string? Transport, string? Host, int? Port, string? Fingerprint, BridgeProblem? Problem);

internal sealed record TextCase(string Why, string Text, TextResult[] Results, string[] Bridges);

internal sealed record TextResult(string Text, string? Raw, BridgeProblem? Problem);

internal sealed record NewBridgesCase(string[] Known, string Text, string[] New);

internal sealed record EndpointCases(EndpointCase[] Good, string[] Damaged);

internal sealed record EndpointCase(string Text, string Host, int Port);

internal sealed record AddressCases(string[] MayBeProbed, string[] MustNotBeProbed);

internal sealed record ArgumentCase(string[] Arguments, int Bytes);

internal sealed record HostCase(string Line, string[] Hosts);

internal sealed record DeadFrontCase(string Why, string Line, string[] Dead, string Raw);

internal sealed record FrontCheckCase(string Line, FrontCheck[] Checks);

/// <summary>The files in desktop/data.</summary>
internal static class Data
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(SourceTree.Desktop, "data", name));
}

/// <summary>Bridges with addresses that are kept free for documentation.</summary>
internal static class Sample
{
    public const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";
    public const string Cert = "a+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Z";

    public static string Obfs4(int number = 1) => $"obfs4 192.0.2.{number}:443 {Fingerprint} cert={Cert} iat-mode=0";
    public static string WebTunnel(int number = 1) => $"webtunnel [2001:db8::{number}]:443 {Fingerprint} url=https://site{number}.example/x ver=0.0.3";
    public static string Snowflake(int number = 1) => $"snowflake 198.51.100.{number}:80 {Fingerprint} url=https://broker.example/ fronts=a{number}.example,b{number}.example ice=stun:stun{number}.example:3478";
    public static string Meek(int number = 1) => $"meek_lite 203.0.113.{number}:80 url=https://meek.example front=c{number}.example";
    public static string Plain(int number = 1) => $"203.0.113.{number}:9001 {Fingerprint}";
    public static string Dnstt(int number = 1) => $"dnstt 192.0.2.{number}:53 {Fingerprint} doh=https://dns.example/dns-query pubkey={new string('a', 64)} domain=t.example.org";

    public static BridgeLine Line(string text) => Assert.IsType<BridgeCheck.Valid>(BridgeValidator.Check(text, 1)).Line;

    public static BridgeProblem? ProblemOf(string text) => (BridgeValidator.Check(text, 1) as BridgeCheck.Invalid)?.Problem;
}
