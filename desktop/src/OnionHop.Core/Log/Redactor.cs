using System.Text.RegularExpressions;
using OnionHop.Core.Settings;

namespace OnionHop.Core.Log;

/// <summary>
/// Takes out of any text what could hurt somebody when it is shared: bridges, addresses, logins, the sites people visit and
/// the names of their accounts. People post their logs in public, and censors read them there to find bridges (#81, #98).
/// The same rules as in LogRedactor.kt of the Android app, and what only a computer has. It rather hides too much: versions,
/// file names, settings and names in our own code stay, unknown names with a dot do not.
/// </summary>
public sealed partial class Redactor
{
    /// <summary>What comes out if a rule takes too long on a strange text. Nothing of it may get through unread.</summary>
    internal const string NotReadable = "[a text that could not be checked]";

    private const string Address = "[ip]", Host = "[host]", Onion = "[onion]", Relay = "[relay]", Hidden = "[hidden]";
    private const string Home = "~";
    private const RegexOptions Plain = RegexOptions.CultureInvariant;
    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    /// <summary>In milliseconds. No honest line needs a hundredth of it.</summary>
    private const int Patience = 2000;

    private const string FourNumbers = @"\d{1,3}(?:\.\d{1,3}){3}";

    /// <summary>What stands behind the name of a setting. A line can be cut off before the last quotation mark.</summary>
    private const string Value = @"(?:\[hidden\]|""(?:[^""\\\r\n]|\\.)*""?|\\""[^""\r\n]*""?|'[^'\r\n]*'?|[^\s""']\S*)";

    private readonly Regex? _home;

    /// <param name="homeFolder">
    /// The folder of the user. The usual places are found without it, so null or something useless does no harm.
    /// </param>
    public Redactor(string? homeFolder)
    {
        // Something like "C:" or "/" would tear holes into every line.
        if (homeFolder?.Trim().TrimEnd('/', '\\') is not { Length: >= 4 } home) return;

        // Programs print it with other slashes, with double ones and in another case.
        var parts = home.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
        var start = home[0] is '/' or '\\' ? @"[/\\]+" : "";
        _home = new Regex(@"(?<![\w.-])" + start + string.Join(@"[/\\]+", parts) + @"(?![\w-])", AnyCase, TimeSpan.FromMilliseconds(Patience));
    }

    /// <summary>Never throws, whatever goes in. Twice gives the same as once.</summary>
    public string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        try
        {
            text = _home?.Replace(text, Home) ?? text;
            return Rules(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return NotReadable;
        }
    }

    /// <summary>In this order: what stands in an argument or a link must not be taken apart by the rules behind.</summary>
    private static string Rules(string text)
    {
        text = WindowsUser().Replace(text, "$1" + Hidden);
        text = UnixUser().Replace(text, "$1" + Hidden);
        text = LoginLine().Replace(text, "$1" + Hidden);
        text = Login().Replace(text, "$1" + Hidden);
        text = TorOption().Replace(text, "$1" + Hidden);
        text = Argument().Replace(text, "$1=" + Hidden);
        text = Key().Replace(text, "$1:" + Hidden);
        text = RefusedPiece().Replace(text, Hidden);
        text = ServerName().Replace(text, "$1" + Host);
        text = Link().Replace(text, link => IsPublic(link.Groups["host"].Value) ? link.Value
            : IsThisComputer(link.Groups["host"].Value) ? $"{link.Groups["kind"].Value}://{link.Groups["host"].Value}"
            : $"{link.Groups["kind"].Value}://{Host}");
        text = LoginOfProxy().Replace(text, Hidden);
        text = Mail().Replace(text, Hidden);
        text = OnionName().Replace(text, Onion);
        text = Fingerprint().Replace(text, Relay);
        text = LongKey().Replace(text, Hidden);
        text = HardwareAddress().Replace(text, Hidden);
        text = Address6().Replace(text, found => IsAddress6(found.Groups[1].Value) ? Address : found.Value);
        text = Address4().Replace(text, found => IsHarmless(found.Groups[1].Value) ? found.Value : Address);
        text = HostName().Replace(text, found => IsPublic(found.Value) || IsName(found.Value, found.Groups[1].Value) ? found.Value : Host);
        return PortBehind().Replace(text, "$1");
    }

    /// <summary>Tells an address from a time of day, which has colons too.</summary>
    private static bool IsAddress6(string text) =>
        text is not ("::" or "::1") && (text.Contains("::", StringComparison.Ordinal) || text.Count(':'.Equals) == 7 || text.Contains('.', StringComparison.Ordinal));

