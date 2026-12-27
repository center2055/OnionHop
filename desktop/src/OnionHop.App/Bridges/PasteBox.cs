using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Look;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>Takes whatever people paste. The good lines go into the list, the bad ones stay and are named, so that they can be mended.</summary>
/// <param name="look">For the words.</param>
/// <param name="own">The list as it is now.</param>
/// <param name="add">Gets the good ones.</param>
/// <param name="close">Nothing is left to mend.</param>
internal sealed partial class PasteBox(AppLook look, Func<OwnBridges> own, Action<ImmutableArray<OwnBridge>> add, Action close) : ObservableObject
{
    /// <summary>Nobody reads more, and a pasted letter has many lines that are none.</summary>
    private const int MostProblems = 3;

    private ImmutableArray<OwnBridge> _good = [];
    private ImmutableArray<PastedBridge> _bad = [];
    private int _added;

    public string Text
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? "")) Read();
        }
    }

    = "";

    public string Found { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>One for each of the first bad lines. The last one says what becomes of them.</summary>
    public ImmutableArray<string> Problems { get; private set => SetProperty(ref field, value); } = [];

    public bool HasGood => _good.Length > 0;

    public void Read()
    {
        var lines = OwnBridges.ReadLines(Text).ToLookup(line => line.Problem is null && RowText.UsableLine(line.Bridge) is not null);
        (_good, _bad) = ([.. lines[true].Select(line => line.Bridge)], [.. lines[false]]);
        OnPropertyChanged(nameof(HasGood));
        AddCommand.NotifyCanExecuteChanged();
        Speak();
    }

    [RelayCommand(CanExecute = nameof(HasGood))]
    private void Add()
    {
        _added = _good.Length;
        add(_good);
        Text = string.Join('\n', _bad.Select(line => line.Bridge.Text));
        if (Text.Length == 0) close();
    }

    private void Speak()
    {
        var texts = look.Texts;
        var known = _good.IsEmpty ? 0 : _good.Identities().Intersect(own().All.Identities()).Count();
        Found = this switch
        {
            { HasGood: true } when known > 0 => $"{texts.Count("bridge.found", _good.Length)} {texts.Count("bridge.known", known)}",
            { HasGood: true } => texts.Count("bridge.found", _good.Length),
            _ => _added > 0 && _bad.Length > 0 ? texts.Count("import.bridges", _added) : "",
        };
        var problems = _bad.Take(MostProblems).Select(line => BridgeProblems.Of(line, texts)).ToList();
        if (_bad.Length > MostProblems) problems.Add(texts.Count("bridge.moreBad", _bad.Length - MostProblems));
        if (problems.Count > 0) problems[^1] = $"{problems[^1]} {texts.Count("bridge.stays", _bad.Length)}";
        Problems = [.. problems];
    }
}
