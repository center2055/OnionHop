using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OnionHop.Core;
using OnionHop.Core.Runtime;

namespace OnionHop.App.Start;

/// <summary>Files that the user chooses in the window of the system. The tests have some that lie nowhere.</summary>
internal interface ITextFiles
{
    /// <param name="ending">Files with this one are shown first: .txt or .json.</param>
    /// <returns>Null: the user has chosen none.</returns>
    /// <exception cref="IOException">It cannot be read, or it is no text that anybody would want here.</exception>
    Task<string?> ReadAsync(string ending);

    /// <param name="name">That the window of the system suggests, with its ending.</param>
    /// <param name="text">What to write.</param>
    /// <returns>False: the user has changed their mind.</returns>
    /// <exception cref="IOException">It cannot be written.</exception>
    Task<bool> WriteAsync(string name, string text);

    /// <summary>Only asks which one. Nothing is read.</summary>
    /// <returns>The path of the file of a program. Null: the user has chosen none.</returns>
    Task<string?> ChooseProgramAsync();
}

/// <summary>Asks with the window of the system.</summary>
internal sealed class WindowFiles(TopLevel window) : ITextFiles
{
    /// <summary>Far more than any list. A film that was chosen by mistake must not fill the memory.</summary>
    public const int MostLetters = 8_000_000;

    /// <summary>Without one, Linux shows the name of the program file. The other systems have good words of their own.</summary>
    internal static string? TitleOn(SystemKind system) => system == SystemKind.Linux ? Contracts.ProductName : null;

    public async Task<string?> ReadAsync(string ending)
    {
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = TitleOn(Systems.Current), FileTypeFilter = [TypeOf(ending), FilePickerFileTypes.All] });
        if (chosen is not [var file, ..]) return null;
        using (file)
        {
            return await OrIoException(async () =>
            {
                await using var stream = await file.OpenReadAsync();
                return await ReadAsync(stream);
            });
        }
    }

    public async Task<bool> WriteAsync(string name, string text)
    {
        var ending = Path.GetExtension(name);
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = TitleOn(Systems.Current), SuggestedFileName = name, DefaultExtension = ending, FileTypeChoices = [TypeOf(ending)] });
        if (file is null) return false;
        using (file)
        {
            return await OrIoException(async () =>
            {
                await using var stream = await file.OpenWriteAsync();
                await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
                return true;
            });
        }
    }

    public async Task<string?> ChooseProgramAsync()
    {
        // Linux knows a program by the rights of its file and not by an ending.
        FilePickerFileType[] types = OperatingSystem.IsWindows() ? [new("EXE") { Patterns = ["*.exe"] }] : [];
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = TitleOn(Systems.Current), FileTypeFilter = types });
        if (chosen is not [var file, ..]) return null;
        using (file) return file.TryGetLocalPath();
    }

    internal static async Task<string> ReadAsync(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var letters = new char[MostLetters + 1];
        var count = await reader.ReadBlockAsync(letters);
        return count <= MostLetters ? new string(letters, 0, count) : throw new IOException("The file is too large");
    }

    private static FilePickerFileType TypeOf(string ending) => ending == ".json" ? FilePickerFileTypes.Json : FilePickerFileTypes.TextPlain;

    private static async Task<T> OrIoException<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException("The system does not allow it", error);
        }
    }
}
