using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Settings;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;

namespace OnionHop.App.Tests.Settings;

/// <summary>Finds the rows of the open page and does with them what a person does.</summary>
internal static class Rows
{
    public static IEnumerable<RowModel> Of(AppBench bench) => bench.Settings.Groups.SelectMany(group => group.Rows);

    public static RowModel Get(AppBench bench, RowId id) => Of(bench).First(row => row.Row.Id == id);

    /// <summary>The control of a row that can be seen.</summary>
    public static T Control<T>(AppBench bench, RowId id) where T : Control
    {
        bench.Settle();
        return bench.Window.GetVisualDescendants().OfType<T>().Single(control => control.DataContext == Get(bench, id) && control.IsEffectivelyVisible);
    }

    public static EntryBox Type(AppBench bench, RowId id, string text)
    {
        var field = Control<EntryBox>(bench, id);
        field.Focus();
        field.Text = text;
        Stage.Press(bench.Window, PhysicalKey.Enter);
        bench.Settle();
        return field;
    }
}
