namespace OnionHop.Core.Computer;

/// <summary>
/// Microsoft Edge WebView2 loads the pages of other programs, such as WhatsApp, Outlook and Teams. It is a program of its own
/// that goes on the network for them, so what is set for WhatsApp says nothing about it.
/// </summary>
public static class WebView
{
    private const string File = "msedgewebview2.exe";

    /// <summary>Each program that uses it, with the file of the WebView2 that it has started.</summary>
    /// <param name="running">The numbers and the files of what runs.</param>
    /// <param name="parentOf">Who has started this one. Null: nobody knows.</param>
    public static IReadOnlyDictionary<string, string> FindUsers(IReadOnlyDictionary<int, string> running, Func<int, int?> parentOf)
    {
        var users = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, file) in running.Where(program => Is(program.Value)))
        {
            // It starts more of itself, one of them for the network.
            if (parentOf(id) is { } parent && running.TryGetValue(parent, out var user) && !Is(user)) users[user] = file;
        }

        return users;
    }

    private static bool Is(string file) => AppPlace.LastOf(file).Equals(File, StringComparison.OrdinalIgnoreCase);
}
