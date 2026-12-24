using System.Net;
using System.Text.Json.Serialization;

namespace FakeTor.Socks;

[JsonConverter(typeof(JsonStringEnumConverter<SocksCommand>))]
public enum SocksCommand { Connect = 1, Resolve = 0xF0, ResolvePtr = 0xF1 }

/// <summary>What an app asked for. User and Password are null if it did not log in.</summary>
public sealed record SocksRequest(SocksCommand Command, string Host, int Port, string? User, string? Password)
{
    /// <summary>False means that the app had looked up the name itself, outside of Tor.</summary>
    public bool IsByName => !IPAddress.TryParse(Host, out _);
}