    /// <summary>This computer, and Tor's version, which looks like an address in 0.0.0.0/8.</summary>
    private static bool IsHarmless(string address) => address.StartsWith("127.", StringComparison.Ordinal) || address.StartsWith("0.", StringComparison.Ordinal);

    private static bool IsThisComputer(string host) => LocalHost().IsMatch(host);

    /// <summary>Tor's messages send people to its own pages.</summary>
    private static bool IsPublic(string host) =>
        host.Equals("torproject.org", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".torproject.org", StringComparison.OrdinalIgnoreCase);

    /// <summary>A file, a setting or something in a program, and no site. Endings that sites have too, such as .app or .zip, are not in the list.</summary>
    private static bool IsName(string name, string ending) =>
        FileEnding().IsMatch(ending) || CodeName().IsMatch(name) || Library().IsMatch(name) || SettingsRegistry.Find(name) is not null;

    /// <summary>
    /// The name of an account can have blanks. Without a slash behind it the rest of the line goes too. In front of the folder
    /// can stand C:, \\PC\c$ or \Device\HarddiskVolume3.
    /// </summary>
    [GeneratedRegex(@"((?:\b[a-z]:[/\\]+|\\)(?:users|documents and settings)[/\\]+)(?!(?:public|default|\[hidden\])[/\\])[^/\\""<>|:*?\r\n]+", AnyCase, Patience)]
    private static partial Regex WindowsUser();

    [GeneratedRegex(@"(/(?:home|users|media)/+)(?!shared/|\[hidden\])[^/\s""'<>|:;,)]+", AnyCase, Patience)]
    private static partial Regex UnixUser();

    [GeneratedRegex(@"((?:proxy-)?authorization:\s*)[^\r\n""]+", AnyCase, Patience)]
    private static partial Regex LoginLine();

    /// <summary>Also with something in front, such as proxyPassword, and in JSON that stands in a text itself.</summary>
    [GeneratedRegex(
        @"(?<![\w-])((?:login|pass|[\w-]*(?:user|username|password|passwort|passwd|passphrase|pwd|token|secret))(?:\\?[""'])?\s*[:=]\s*)" + Value, AnyCase, Patience)]
    private static partial Regex Login();

    /// <summary>As in Tor's configuration, in its control protocol and as arguments of a program. The proxy can be a name without a dot.</summary>
    [GeneratedRegex(@"\b((?:socks5proxyusername|socks5proxypassword|https?proxyauthenticator|hashedcontrolpassword|socks[45]proxy|https?proxy)(?:\s*=\s*|\s+))" + Value, AnyCase, Patience)]
    private static partial Regex TorOption();

    /// <summary>The settings in a bridge line.</summary>
    [GeneratedRegex(
        @"(?<![\w-])(cert|cert-domain|url|addr|address|server|server-?name|sni|sni-imitation|fronts?|ampcache|broker|sqsqueue|sqscreds|ice|fingerprint|rsa_id|node-id|public-key|pubkey|targets|doh|dot|domain|host)" +
        @"=(?:""[^""\r\n]*""|[^\s""]+)",
        AnyCase, Patience)]
    private static partial Regex Argument();

    /// <summary>The key of an onion address.</summary>
    [GeneratedRegex(@"\b(ed25519-v3|rsa1024|x25519):[A-Za-z0-9+/=]+", AnyCase, Patience)]
    private static partial Regex Key();

    /// <summary>
    /// Tor and the bridge programs repeat a piece of a line that they refuse. Tor also says the name of a bridge, by which
    /// the public search for relays finds it.
    /// </summary>
    [GeneratedRegex(
        @"(?<=(?:bridge|bridge descriptor|bridge address|cannot parse|, found|, at) ')[^'\r\n]*(?=')|(?<=(?:cannot parse|, found|, at) "")[^""\r\n]*(?="")" +
        @"|(?<=')[^'\r\n]*(?=' is (?:not a (?:valid )?|too short to be a )k=v)|(?<=not a c identifier \()[^)\r\n]*",
        AnyCase, Patience)]
    private static partial Regex RefusedPiece();

    [GeneratedRegex(@"\b(SNI: ?)[^\s""']+", Plain, Patience)]
    private static partial Regex ServerName();

    [GeneratedRegex(@"\b(?<kind>[a-z][a-z0-9+.-]{0,30}):\\?/\\?/(?<host>\[[0-9a-f:.]*\](?::\d+)?|[^\s/""'<>]+)[^\s""'<>]*", AnyCase, Patience)]
    private static partial Regex Link();

