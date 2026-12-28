using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Look;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>Changes one bridge of the list: its line, also one that could not be used, and its name.</summary>
internal sealed partial class ChangeBox : ObservableObject
{
    private readonly AppLook _look;
    private readonly OwnBridge _bridge;
    private readonly Func<OwnBridges> _own;
    private readonly Action<OwnBridge> _save;
    private OwnBridge? _next;

    /// <param name="look">For the words.</param>
    /// <param name="bridge">As it is now.</param>
    /// <param name="own">The list as it is now.</param>
    /// <param name="save">Gets the bridge that comes in its place.</param>
    public ChangeBox(AppLook look, OwnBridge bridge, Func<OwnBridges> own, Action<OwnBridge> save)
    {
        (_look, _bridge, _own, _save, Line, Name) = (look, bridge, own, save, bridge.Text, bridge.Name);
        Read();
    }

    public string Line
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? "")) Read();
        }
    }

    public string Name { get; set => SetProperty(ref field, value ?? ""); }

    /// <summary>Why it cannot be saved. Nothing: it can.</summary>
    public string Problem { get; private set => SetProperty(ref field, value); } = "";

    public bool CanSave => _next is not null;

    public void Read()
    {
        var lines = OwnBridges.ReadLines(Line);
        Problem = lines switch
        {
            [] => _look.Texts.Say("bridge.badLine", 1),
            [_, _, ..] => _look.Texts.Say("bridge.onlyOne", _look.Texts["button.add"]),
            [var line] when line.Problem is not null || RowText.UsableLine(line.Bridge) is null => BridgeProblems.Of(line, _look.Texts),
            [var line] when line.Bridge.Identity != _bridge.Identity && _own().All.Any(other => other.Identity == line.Bridge.Identity) => _look.Texts["bridge.twice"],
            _ => "",
        };
        _next = Problem.Length == 0 ? lines[0].Bridge : null;
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => _save(_next! with { Name = Name.Trim() });
}
