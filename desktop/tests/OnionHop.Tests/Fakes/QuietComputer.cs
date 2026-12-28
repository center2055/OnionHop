using OnionHop.Core.Computer;

namespace OnionHop.Tests.Fakes;

/// <summary>A computer on which nothing else runs and nothing changes by itself.</summary>
internal static class QuietComputer
{
    /// <param name="package">The programs as they come with OnionHop.</param>
    /// <param name="programs">Where they are put.</param>
    /// <param name="log">Gets every line.</param>
    public static ComputerParts Of(string package, string programs, Action<string> log) => new(
        package, programs, new FakeSystemProxy(new CallLog()), new FakeNetwork(), IsListening: _ => false, IsOldVersionOpen: () => false, Languages: [],
        OwnProgram: Path.GetFullPath("OnionHop"), RealPath: path => path, CanBlock: () => true, TieToUs: null, TimeProvider.System, log);
}
