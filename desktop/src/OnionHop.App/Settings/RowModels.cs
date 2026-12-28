using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OnionHop.App.Settings;

/// <summary>What a row can ask the page for.</summary>
/// <param name="Write">Something was chosen or typed.</param>
/// <param name="Reset">Back to the default.</param>
/// <param name="Undo">Takes back that it was set back.</param>
/// <param name="Open">What a row without a value leads to.</param>
/// <param name="Copy">Puts a text on the clipboard.</param>
internal sealed record RowWork(Action<RowModel, string> Write, Action<RowModel> Reset, Action<RowModel> Undo, Func<RowId, Task> Open, Func<string, Task<bool>> Copy);

/// <summary>
/// A row on the screen. It stays the same object as long as the app runs, so nobody loses the place of the keyboard or a text
/// that is typed only in part.
/// </summary>
internal abstract partial class RowModel(SettingsRow row, RowUi ui, RowWork work) : ObservableObject
{
    public SettingsRow Row { get; } = row;

    public bool IsSub => Row.Under is not null;

    public RowUi Ui
    {
        get;
        set
        {
            // Every list of choices is a new one, and most of the time it says the same.
            if (field.Choices.SequenceEqual(value.Choices)) value = value with { Choices = field.Choices };
            if (field.Addresses.SequenceEqual(value.Addresses)) value = value with { Addresses = field.Addresses };
            if (SetProperty(ref field, value)) OnUiChanged();
        }
    } = ui;

    /// <summary>In the part of the page that is open, or a hit of the search.</summary>
    public bool IsShown { get; set => SetProperty(ref field, value); }

    /// <summary>It was just set back.</summary>
    public bool CanUndo
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(CanTurn));
        }
    }

    public bool IsChanged => Ui.BackTo is not null;

    public bool CanTurn => IsChanged || CanUndo;

    protected RowWork Work { get; } = work;

    public static RowModel Of(SettingsRow row, RowUi ui, RowWork work) => row.Kind switch
    {
        RowKind.Switch => new SwitchRow(row, ui, work),
        RowKind.List => new ListRow(row, ui, work),
        RowKind.Segments => new SegmentsRow(row, ui, work),
        RowKind.Field or RowKind.Password => new FieldRow(row, ui, work),
        RowKind.Link => new LinkRowModel(row, ui, work),
        _ => new AddressesRow(row, ui, work),
    };

    /// <summary>What a control is bound to has another value now.</summary>
    protected virtual void OnValueChanged() { }

    /// <summary>Back to the default and back again. One button does both, so the keyboard stays where it is.</summary>
    [RelayCommand]
    private void Turn()
    {
        if (CanUndo) Work.Undo(this);
        else Work.Reset(this);
    }

    private void OnUiChanged()
    {
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(CanTurn));
        OnValueChanged();
    }
}

internal sealed class SwitchRow(SettingsRow row, RowUi ui, RowWork work) : RowModel(row, ui, work)
{
    public bool IsOn
    {
        get => Ui.Value == RowValues.On;
        set => Work.Write(this, value ? RowValues.On : RowValues.Off);
    }

    protected override void OnValueChanged() => OnPropertyChanged(nameof(IsOn));
}

/// <summary>One of several lines.</summary>
internal class ListRow(SettingsRow row, RowUi ui, RowWork work) : RowModel(row, ui, work)
{
    public object? Chosen
    {
        get => Ui.Value;
        set
        {
            if (value is string text && text != Ui.Value) Work.Write(this, text);
        }
    }

    protected override void OnValueChanged() => OnPropertyChanged(nameof(Chosen));
}

/// <summary>Two or three short words beside each other.</summary>
internal sealed class SegmentsRow(SettingsRow row, RowUi ui, RowWork work) : ListRow(row, ui, work);

internal sealed partial class FieldRow(SettingsRow row, RowUi ui, RowWork work) : RowModel(row, ui, work)
{
    /// <summary>What was typed and is not allowed. It counts until something else is typed.</summary>
    public Refusal? Refused { get; set; }

    public char Mask => Row.Kind == RowKind.Password ? '*' : default;

    [RelayCommand]
    private void Enter(string typed) => Work.Write(this, typed);
}

internal sealed partial class LinkRowModel(SettingsRow row, RowUi ui, RowWork work) : RowModel(row, ui, work)
{
    [RelayCommand]
    private Task OpenAsync() => Work.Open(Row.Id);
}

internal sealed partial class AddressesRow(SettingsRow row, RowUi ui, RowWork work) : RowModel(row, ui, work)
{
    [RelayCommand]
    private Task<bool> CopyAsync(string text) => Work.Copy(text);
}

/// <summary>A card with its heading.</summary>
internal sealed class GroupModel(SettingsGroup group, ImmutableArray<RowModel> rows) : ObservableObject
{
    public SettingsGroup Group { get; } = group;

    public ImmutableArray<RowModel> Rows { get; } = rows;

    public string Title { get; set => SetProperty(ref field, value); } = "";

    public bool IsShown { get; set => SetProperty(ref field, value); }
}
