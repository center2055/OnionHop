using OnionHop.Core;

namespace OnionHop.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Must stay the first line, before anything of Avalonia is touched. Otherwise the old logon task opens a
        // window with administrator rights.
        if (OldHelperCall.IsOne(args))
        {
            return Contracts.ExitCodes.Success;
        }

        // There is no window in this version yet, so a normal start is a failed start.
        return Contracts.ExitCodes.Failure;
    }
}
