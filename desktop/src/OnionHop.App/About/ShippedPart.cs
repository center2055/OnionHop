using System.Collections.Immutable;

namespace OnionHop.App.About;

/// <summary>Something that comes with OnionHop, most of it made by others, and under which licence.</summary>
/// <param name="Name">As its makers write it.</param>
/// <param name="Version">Null: it is a part of the app and has the version that the app was built with.</param>
/// <param name="Licence">In one line.</param>
internal sealed record ShippedPart(string Name, string? Version, string Licence)
{
    /// <summary>The names of its texts inside the app.</summary>
    public ImmutableArray<string> Inside { get; init; } = [];

    /// <summary>Its text in the folder of the program. Null: there is none.</summary>
    public string? File { get; init; }

    /// <summary>Where the text can be read if it is not on this computer.</summary>
    public Uri? Website { get; init; }

    public string Title => Version is null ? Name : $"{Name} {Version}";

    /// <summary>Null: only the website has it. Whoever builds OnionHop alone does not have the files of the programs.</summary>
    /// <param name="programFolder">Where OnionHop lies.</param>
    public string? ReadText(string programFolder)
    {
        if (!Inside.IsEmpty) return string.Join("\n\n", Inside.Select(Read));
        if (File is null) return null;
        try
        {
            return System.IO.File.ReadAllText(Path.Combine(programFolder, File));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Read(string name)
    {
        using var stream = typeof(ShippedPart).Assembly.GetManifestResourceStream($"licences/{name}") ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd();
    }
}
