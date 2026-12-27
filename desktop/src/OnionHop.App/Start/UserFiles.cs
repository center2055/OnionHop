using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace OnionHop.App.Start;

/// <summary>Files for which the user names a place, in the window that the system has for it.</summary>
internal static class UserFiles
{
    /// <summary>Settings have a few thousand letters. Whoever takes a film by mistake must not wait for it.</summary>
    private const int MostBytes = 1_000_000;

    private static readonly FilePickerFileType Json = new("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"], AppleUniformTypeIdentifiers = ["public.json"] };

    /// <summary>Null: the user has changed their mind. False: the file could not be written.</summary>
    /// <param name="window">Over which it opens.</param>
    /// <param name="name">To begin with.</param>
    /// <param name="text">What to write.</param>
    public static async Task<bool?> SaveAsync(TopLevel window, string name, string text)
    {
        using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, DefaultExtension = "json", FileTypeChoices = [Json] });
        if (file is null) return null;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Null: the user has changed their mind. A file that cannot be read is as good as an empty one.</summary>
    public static async Task<string?> OpenAsync(TopLevel window)
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [Json, FilePickerFileTypes.All] });
        if (files.Count == 0) return null;
        using var file = files[0];
        try
        {
            await using var stream = await file.OpenReadAsync();
            var bytes = new byte[MostBytes];
            var count = await stream.ReadAtLeastAsync(bytes, MostBytes, throwOnEndOfStream: false);
            return Encoding.UTF8.GetString(bytes, 0, count);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
