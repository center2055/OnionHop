namespace OnionHop.Tunnel;

/// <summary>How the tunnel names itself at Tor's port. Requests with different passwords never share a circuit.</summary>
public static class TunnelLogins
{
    /// <summary>Tor knows by this user that the password is only there to tell its users apart.</summary>
    public const string User = "<torS0X>0";

    /// <summary>The questions for the addresses of names. With a hyphen, which no login of a program can have.</summary>
    public const string ForNames = "tunnel-names";
}
