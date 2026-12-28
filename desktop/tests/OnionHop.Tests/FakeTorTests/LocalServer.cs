using System.Net;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>A test server on this computer. It sends back every byte that it gets.</summary>
public sealed class LocalServer : IAsyncDisposable
{
    private readonly LocalService _service = new((visitor, over) => visitor.CopyToAsync(visitor, over));

    public IPEndPoint EndPoint => _service.EndPoint;

    public int Connections => _service.Visits;

    public ValueTask DisposeAsync() => _service.DisposeAsync();
}
