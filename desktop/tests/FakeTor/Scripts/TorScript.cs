using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FakeTor.Scripts;

/// <summary>What a FakeTor does: how it starts, which places it reaches and where it answers wrongly. Every change gives a new script.</summary>
public sealed record TorScript
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public IReadOnlyList<ScriptStep> Steps { get; init; } = [];

    public IReadOnlyList<TorSite> Sites { get; init; } = [];

    public IReadOnlyList<TorRelay> Relays { get; init; } = TorRelay.Standard;

    public IReadOnlyList<ScriptedAnswer> Answers { get; init; } = [];

    public string Version { get; init; } = "0.4.9.18";

    /// <summary>Time that a new circuit takes. The first one is ready when the start is done or the network is switched on again.</summary>
    public TimeSpan CircuitTime { get; init; }

    /// <summary>Runs the programs of ClientTransportPlugin as Tor does. Without it they are only read and checked.</summary>
    public bool StartsTransports { get; init; }

    /// <summary>
    /// A file for the requests, one line JSON each, if FakeTor is a program of its own. It stays open: whoever reads it before the end
    /// has to open it with FileShare.ReadWrite.
    /// </summary>
    public string? RequestFile { get; init; }

    public static TorScript FromJson(string text) => JsonSerializer.Deserialize<TorScript>(text, Json)!;

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public TorScript Then(params ScriptStep[] steps) => this with { Steps = [.. Steps, .. steps] };

    /// <summary>The same steps with a pause before each phase of the start.</summary>
    public TorScript Slowed(TimeSpan pause) =>
        this with { Steps = [.. Steps.SelectMany(step => step is Phase ? new[] { new Pause(pause), step } : [step])] };

    /// <summary>Connections to the host end at a test server on this computer.</summary>
    public TorScript Reaches(string host, IPEndPoint server) => With(new TorSite(host) { Server = server });

    public TorScript With(params TorSite[] sites) => this with { Sites = [.. Sites, .. sites] };

    public TorScript With(params ScriptedAnswer[] answers) => this with { Answers = [.. Answers, .. answers] };

    /// <summary>Finds mistakes of the script itself before FakeTor starts.</summary>
    internal void Check()
    {
        foreach (var site in Sites.Where(site => site.Server is { } server && !IPAddress.IsLoopback(server.Address)))
            throw new ArgumentException($"The test server for {site.Host} is not on this computer.");
        foreach (string tag in Steps.OfType<Phase>().Select(phase => phase.Tag).Where(tag => !BootstrapPhase.ByTag.ContainsKey(tag)))
            throw new ArgumentException($"Tor has no phase \"{tag}\".");
    }
}
