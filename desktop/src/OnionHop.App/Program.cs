using OnionHop.App.Start;
using OnionHop.Core;
using OnionHop.Platform;

namespace OnionHop.App;

internal static class Program
{
    /// <summary>The other OnionHop may first have to undo its connection.</summary>
    private static readonly TimeSpan PatienceWithOther = TimeSpan.FromSeconds(30);

    [STAThread]
    public static int Main(string[] args)
    {
        // Must stay the first line, before anything of Avalonia is touched. Otherwise the old logon task opens a
        // window with administrator rights.
        if (OldHelperCall.IsOne(args))
        {
            return Contracts.ExitCodes.Success;
        }

        var order = StartOrders.Of(args);

        // Whoever calls these must hear that nothing was undone, because V4 cannot do it yet.
        if (order is StartOrder.DisableTorOnlyMode or StartOrder.RemoveLeftovers) return Contracts.ExitCodes.Failure;

        using var instance = SingleInstance.OfThisUser();
        if (order == StartOrder.ShutdownExisting)
        {
            return instance.ShutDownOther(PatienceWithOther) == Entry.NoAnswer ? Contracts.ExitCodes.Failure : Contracts.ExitCodes.Success;
        }

        FrontWindow.LetAnotherProgramHaveIt();
        var isInTray = order == StartOrder.OpenInTray;

        // If the other one hangs, a second window is better than none.
        return instance.Open(isInTray) == Entry.Done ? Contracts.ExitCodes.Success : AppStart.Run(instance, isInTray);
    }
}
