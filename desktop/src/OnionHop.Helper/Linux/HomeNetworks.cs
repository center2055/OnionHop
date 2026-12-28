namespace OnionHop.Helper.Linux;

/// <summary>Where devices at home are: the private networks, the search for devices, and an adapter without a router.</summary>
internal static class HomeNetworks
{
    public static IReadOnlyList<string> V4 { get; } = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "224.0.0.0/24", "239.255.0.0/16", "255.255.255.255"];

    public static IReadOnlyList<string> V6 { get; } = ["fc00::/7", "fe80::/10", "ff02::/16", "ff05::/16"];
}
