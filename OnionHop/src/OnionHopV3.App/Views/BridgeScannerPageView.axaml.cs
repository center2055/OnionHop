using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using OnionHopV3.App.Services;
using OnionHopV3.App.ViewModels;
using OnionHopV3.Core.Services;

namespace OnionHopV3.App.Views;

public partial class BridgeScannerPageView : UserControl
{
    // The results list never gets less than this; on a shorter window the page scrolls instead.
    private const double MinResultsHeight = 260;

    public BridgeScannerPageView()
    {
        InitializeComponent();
        // A resize, the settings wrapping onto another row, a tab switch or the custom-bridges box
        // appearing all change how much height the results list has left.
        LayoutUpdated += (_, _) => UpdateContentHeight();
    }

    /// <summary>
    /// Makes the page content at least as tall as the window, so on a tall window the results list
    /// fills the rest as before, and never shorter than the visible tab's settings plus
    /// <see cref="MinResultsHeight"/>, so on a short one the page scrolls to a usable list instead of
    /// squeezing it to nothing.
    /// </summary>
    private void UpdateContentHeight()
    {
        var viewport = PageScroll.Viewport.Height;
        var tab = new[] { BridgeTab, SniTab, SavedTab }.FirstOrDefault(grid => grid.IsVisible);
        if (viewport <= 0 || tab == null)
        {
            return;
        }

        // Everything above the results panel, which is the tab's last row.
        var resultsRow = tab.RowDefinitions.Count - 1;
        var above = tab.Children
            .Where(child => child.IsVisible && Grid.GetRow(child) < resultsRow)
            .GroupBy(Grid.GetRow)
            .Sum(row => row.Max(child => child.DesiredSize.Height));
        var needed = TabStrip.DesiredSize.Height + PageContent.RowSpacing
                     + above + tab.RowSpacing * resultsRow
                     + MinResultsHeight;

        var height = Math.Max(viewport, needed);
        if (double.IsNaN(PageContent.Height) || Math.Abs(PageContent.Height - height) > 0.5)
        {
            PageContent.Height = height;
        }
    }

    private BridgeScannerPageViewModel? ViewModel => DataContext as BridgeScannerPageViewModel;

    // Persist an edited label when the row's label TextBox loses focus (saved-library subtab, v3.6).
    private void OnSavedLabelLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is SavedBridgeRow row)
        {
            ViewModel?.Saved.CommitLabel(row);
        }
    }

    // Copy a saved row's bridge/SNI line to the clipboard so it can be pasted straight into the
    // bridge or SNI scanner and rescanned, without having to apply it first (tester request).
    private async void OnCopySavedRowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not SavedBridgeRow row || ViewModel == null)
        {
            return;
        }

        await ClipboardHelper.SetTextAsync(this, row.Line, ViewModel.Saved.ClipboardProtectionEnabled);
        ViewModel.Saved.NotifyCopied();
    }

    /// <summary>
    /// Copy every saved line at once. Copying a library of dozens of bridges one row at a time is
    /// the case the per-row button handles badly, and it is the case people actually hit.
    /// </summary>
    private async void OnCopyAllSavedClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (ViewModel == null)
        {
            return;
        }

        var text = ViewModel.Saved.GetAllLinesText();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        await ClipboardHelper.SetTextAsync(this, text, ViewModel.Saved.ClipboardProtectionEnabled);
        ViewModel.Saved.NotifyCopiedAll();
    }

    // The two answers in the question that Clear all opens.
    private void OnClearSavedClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ClearSavedButton.Flyout?.Hide();
        ViewModel?.Saved.ClearCommand.Execute(null);
    }

    private void OnKeepSavedClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ClearSavedButton.Flyout?.Hide();

    // Import bridge lines from a file into the bridge scanner's input (BridgeHop parity).
    private async void OnImportBridgeFileClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var text = await PickAndReadTextFileAsync("Import bridge list");
        if (text != null)
        {
            ViewModel?.LoadBridgesFromText(text);
        }
    }

    // Import candidate domains from a file into the SNI scanner's input.
    private async void OnImportSniFileClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var text = await PickAndReadTextFileAsync("Import domains");
        if (text != null && ViewModel != null)
        {
            ViewModel.Sni.DomainList = text;
            ViewModel.Sni.UseCustomDomains = true;
        }
    }

    // Save the working SNI hosts to a .txt file, mirroring the bridge scanner's Export Working.
    private async void OnExportSniWorkingClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var text = ViewModel?.Sni.WorkingSniText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        await SaveTextFileAsync("Export working SNI hosts", $"onionhop-working-sni-{DateTime.Now:yyyyMMdd-HHmmss}.txt", text);
    }

    private async System.Threading.Tasks.Task SaveTextFileAsync(string title, string suggestedName, string text)
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider == null)
        {
            return;
        }

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "txt",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Text file")
                {
                    Patterns = new[] { "*.txt" },
                    MimeTypes = new[] { "text/plain" },
                    AppleUniformTypeIdentifiers = new[] { "public.plain-text" }
                },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } }
            }
        });

        if (file == null)
        {
            return;
        }

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, Encoding.UTF8);
            await writer.WriteAsync(text);
        }
        catch (Exception ex)
        {
            StartupLogger.Write("SNI export failed.", ex);
        }
    }

    private async System.Threading.Tasks.Task<string?> PickAndReadTextFileAsync(string title)
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider == null)
        {
            return null;
        }

        try
        {
            var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Text file") { Patterns = new[] { "*.txt", "*.csv" } },
                    new FilePickerFileType("All files") { Patterns = new[] { "*" } }
                }
            });

            var file = files.Count > 0 ? files[0] : null;
            if (file == null)
            {
                return null;
            }

            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }
        catch (Exception ex)
        {
            // An async-void caller must never throw to the dispatcher; a failed import is logged.
            StartupLogger.Write("Import file failed.", ex);
            return null;
        }
    }

    private async void OnExportWorkingClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var viewModel = ViewModel;
        if (viewModel == null || !viewModel.HasWorkingBridges)
        {
            return;
        }

        var text = viewModel.WorkingBridgeText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        var storageProvider = topLevel?.StorageProvider;
        if (storageProvider == null)
        {
            return;
        }

        var file = await storageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export working bridges",
            SuggestedFileName = $"onionhop-working-bridges-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            DefaultExtension = "txt",
            // Without an explicit text file type the OS Save dialog defaults to "All files" and does
            // not append .txt, so the export landed as an extension-less / unknown file type. Offering
            // a Text file type (and a catch-all) makes the picker save a proper .txt document.
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Text file")
                {
                    Patterns = new[] { "*.txt" },
                    MimeTypes = new[] { "text/plain" },
                    AppleUniformTypeIdentifiers = new[] { "public.plain-text" }
                },
                new FilePickerFileType("All files")
                {
                    Patterns = new[] { "*" }
                }
            }
        });

        if (file == null)
        {
            return;
        }

        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, Encoding.UTF8);
            await writer.WriteAsync(text);
        }
        catch (Exception ex)
        {
            // Never let an async-void export failure crash the app; log and move on.
            StartupLogger.Write("Bridge export failed.", ex);
        }
    }
}
