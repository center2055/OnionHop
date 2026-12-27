using CommunityToolkit.Mvvm.ComponentModel;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>
/// One line of the list. It stays the same object as long as its bridge is in the list, so what is chosen stays chosen. Its
/// words are only made when somebody looks at it, because a list can have thousands of lines.
/// </summary>
internal sealed class BridgeRow(OwnBridge bridge, Func<OwnBridge, RowUi> look) : ObservableObject
{
    private RowUi? _ui;

    public OwnBridge Bridge
    {
        get;
        set
        {
            field = value;
            Refresh();
        }
    }

    = bridge;

    public RowUi Ui => _ui ??= look(Bridge);

    public void Refresh()
    {
        _ui = null;
        OnPropertyChanged(nameof(Ui));
    }
}
