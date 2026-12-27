using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>What the page does with files: take over from OnionHop 3, save, load and delete. Each asks first, on a sheet.</summary>
internal sealed partial class SettingsFiles : ObservableObject, ISheetPage
{
    private const string NameOfFile = "onionhop-settings.json";

    private readonly AppLook _look;
    private readonly SettingsParts _parts;
    private readonly Func<SettingsFacts> _facts;
    private readonly Action<Func<AppSettings, AppSettings>> _change;

    /// <summary>How the sheet is made, so that it can be made again in another language.</summary>
    private Func<Texts, HomeSheet>? _sheetOf;
    private AppSettings? _read;

    /// <summary>After that OnionHop cannot go on, whatever is pressed.</summary>
    private bool _isDeleted;

    /// <param name="look">For the words.</param>
    /// <param name="parts">This computer.</param>
    /// <param name="facts">What the page knows now.</param>
    /// <param name="change">Changes many settings at once, so that it can be undone.</param>
    public SettingsFiles(AppLook look, SettingsParts parts, Func<SettingsFacts> facts, Action<Func<AppSettings, AppSettings>> change) =>
        (_look, _parts, _facts, _change) = (look, parts, facts, change);

    public HomeSheet? Sheet { get; private set => SetProperty(ref field, value); }

    /// <summary>What a row leads to.</summary>
    public Task OpenAsync(RowId row)
    {
        switch (row)
        {
            case RowId.OwnBridges: _parts.Open(PageKind.Bridges); break;
            case RowId.ImportAgain: Show(SettingsSheets.TakeOver); break;
            case RowId.SaveFile: Show(SettingsSheets.Save); break;
            case RowId.LoadFile: return LoadAsync();
            case RowId.DeleteAll: Show(SettingsSheets.Delete); break;
            default: throw new ArgumentOutOfRangeException(nameof(row), row, "A row that leads nowhere.");
        }

        return Task.CompletedTask;
    }

    /// <summary>In another language, or not at all.</summary>
    public void Speak() => Sheet = _sheetOf?.Invoke(_look.Texts);

    [RelayCommand]
    public void CloseSheet()
    {
        if (_isDeleted) _parts.Leave();
        else Show(null);
    }

    [RelayCommand]
    private Task CopyAsync(string text) => _parts.Copy(text);

    [RelayCommand]
    private Task DoAsync(HomeButton button) => button.Action switch
    {
        HomeAction.TakeOverAgain => TakeOverAsync(),
        HomeAction.SaveSettings => SaveAsync(),
        HomeAction.UseFile => UseFile(),
        HomeAction.DeleteStored => DeleteAsync(),
        _ => CloseNow(),
    };

    private async Task TakeOverAsync()
    {
        var report = await _parts.ImportAgain();
        Show(report is null ? texts => SettingsSheets.Say(texts["settings.importAgain"], texts["settings.importNothing"], texts) : texts => HomeSheet.Import(report, texts));
    }

    private async Task SaveAsync()
    {
        if (await _parts.SaveFile(NameOfFile, SettingsCopy.Write(_parts.Settings, _parts.Facts.System)) is not { } isSaved) return;
        Show(texts => SettingsSheets.Say(texts["settings.saveFile"], texts[isSaved ? "settings.saved" : "settings.notSaved"], texts));
    }

    private async Task LoadAsync()
    {
        if (await _parts.OpenFile() is not { } text) return;
        var file = SettingsCopy.Read(text, _parts.Facts.System);
        var ours = _parts.Settings;
        _read = file?.Settings;
        Show(texts => SettingsSheets.Load(file, ours, _facts(), texts));
    }

    private Task UseFile()
    {
        if (_read is { } file) _change(now => SettingsCopy.Take(now, file));
        return CloseNow();
    }

    private async Task DeleteAsync()
    {
        var left = await _parts.DeleteStored();
        _isDeleted = true;
        if (left.IsEmpty) _parts.Leave();
        else Show(texts => SettingsSheets.Left(left, texts));
    }

    private Task CloseNow()
    {
        CloseSheet();
        return Task.CompletedTask;
    }

    private void Show(Func<Texts, HomeSheet>? sheet)
    {
        _sheetOf = sheet;
        Speak();
    }
}
