namespace OnionHop.Cli;

/// <summary>
/// Where the words go. What somebody asked for goes to the output and everything else to the errors, so a script can read
/// the first. No colours and nothing that moves: it all ends in log files (#89).
/// </summary>
/// <param name="input">Commands, one in each line.</param>
/// <param name="output">For results.</param>
/// <param name="errors">For warnings, mistakes and the log.</param>
/// <param name="hasPerson">Somebody types here, so a sign says when it is their turn.</param>
internal sealed class Terminal(TextReader input, TextWriter output, TextWriter errors, bool hasPerson)
{
    public bool HasPerson { get; } = hasPerson;

    public static Terminal OfThisProcess() => new(Console.In, Console.Out, Console.Error, hasPerson: !Console.IsInputRedirected && !Console.IsOutputRedirected);

    public void Say(string line) => Write(output, line + Environment.NewLine);

    public void Warn(string line) => Write(errors, line + Environment.NewLine);

    /// <summary>Null: there will be no more commands.</summary>
    /// <exception cref="OperationCanceledException">Somebody wants the program to end. The reading itself cannot be cancelled.</exception>
    public async Task<string?> AskAsync(string sign, CancellationToken stop)
    {
        if (HasPerson) Write(output, sign);
        try
        {
            return await Task.Run(input.ReadLine, CancellationToken.None).WaitAsync(stop);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The window can be closed or the disk of a log file full. The connection has to be ended properly all the same.</summary>
    private static void Write(TextWriter writer, string text)
    {
        try
        {
            writer.Write(text);
            writer.Flush();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            // Nobody reads it.
        }
    }
}
