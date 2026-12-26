using System.Collections.Immutable;
using System.Globalization;

namespace OnionHop.Tunnel.SingBox;

/// <summary>The ways out: Tor's SOCKS port with a login per program, and past Tor.</summary>
internal static class Outbounds
{
    public const string Tor = "tor";
    public const string TorForNames = "tor-names";
    public const string TorForCheck = "tor-check";
    public const string Direct = "direct";

    /// <summary>Tor knows by this name that the password is only there to tell its users apart.</summary>
    private const string LoginName = "<torS0X>0";

    /// <summary>With a hyphen, which no login of a program can have.</summary>
    private const string LoginForNames = "tunnel-names";

    public static IReadOnlyList<Outbound> Build(RoutingPlan plan) =>
    [
        ThroughTor(Tor, login: null, plan),
        ThroughTor(TorForNames, LoginForNames, plan),
        ThroughTor(TorForCheck, plan.Check.RouteToken, plan),
        .. Tokens(plan.Apps).Select(token => ThroughTor(Tag(token, plan.Apps), token, plan)),
        new("direct", Direct),
    ];

    /// <summary>A number, because these words stand in the log and the token belongs to nobody else.</summary>
    public static string Tag(string? token, ImmutableArray<AppRoute> apps) =>
        token is null ? Tor : string.Create(CultureInfo.InvariantCulture, $"tor-app{Tokens(apps).TakeWhile(other => other != token).Count() + 1}");

    private static IEnumerable<string> Tokens(ImmutableArray<AppRoute> apps) => apps.Select(app => app.RouteToken).OfType<string>().Distinct();

    private static Outbound ThroughTor(string tag, string? login, RoutingPlan plan) => new("socks", tag)
    {
        Server = plan.TorSocks.Address.ToString(),
        ServerPort = plan.TorSocks.Port,
        Version = "5",
        Username = login is null ? null : LoginName,
        Password = login,
    };
}
