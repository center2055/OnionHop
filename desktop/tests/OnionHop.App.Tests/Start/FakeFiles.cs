using OnionHop.App.Start;

namespace OnionHop.App.Tests.Start;

/// <summary>The file that somebody would choose lies only in memory.</summary>
internal sealed class FakeFiles : ITextFiles
{
    /// <summary>What is in the file. Null: they close the window of the system.</summary>
    public string? Text { get; set; }

    /// <summary>The disk does not let us.</summary>
    public bool IsBroken { get; set; }

    public string? Written { get; private set; }

    public Task<string?> ReadAsync() => IsBroken ? Task.FromException<string?>(new IOException("The letter of Jane 192.0.2.7.txt cannot be used")) : Task.FromResult(Text);

    public Task WriteAsync(string name, string text)
    {
        if (IsBroken) return Task.FromException(new IOException("The letter of Jane 192.0.2.7.txt cannot be used"));
        Written = text;
        return Task.CompletedTask;
    }
}
