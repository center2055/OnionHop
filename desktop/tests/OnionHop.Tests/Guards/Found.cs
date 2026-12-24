namespace OnionHop.Tests.Guards;

/// <summary>Names every place in the message. Assert.Empty cuts it after a few words, and then nobody knows where to look.</summary>
internal static class Found
{
    public static void Nothing(IEnumerable<string> places)
    {
        var all = places.ToList();
        Assert.True(all.Count == 0, string.Join('\n', all));
    }
}
