using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Home;

/// <summary>The row at the foot of the card. While it connects the tries stand there, otherwise how long and how much.</summary>
internal static class HomeStrips
{
    private const int Places = 4;

    public static HomeStrip Of(HomeCase home, Texts texts)
    {
        var tries = home.State is ConnectionState.Connecting or ConnectionState.Checking or ConnectionState.Reconnecting or ConnectionState.Failed ? Tries(home, texts) : [];
        if (tries.Length == 0) return Session(home, texts);
        if (tries.Length <= Places) return new HomeStrip(HasTries: true, IsIdle: false, tries);

        var hidden = tries.Length - Places + 1;
        return new HomeStrip(HasTries: true, IsIdle: false, [new StripCell(texts.Say("tries.earlier", hidden), texts["tries.nope"]), .. tries[hidden..]]);
    }

    private static HomeStrip Session(HomeCase home, Texts texts)
    {
        var (traffic, language) = (home.Now.Traffic ?? new TrafficCount(0, 0), texts.Language);
        if (home.State is not ConnectionState.Connected connected)
        {
            return new HomeStrip(HasTries: false, IsIdle: true, [new(texts["session.time"], texts.Lasts(TimeSpan.Zero)), new(texts["session.down"], language.Size(0)), new(texts["session.up"], language.Size(0))]);
        }

        var time = home.Facts.Now - connected.Since;
        return new HomeStrip(HasTries: false, IsIdle: false,
        [
            new(texts["session.time"], texts.Lasts(time > TimeSpan.Zero ? time : TimeSpan.Zero)),
            new(texts["session.down"], language.Size(traffic.Down), language.Speed(home.Facts.Down)),
            new(texts["session.up"], language.Size(traffic.Up), language.Speed(home.Facts.Up)),
        ]);
    }

    /// <summary>What was tried before the connection stood does not matter any more after it is lost.</summary>
    private static ImmutableArray<StripCell> Tries(HomeCase home, Texts texts)
    {
        var tries = home.Now.Attempts.Where(attempt => attempt.Result != AttemptResult.Canceled).ToList();
        tries = tries[Math.Max(0, tries.FindLastIndex(attempt => attempt.Result == AttemptResult.Works))..];

        // It has worked and something else has failed since then.
        if (home.Failure is not null && tries is [{ Result: AttemptResult.Works }]) return [];
        var cells = tries.Select(attempt => new StripCell(BridgeKinds.NameOf(attempt.Way.Transport, texts), ResultOf(attempt, home, texts), IsRunning: IsRunning(attempt, home)));
        return home.State is ConnectionState.Reconnecting { NextTry: { } next }
            ? [.. cells, new StripCell(texts["tries.next"], texts.Language.Clock(next - home.Facts.Now))]
            : [.. cells];
    }

    /// <summary>When everything ends in the middle of a try, nobody says of the try that it has ended too.</summary>
    private static bool IsRunning(Attempt attempt, HomeCase home) => attempt.Result == AttemptResult.Running && home.Way is not null;

    private static string ResultOf(Attempt attempt, HomeCase home, Texts texts)
    {
        var percent = texts.Language.Percent(attempt.Percent);
        if (attempt.Result == AttemptResult.Works) return texts["tries.lost"];
        if (!IsRunning(attempt, home))
        {
            return attempt.Percent == 0 || attempt.Reason?.Code is ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge ? texts["tries.silent"] : texts.Say("tries.stopped", percent);
        }

        // The engine only reports when something happens, and a clock that stands still looks like a program that hangs.
        var time = home.Facts.Now - attempt.StartedAt;
        return texts.Say("home.step", percent, texts.Language.Clock(time > attempt.Elapsed ? time : attempt.Elapsed));
    }
}
