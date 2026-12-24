namespace FakeTor.Configuration;

/// <summary>One ClientTransportPlugin line. Command is empty if the transport runs already and only its address is named.</summary>
internal sealed record TransportLine(IReadOnlyList<string> Names, IReadOnlyList<string> Command)
{
    public static bool IsName(string word) =>
        !char.IsAsciiDigit(word[0]) && word.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public static TransportLine Read(string line, Action<string> warn)
    {
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3)
            throw Refused("Too few arguments on ClientTransportPlugin line.", warn);
        string[] names = words[0].Split(',');
        if (names.FirstOrDefault(name => name.Length == 0 || !IsName(name)) is { } broken)
            throw Refused($"Transport name is not a C identifier ({broken}).", warn);
        return words[1].ToLowerInvariant() switch
        {
            // Tor cuts the line at every space and knows no quotes here, so a path with a space can not work.
            "exec" => new(names, words[2..]),
            "socks4" or "socks5" => new(names, []),
            _ => throw Refused($"Strange ClientTransportPlugin type '{words[1]}'", warn),
        };
    }

    private static RefusedException Refused(string reason, Action<string> warn)
    {
        warn(reason);
        return new(Refusal.BadValue, "Invalid client transport line. See logs for details.");
    }
}