    [GeneratedRegex(@"^(?:127\.\d+\.\d+\.\d+|localhost|\[::1\])(?::\d+)?$", AnyCase, Patience)]
    private static partial Regex LocalHost();

    /// <summary>In front of any proxy, also of one without a dot. The password can have an @.</summary>
    [GeneratedRegex(@"(?<![^\s""'<>()])[^\s:""'<>()]+:[^\s""'<>()]*@(?:\[[0-9a-f:.]*\]|[\p{L}\p{N}_.-]+)(?::\d{1,5})?", AnyCase, Patience)]
    private static partial Regex LoginOfProxy();

    [GeneratedRegex(@"(?<![^\s@""'<>()])[^\s@""'<>()]+@[\p{L}\p{N}_-]+(?:\.[\p{L}\p{N}_-]+)+(?::\d{1,5})?", Plain, Patience)]
    private static partial Regex Mail();

    [GeneratedRegex(@"(?<![\w.-])(?:[\w-]+\.)*[a-z2-7]{16,56}\.onion\b|\b[a-z2-7]{56}\b", AnyCase, Patience)]
    private static partial Regex OnionName();

    /// <summary>$FINGERPRINT~nickname [newer identity], where everything but the fingerprint can be missing.</summary>
    [GeneratedRegex(@"\$?\b[0-9A-Fa-f]{40,}\b(?:[~=]\w{1,19})?(?: \[[A-Za-z0-9+/]{43}\])?", Plain, Patience)]
    private static partial Regex Fingerprint();

    /// <summary>The newer identity of a relay and the certificate of an obfs4 bridge, by their lengths.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9+/])(?:[A-Za-z0-9+/]{70}|[A-Za-z0-9+/]{43})(?![A-Za-z0-9+/])=?", Plain, Patience)]
    private static partial Regex LongKey();

    [GeneratedRegex(@"(?<![\w:-])[0-9A-Fa-f]{2}(?:([:-])[0-9A-Fa-f]{2})(?:\1[0-9A-Fa-f]{2}){4}(?![\w:-])", Plain, Patience)]
    private static partial Regex HardwareAddress();

    [GeneratedRegex(@"\[?(?<![\w:.])((?:[0-9A-Fa-f]{0,4}:){2,7}(?:" + FourNumbers + @"|[0-9A-Fa-f]{0,4}))(?![\w:])(?:%\w+)?(?:\](?::\d{1,5})?)?", Plain, Patience)]
    private static partial Regex Address6();

    /// <summary>Somebody has written the port with a dot (3.13).</summary>
    [GeneratedRegex(@"(?<![\w.])(" + FourNumbers + @")(?:[.:]\d{1,5})?(?!\w|\.\d)", Plain, Patience)]
    private static partial Regex Address4();

    /// <summary>In every script: some write their vowels as marks, or put a mark without a width between two letters.</summary>
    [GeneratedRegex(
        @"(?<![\p{L}\p{M}\p{N}_][.-]?)(?:[\p{L}\p{N}_](?:[\p{L}\p{M}\p{N}\u200C\u200D_-]*[\p{L}\p{M}\p{N}_])?\.)+" +
        @"(\p{L}[\p{L}\p{M}\p{N}\u200C\u200D-]*[\p{L}\p{M}\p{N}])(?![\p{L}\p{M}\p{N}_-])",
        Plain, Patience)]
    private static partial Regex HostName();

    /// <summary>The port of a bridge is often a strange number, and together with the country enough to find it.</summary>
    [GeneratedRegex(@"(?:\[(?=\[\w+\]\]))?(\[(?:ip|host|onion|relay|hidden)\])\]?(?::\d{1,5}(?!\w)| \(port \d{1,5}\))", Plain, Patience)]
    private static partial Regex PortBehind();

    [GeneratedRegex("^(?:exe|dll|json|toml|txt|log|tmp|lock|yml|cs|conf|dylib|plist|desktop|service|cmd|v4-new|appimage)$", AnyCase, Patience)]
    private static partial Regex FileEnding();

    /// <summary>The names of .NET, ours, those of the Linux desktops, and those of other languages, whose last part has a capital letter inside.</summary>
    [GeneratedRegex(@"^(?:System|Microsoft|OnionHop|OnionHopV3|Avalonia|org\.(?:freedesktop|gnome|kde))\.|\.\w*(?:[a-z][A-Z]|[A-Z]{2}[a-z])\w*$", Plain, Patience)]
    private static partial Regex CodeName();

    [GeneratedRegex(@"^lib[\w-]+(?:\.[\w-]+)*\.so$", Plain, Patience)]
    private static partial Regex Library();
}
