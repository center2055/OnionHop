using System.Globalization;
using System.Net;
using OnionHop.App.Start;

namespace OnionHop.App.Tests.Start;

/// <summary>Opens nothing and asks nobody. The test says what a server answers and sees what was wanted.</summary>
internal sealed class FakeOutside(string folder, FirstOpening first, string version = "v4.0.0")
{
    /// <summary>What would have been opened, in the order in which it came.</summary>
    public List<string> Opened { get; } = [];

    /// <summary>The questions to servers: the port of Tor if it goes through it, and the address.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>Null: no server answers.</summary>
    public Func<Uri, HttpResponseMessage>? Answer { get; set; }

    /// <summary>Lets a test look at the moment in which a server has not answered yet.</summary>
    public Task Thinking { get; set; } = Task.CompletedTask;

    public Outside Parts => field ??= new Outside(
        port => new Web(this, port),
        website => Opened.Add(website.AbsoluteUri),
        page => Opened.Add($"{page}"),
        () =>
        {
            Opened.Add("close OnionHop 3");
            return Task.CompletedTask;
        },
        now => $"Report of {now.State.GetType().Name}",
        "a command",
        "OnionHop",
        Path.Combine("OnionHop", "bridges", "lyrebird"),
        folder,
        version,
        first);

    private sealed class Web(FakeOutside outside, int? port) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            outside.Asked.Add(string.Create(CultureInfo.InvariantCulture, $"{port} {request.RequestUri}").TrimStart());

            // The real one does not go on on the thread of the window either.
            await outside.Thinking.WaitAsync(cancellationToken).ConfigureAwait(false);
            return outside.Answer?.Invoke(request.RequestUri!) ?? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
}
