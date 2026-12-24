using System.Security.Cryptography;
using FakeTor.Configuration;

namespace FakeTor.Control;

/// <summary>The login of one control connection with cookie, SAFECOOKIE, password or nothing. Every mistake ends the connection.</summary>
internal sealed class ControlLogin(FakeTorProcess tor)
{
    private const int CookieSize = 32;

    private bool _wasAsked;
    private byte[]? _expectedResponse;

    public bool IsDone { get; private set; }

    private bool HasPassword => tor.Config.Passwords.Count > 0;

    private bool HasCookie => tor.Cookie.Length > 0;

    /// <summary>Tor answers it once before the login. Null if it is one too many.</summary>
    public string? ProtocolInfo(string arguments)
    {
        if (!IsDone && _wasAsked)
            return null;
        _wasAsked = true;
        // Tor takes every number and answers with version 1.
        if (arguments.Split(' ').FirstOrDefault(word => !word.All(char.IsAsciiDigit)) is { } wrong)
            return ControlText.End(513, $"No such version {QuotedText.Write(wrong)}");

        string methods = (HasCookie, HasPassword) switch
        {
            (true, true) => "COOKIE,SAFECOOKIE,HASHEDPASSWORD",
            (true, false) => "COOKIE,SAFECOOKIE",
            (false, true) => "HASHEDPASSWORD",
            _ => "NULL",
        };
        string file = HasCookie ? $" COOKIEFILE={QuotedText.Write(tor.CookieFile)}" : "";
        return ControlText.Middle(250, "PROTOCOLINFO 1")
            + ControlText.Middle(250, $"AUTH METHODS={methods}{file}")
            + ControlText.Middle(250, $"VERSION Tor=\"{tor.Script.Version}\"")
            + ControlText.Ok;
    }

    /// <summary>First half of SAFECOOKIE: Tor shows that it knows the cookie too.</summary>
    public string? Challenge(string arguments)
    {
        if (_expectedResponse is not null)
            return null;
        _wasAsked = true;
        string[] words = arguments.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals("SAFECOOKIE", StringComparison.OrdinalIgnoreCase))
            return ControlText.End(513, "AUTHCHALLENGE only supports SAFECOOKIE authentication");
        if (!HasCookie)
            return ControlText.End(515, "Cookie authentication is disabled");
        if (words.Length < 2)
            return ControlText.End(512, "Wrong number of arguments for AUTHCHALLENGE");
        if (ReadSecret(words[1]) is not { } clientNonce)
            return ControlText.End(513, "Invalid base16 client nonce");

        byte[] serverNonce = RandomNumberGenerator.GetBytes(CookieSize);
        byte[] message = [.. tor.Cookie, .. clientNonce, .. serverNonce];
        byte[] serverHash = HMACSHA256.HashData("Tor safe cookie authentication server-to-controller hash"u8, message);
        _expectedResponse = HMACSHA256.HashData("Tor safe cookie authentication controller-to-server hash"u8, message);
        return ControlText.End(250, $"AUTHCHALLENGE SERVERHASH={Convert.ToHexString(serverHash)} SERVERNONCE={Convert.ToHexString(serverNonce)}");
    }

    public string Authenticate(string arguments)
    {
        string? problem = ReadSecret(arguments) is { } secret
            ? ProblemWith(secret, isQuoted: arguments.StartsWith('"')) is { } reason ? ControlText.End(515, "Authentication failed: " + reason) : null
            : ControlText.End(551, "Invalid hexadecimal encoding.  Maybe you tried a plain text password?  "
                + "If so, the standard requires that you put it in double quotes.");
        IsDone = problem is null;
        return problem ?? ControlText.Ok;
    }

    private string? ProblemWith(byte[] secret, bool isQuoted)
    {
        if (!HasCookie && !HasPassword)
            return null;
        if (_expectedResponse is not null)
        {
            if (secret.Length != _expectedResponse.Length)
                return "Wrong length for safe cookie response.";
            return secret.AsSpan().SequenceEqual(_expectedResponse) ? null : "Safe cookie response did not match expected value.";
        }
        if (HasCookie && secret.AsSpan().SequenceEqual(tor.Cookie))
            return null;
        if (HasPassword && tor.Config.Passwords.Any(hash => hash.Fits(secret)))
            return null;

        if (HasCookie && HasPassword)
            return "Password did not match HashedControlPassword *or* authentication cookie.";
        if (HasCookie)
            return secret.Length == CookieSize ? "Authentication cookie did not match expected value." : "Wrong length on authentication cookie.";
        return "Password did not match HashedControlPassword value from configuration"
            + (isQuoted ? "" : ". Maybe you tried a plain text password? If so, the standard requires that you put it in double quotes.");
    }

    /// <summary>A secret is written in hex or as quoted text. Null if it is neither.</summary>
    private static byte[]? ReadSecret(string text)
    {
        if (text.StartsWith('"'))
        {
            int at = 0;
            return QuotedText.ReadBytes(text, ref at);
        }
        return text.Length % 2 == 0 && text.All(char.IsAsciiHexDigit) ? Convert.FromHexString(text) : null;
    }
}
