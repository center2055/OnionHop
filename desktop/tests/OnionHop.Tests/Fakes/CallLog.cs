namespace OnionHop.Tests.Fakes;

/// <summary>What was called on all fakes of a test, in order.</summary>
internal sealed class CallLog
{
    private readonly Lock _lock = new();
    private readonly List<string> _calls = [];

    public string[] All
    {
        get
        {
            lock (_lock) return [.. _calls];
        }
    }

    public void Add(string call)
    {
        lock (_lock) _calls.Add(call);
    }
}
