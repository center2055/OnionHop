using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace OnionHop.App.Start;

/// <summary>Files with text that the user chooses in the window of the system. The tests have some that lie nowhere.</summary>
internal interface ITextFiles
{
    /// <returns>Null: the user has chosen none.</returns>
    /// <exception cref="IOException">It cannot be read, or it is no text that anybody would want here.</exception>
    Task<string?> ReadAsync();

    /// <param name="name">That the window of the system suggests.</param>
    /// <param name="text">What to write.</param>
    /// <exception cref="IOException">It cannot be written.</exception>
    Task WriteAsync(string name, string text);
}

/// <summary>Asks with the window of the system.</summary>
internal sealed class WindowFiles(TopLevel window) : ITextFiles
{
    /// <summary>Far more than any list. A film that was chosen by mistake must not fill the memory.</summary>
    public const int MostLetters = 8_000_000;

    public async Task<string?> ReadAsync()
    {
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [FilePickerFileTypes.TextPlain, FilePickerFileTypes.All] });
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

    public async Task WriteAsync(string name, string text)
    {
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, DefaultExtension = "txt", FileTypeChoices = [FilePickerFileTypes.TextPlain] });
        if (file is null) return;
        using (file)
        {
            await OrIoException(async () =>
            {
                await using var stream = await file.OpenWriteAsync();
                await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
                return true;
            });
        }
    }

    internal static async Task<string> ReadAsync(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var letters = new char[MostLetters + 1];
        var count = await reader.ReadBlockAsync(letters);
        return count <= MostLetters ? new string(letters, 0, count) : throw new IOException("The file is too large");
    }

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
