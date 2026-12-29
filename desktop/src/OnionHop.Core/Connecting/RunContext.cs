using System.Threading.Channels;
using OnionHop.Core.Covering;

namespace OnionHop.Core.Connecting;

/// <summary>What all parts of one running connection share.</summary>
internal sealed class RunContext
{
    // More than one part waits at it, one after the other, and a wait that was given up may still stand for a moment.
    private readonly Channel<RunEvent> _inbox = Channel.CreateUnbounded<RunEvent>();

    /// <param name="parts">What comes from outside.</param>
    /// <param name="tell">Changes what is shown.</param>
    /// <param name="isBlocked">Whether the block of an earlier connection still stands.</param>
    public RunContext(ConnectionParts parts, Action<Func<Snapshot, Snapshot>> tell, bool isBlocked)
    {
        (Parts, Tell) = (parts, tell);
        Ways = new WayFinder(parts.Bridges, parts.Network, parts.Random, parts.Time, parts.Log);
        Cover = new Cover(parts, Engine, tell, Post, isBlocked);
        Rights = new WishForRights(this);
    }

    public ConnectionParts Parts { get; }

    public Action<Func<Snapshot, Snapshot>> Tell { get; }

    public EngineSlot Engine { get; } = new();

    public WayFinder Ways { get; }

    public Cover Cover { get; }

    public WishForRights Rights { get; }

    public ChannelReader<RunEvent> Inbox => _inbox.Reader;

    /// <summary>Since when nobody answers, also past Tor. Whatever Tor takes meanwhile, only an answer ends that.</summary>
    public DateTimeOffset? OfflineSince { get; set; }

    public void Post(RunEvent said) => _inbox.Writer.TryWrite(said);

    /// <summary>From now on this is what the user has asked for. A tunnel with another plan does not count for it, until it has the new one.</summary>
    public void Take(RunEvent.Change wish)
    {
        var isOutdated = Cover.HasOldPlanFor(wish.Request);
        Tell(now => now with { Coverage = wish.Request.Coverage, Tunnel = isOutdated ? TunnelCarrying.No : now.Tunnel });
        Answer(wish.Answer, null);
    }

    /// <summary>It takes the way of the news, so whoever gets the answer already sees what has changed.</summary>
    public void Answer<T>(TaskCompletionSource<T> question, T answer) => Tell(now =>
    {
        question.SetResult(answer);
        return now;
    });
}
