using OnionHop.Core.Computer;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The proxy setting of one system, without that system. It knows what the real one does with each call, and nothing of
/// our notes or of what we expect.
/// </summary>
public abstract class FakeDesktop
{
    /// <summary>Runs before every single change. Tests let it fail here.</summary>
    public Action Changing { get; set; } = () => { };

    /// <summary>Every setting in one text, to compare it as a whole.</summary>
    public abstract string Settings { get; }

    /// <summary>What programs that are already running believe.</summary>
    public abstract string SeenByPrograms { get; }

    internal abstract IProxyStore Store { get; }

    /// <summary>Somebody sets a proxy by hand. Nulls switch it off, as the settings page of the system does.</summary>
    public abstract void SetByHand(ProxyState proxy);

    public ProxyState Shown => Assert.Single(Store.Describe(Store.ReadAsync(CancellationToken.None).GetAwaiter().GetResult() ?? []).Distinct());
}

/// <summary>
/// Runs only the tools of one desktop. Everything else, such as a tool that asks for the password of an administrator or
/// one that changes DNS, is an error of the test (#84, 3.13).
/// </summary>
internal abstract class FakeTools : FakeDesktop, IToolRunner
{
    public Task<ToolAnswer?> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        return Task.FromResult(Run(tool, [.. arguments]));
    }

    protected static ToolAnswer Good(string output = "") => new(0, output, "");

    protected static InvalidOperationException Forbidden(string tool, string[] arguments) => new($"Nothing may run this: {tool} {string.Join(' ', arguments)}");

    protected abstract ToolAnswer? Run(string tool, string[] arguments);
}
