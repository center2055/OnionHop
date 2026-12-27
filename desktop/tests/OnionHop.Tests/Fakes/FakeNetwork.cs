using System.Collections.Immutable;
using OnionHop.Core.Computer;

namespace OnionHop.Tests.Fakes;

internal sealed class FakeNetwork : INetworkFacts
{
    public event Action? Changed;

    public NetworkKey? Current { get; private set; } = new("home");

    public ImmutableArray<string> SearchDomains { get; set; } = [];

    public bool HasListeners => Changed is not null;

    public void MoveTo(NetworkKey? network)
    {
        Current = network;
        Changed?.Invoke();
    }
}
