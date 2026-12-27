using System.Globalization;
using OnionHop.App.Logs;
using OnionHop.App.Start;
using OnionHop.Core.Net;

namespace OnionHop.App.Tests.Start;

/// <summary>Opens nothing and asks nobody. The test says what a server answers and sees what was wanted.</summary>
internal sealed class FakeOutside(string folder, FirstOpening first, string version = "v4.0.0")
{
    /// <summary>What would have been opened, in the order in which it came.</summary>
    public List<string> Opened { get; } = [];

    /// <summary>The questions to servers: the port of Tor and what it is for if it goes through it, and the address.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>Null: no server answers.</summary>
    public Func<Uri, string>? Answer { get; set; }

    /// <summary>The files that would have been written, with their names.</summary>
    public List<(string Name, string Text)> Saved { get; } = [];

    /// <summary>What becomes of the next one.</summary>
    public SaveResult WhatSaving { get; set; } = SaveResult.Saved;

    /// <summary>Lets a test look at the moment in which a server has not answered yet.</summary>
    public Task Thinking { get; set; } = Task.CompletedTask;

    /// <summary>Where OnionHop would have been unpacked. Empty until a test puts something into it.</summary>
    public string Package { get; } = Path.Combine(folder, "package");

    public Outside Parts => field ??= new Outside(
        AskAsync,
        website => Opened.Add(website.AbsoluteUri),
        page => Opened.Add($"{page}"),
        () =>
        {
            Opened.Add("close OnionHop 3");
            return Task.CompletedTask;
        },
        "a command",
        Package,
        "OnionHop",
        Path.Combine("OnionHop", "bridges", "lyrebird"),
        folder,
        (_, name, text) =>
        {
            if (WhatSaving == SaveResult.Saved) Saved.Add((name, text));
            return Task.FromResult(WhatSaving);
        },
        version,
        first);

    private async Task<WebAnswer> AskAsync(WebWay way, WebQuestion question, CancellationToken cancel)
    {
        Asked.Add(way switch
        {
            WebWay.ThroughTor tor => string.Create(CultureInfo.InvariantCulture, $"{tor.SocksPort} {tor.Password} {question.Address}"),
            WebWay.ThroughProxy { Proxy.Host: var proxy } => $"through {proxy} {question.Address}",
            _ => $"{question.Address}",
        });

        // The real one does not go on on the thread of the window either.
        await Thinking.WaitAsync(cancel).ConfigureAwait(false);
        return new WebAnswer(Answer?.Invoke(question.Address) ?? throw new WebFailure("Nobody answers"), null);
    }
}
