using System.Net;
using FakeTor.Configuration;

namespace FakeTor.Network;

/// <summary>Why a stream ended. Remote means that the exit said so.</summary>
internal readonly record struct StreamEnd(string Reason, bool Remote = false)
{
    public static StreamEnd Done => new("DONE");

    public string Text => Remote ? $"REASON=END REMOTE_REASON={Reason}" : $"REASON={Reason}";
}

/// <summary>One connection or question of an app.</summary>
internal sealed class TorStream(int id, bool isResolve, string host, int port, Isolation isolation, EndPoint? source) : IDisposable
{
    private readonly CancellationTokenSource _cut = new();

    public int Id => id;

    public bool IsResolve => isResolve;

    public Isolation Isolation => isolation;

    /// <summary>Name and port, and after the connection is made the address that the exit found, as in Tor.</summary>
    public string Target { get; set; } = $"{(host.Contains(':', StringComparison.Ordinal) ? $"[{host}]" : host)}:{port}";

    public string State { get; set; } = isResolve ? "NEWRESOLVE" : "NEW";

    public TorCircuit? Circuit { get; set; }

    /// <summary>Set if Tor and not the app or the site ends the stream.</summary>
    public StreamEnd? CutReason { get; set; }

    public CancellationToken Cut => _cut.Token;

    public Task CutAsync() => _cut.CancelAsync();

    /// <summary>The text of a STREAM event.</summary>
    public string Describe(string state, StreamEnd? end = null)
    {
        var parts = new List<string> { $"{id} {state} {Circuit?.Id ?? 0} {Target}" };
        if (end is { } reason)
            parts.Add(reason.Text);
        if (state == "REMAP")
            parts.Add("SOURCE=EXIT");
        if (state is "NEW" or "NEWRESOLVE")
            parts.Add($"SOURCE_ADDR={source} PURPOSE={(isResolve ? "DNS_REQUEST" : "USER")}");
        if (!string.IsNullOrEmpty(isolation.User))
            parts.Add("SOCKS_USERNAME=" + QuotedText.Write(isolation.User));
        if (!string.IsNullOrEmpty(isolation.Password))
            parts.Add("SOCKS_PASSWORD=" + QuotedText.Write(isolation.Password));
        parts.Add($"CLIENT_PROTOCOL=SOCKS5 NYM_EPOCH={isolation.Nym} SESSION_GROUP=-1");
        parts.Add("ISO_FIELDS=SOCKS_USERNAME,SOCKS_PASSWORD,CLIENTADDR,SESSION_GROUP,NYM_EPOCH");
        return string.Join(' ', parts);
    }

    public void Dispose() => _cut.Dispose();
}
