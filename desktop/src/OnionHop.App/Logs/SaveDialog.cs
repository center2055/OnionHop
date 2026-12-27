using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace OnionHop.App.Logs;

/// <summary>Asks with the dialog of the system where a text shall go, and writes it there.</summary>
internal static class SaveDialog
{
    /// <param name="window">Above it the dialog opens.</param>
    /// <param name="name">What the file is called if the user does not say otherwise.</param>
    /// <param name="text">All of the file.</param>
    /// <param name="log">Gets why it did not work.</param>
    public static async Task<SaveResult> SaveAsync(TopLevel window, string name, string text, Action<string> log)
    {
        using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, DefaultExtension = "txt" });
        if (file is null) return SaveResult.Canceled;
        try
        {
            await using var writer = new StreamWriter(await file.OpenWriteAsync());
            await writer.WriteAsync(text);
            return SaveResult.Saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log($"The log could not be saved: {error.Message}");
            return SaveResult.Failed;
        }
    }
}
