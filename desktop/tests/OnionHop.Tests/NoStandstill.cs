using System.Collections.Concurrent;
using System.Reflection;
using OnionHop.Tests;
using Xunit.v3;

[assembly: NoStandstill]

namespace OnionHop.Tests;

/// <summary>
/// The last help, for a wait without <see cref="Patience"/>. Such a test held the whole suite for hours without a word. Now
/// it is canceled, and then its error names the line where it waited. If it does not even hear that, the suite ends and
/// names the test.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class NoStandstillAttribute : BeforeAfterTestAttribute
{
    /// <summary>Several waits of a test can come one after the other.</summary>
    private static readonly TimeSpan UntilCanceled = TimeSpan.FromMinutes(2), UntilTheEnd = TimeSpan.FromMinutes(3);

    private readonly ConcurrentDictionary<string, Timer[]> _limits = new();

    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        // Those with real programs take many minutes. They run on GitHub, where the step has a limit.
        if (methodUnderTest.DeclaringType!.Name.StartsWith("Real", StringComparison.Ordinal)) return;
        var running = TestContext.Current;
        _limits[test.UniqueID] =
        [
            new Timer(_ => running.CancelCurrentTest(), null, UntilCanceled, Timeout.InfiniteTimeSpan),
            new Timer(_ => End(test.TestDisplayName), null, UntilTheEnd, Timeout.InfiniteTimeSpan),
        ];
    }

    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (!_limits.TryRemove(test.UniqueID, out var limits)) return;
        foreach (var limit in limits) limit.Dispose();
    }

    private static void End(string test)
    {
        Console.Out.WriteLine($"    {test} [FAIL]");
        Console.Out.WriteLine($"      It has stood still for {UntilTheEnd.TotalMinutes} minutes and hears no cancel, so the whole suite ends here.");
        Console.Out.Flush();
        Environment.Exit(1);
    }
}
