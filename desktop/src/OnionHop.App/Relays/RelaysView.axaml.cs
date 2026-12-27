using System.ComponentModel;
using Avalonia.Controls;
using OnionHop.App.Controls;

namespace OnionHop.App.Relays;

/// <summary>Draws the two lists. With a search the country that is open does not have to be the chosen one, so it is marked here.</summary>
internal sealed partial class RelaysView : UserControl
{
    public RelaysView()
    {
        InitializeComponent();
        CountryList.ContainerPrepared += (_, e) => Mark(e.Container, CountryList.Items[e.Index]);
        DataContextChanged += (_, _) => (DataContext as INotifyPropertyChanged)?.PropertyChanged += OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RelaysViewModel.OpenCountry)) return;
        foreach (var line in CountryList.GetRealizedContainers()) Mark(line, CountryList.ItemFromContainer(line));
    }

    private void Mark(Control line, object? item) =>
        line.Classes.Set("open", item is Choice { Value: string code } && DataContext is RelaysViewModel model && code == (model.OpenCountry ?? model.Country as string));
}
