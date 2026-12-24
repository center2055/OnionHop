using System.Globalization;
using System.Net;
using FakeTor.Configuration;
using FakeTor.Scripts;

namespace FakeTor.Network;

/// <summary>Streams share a circuit only if all of this is the same: login, address of the device, listener and the count of new identities.</summary>
internal sealed record Isolation(string? User, string? Password, IPAddress? Device, string Listener, int Nym);

internal sealed class TorCircuit(int id, IReadOnlyList<TorRelay> path, DateTimeOffset created, Isolation? wantedBy)
{
    public int Id => id;

    public IReadOnlyList<TorRelay> Path => path;

    /// <summary>The streams that it was built for. A clean circuit still takes whoever comes first.</summary>
    public Isolation? WantedBy => wantedBy;

    public int HopsBuilt { get; set; }

    public bool IsBuilt => HopsBuilt == path.Count;

    public Isolation? UsedBy { get; set; }

    public DateTimeOffset DirtySince { get; set; }

    /// <summary>No new stream may use it, open ones go on.</summary>
    public bool Retired { get; set; }

    public List<TorStream> Streams { get; } = [];

    public string State => IsBuilt ? "BUILT" : HopsBuilt > 0 ? "EXTENDED" : "LAUNCHED";

    /// <summary>The line of circuit-status and of the CIRC event behind the state.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (HopsBuilt > 0)
            parts.Add(string.Join(',', path.Take(HopsBuilt).Select(relay => relay.LongName)));
        parts.Add("BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL");
        parts.Add("TIME_CREATED=" + created.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(UsedBy?.User))
            parts.Add("SOCKS_USERNAME=" + QuotedText.Write(UsedBy.User));
        if (!string.IsNullOrEmpty(UsedBy?.Password))
            parts.Add("SOCKS_PASSWORD=" + QuotedText.Write(UsedBy.Password));
        return string.Join(' ', parts);
    }
}
