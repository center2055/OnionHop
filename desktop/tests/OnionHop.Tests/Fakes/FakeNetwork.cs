using OnionHop.Core.Computer;

namespace OnionHop.Tests.Fakes;

internal sealed class FakeNetwork : INetworkFacts
{
    public event Action? Changed;

    public NetworkKey? Current { get; private set; } = new("home");

    public string? SearchDomain { get; private set; }

    public bool HasListeners => Changed is not null;

    public void MoveTo(NetworkKey? network, string? searchDomain = null)
    {
        Current = network;
        SearchDomain = searchDomain;
        Changed?.Invoke();
    }
}
