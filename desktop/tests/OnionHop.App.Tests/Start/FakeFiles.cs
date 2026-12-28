using OnionHop.App.Start;

namespace OnionHop.App.Tests.Start;

/// <summary>The file that somebody would choose lies only in memory.</summary>
internal sealed class FakeFiles : ITextFiles
{
    /// <summary>What is in the file that the user chooses. Null: they close the window of the system.</summary>
    public string? Text { get; set; }

    /// <summary>The user closes the window that asks for a place.</summary>
    public bool HasNoPlace { get; set; }

    /// <summary>The disk does not let us.</summary>
    public bool IsBroken { get; set; }

    /// <summary>What the window of the system suggested for the last file.</summary>
    public string? Name { get; private set; }

    public string? Written { get; private set; }

    /// <summary>The path of the program that the user chooses. Null: they close the window of the system.</summary>
    public string? Program { get; set; }

    public Task<string?> ReadAsync(string ending) => IsBroken ? Task.FromException<string?>(Broken()) : Task.FromResult(Text);

    public Task<bool> WriteAsync(string name, string text)
    {
        if (HasNoPlace) return Task.FromResult(false);
        if (IsBroken) return Task.FromException<bool>(Broken());
        (Name, Written) = (name, text);
        return Task.FromResult(true);
    }

    public Task<string?> ChooseProgramAsync() => Task.FromResult(Program);

    private static IOException Broken() => new("The letter of Jane 192.0.2.7.txt cannot be used");
}
