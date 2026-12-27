using System.Collections.Immutable;
using System.Globalization;
using OnionHop.App.Settings;
using OnionHop.App.Start;
using OnionHop.Core.Import;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;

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

    /// <summary>Lets a test look at the moment in which a server has not answered yet.</summary>
    public Task Thinking { get; set; } = Task.CompletedTask;

    /// <summary>What comes from OnionHop 3 when somebody asks for it again.</summary>
    public ImportReport? Old { get; set; }

    /// <summary>Null: the user closes the window that asks for a place.</summary>
    public bool? CanSave { get; set; } = true;

    /// <summary>What was written into a file of the user.</summary>
    public string? Saved { get; private set; }

    /// <summary>What stands in the file that the user chooses. Null: they choose none.</summary>
    public string? ToLoad { get; set; }

    /// <summary>Lets a test look at the moment in which the files go.</summary>
    public Action OnDelete { get; set; } = () => { };

    /// <summary>The files that another program holds.</summary>
    public ImmutableArray<string> Held { get; set; } = [];

    public Outside Parts => field ??= new Outside(
        AskAsync,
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
        first,
        new SettingsOutside(
            SystemKind.Windows,
            () => Task.FromResult(Old),
            (_, name, text) =>
            {
                Opened.Add(name);
                if (CanSave == true) Saved = text;
                return Task.FromResult(CanSave);
            },
            _ => Task.FromResult(ToLoad),
            () =>
            {
                OnDelete();
                Opened.Add("delete everything");
                return Held;
            },
            () => Opened.Add("forget the log")));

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
