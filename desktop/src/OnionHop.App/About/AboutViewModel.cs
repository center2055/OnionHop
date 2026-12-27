using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.App.Updates;
using OnionHop.Core;
using OnionHop.Core.Connecting;

namespace OnionHop.App.About;

/// <summary>The page About, and what opens on top of it.</summary>
internal sealed partial class AboutViewModel : ObservableObject
{
    private readonly AppLook _look;
    private readonly UpdateWatch _updates;
    private readonly Outside _outside;
    private readonly string _tor = ShippedPrograms.VersionOf("Tor");
    private readonly string _singBox = ShippedPrograms.VersionOf("sing-box");
    private UpdateAnswer? _answer;
    private string? _newest;
    private bool _isAsking;
    private Snapshot _now;

    public AboutViewModel(AppLook look, SnapshotSource source, UpdateWatch updates, Outside outside)
    {
        (_look, _updates, _outside, _now) = (look, updates, outside, source.Current);
        source.Changed += OnStateChanged;
        look.PropertyChanged += OnLookChanged;
    }

    public string VersionText => Texts.Say("about.version", _outside.Version[Contracts.Releases.TagPrefix.Length..]);

    public string InsideText => Texts.Say("about.inside", _tor, _singBox);

    public ImmutableArray<AboutLink> Links => AboutLinks.In(Texts);

    /// <summary>Null: the browser of the user may go to the internet in any way, so nothing is said about it.</summary>
    public string? LinksHint => _now is { State: ConnectionState.Connected, Coverage: Coverage.Browser, SystemProxyOn: true } ? Texts["about.linksThroughTor"] : null;

    /// <summary>Null: nobody has asked yet.</summary>
    public string? UpdateHint => _isAsking ? Texts["about.asking"] : _answer switch
    {
        UpdateAnswer.Newer => Texts.Say("update.out", _newest![Contracts.Releases.TagPrefix.Length..]),
        UpdateAnswer.UpToDate => Texts["about.upToDate"],
        UpdateAnswer.None => Texts["about.noAnswer"],
        UpdateAnswer.WouldBeSeen => Texts["about.wouldBeSeen"],
        UpdateAnswer.ProxyWouldBeSeen => Texts["about.proxyWouldBeSeen"],
        UpdateAnswer.NotNow => Texts["about.notNow"],
        _ => null,
    };

    public string UpdateButton => Texts[_answer switch
    {
        UpdateAnswer.Newer => "about.openPage",
        UpdateAnswer.WouldBeSeen or UpdateAnswer.ProxyWouldBeSeen => "about.checkAnyway",
        _ => "about.check",
    }];

    /// <summary>A <see cref="NewsSheet"/>, a <see cref="LicencesSheet"/> or a <see cref="LicenceSheet"/>. Null: the page itself.</summary>
    public object? Sheet { get; set => SetProperty(ref field, value); }

    private Texts Texts => _look.Texts;

    /// <summary>The user comes back to the page. What the menu says about a new version stands here too.</summary>
    public void Open()
    {
        Sheet = null;
        if (!_isAsking) Tell(_updates.Tag is null ? null : UpdateAnswer.Newer);
    }

    [RelayCommand]
    private void OpenLink(AboutLink link) => _outside.OpenWebsite(link.Website);

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (_answer == UpdateAnswer.Newer)
        {
            _outside.OpenWebsite(ReleaseList.PageOf(_newest!));
            return;
        }

        var mayBeSeen = _answer is UpdateAnswer.WouldBeSeen or UpdateAnswer.ProxyWouldBeSeen;
        _isAsking = true;
        Tell(null);
        var answer = await _updates.AskNowAsync(mayBeSeen);
        _isAsking = false;
        Tell(answer);
    }

    [RelayCommand]
    private void OpenNews() => Sheet = new NewsSheet(
        Texts["about.news"],
        [
            new(Texts["news.anew"], Texts["news.anewText"]),
            new(Texts["news.home"], Texts["news.homeText"]),
            new(Texts["news.tries"], Texts["news.triesText"]),
            new(Texts["news.apps"], Texts["news.appsText"]),
            new(Texts["news.report"], Texts["news.reportText"]),
            new(Texts["news.check"], Texts["news.checkText"]),
        ]);

    [RelayCommand]
    private void OpenLicences() => Sheet = LicencesFor(ShippedPrograms.Here);

    [RelayCommand]
    private void OpenLicence(ShippedPart part)
    {
        if (part.ReadText(_outside.ProgramFolder) is { } text) Sheet = new LicenceSheet(part.Title, part.Licence, [.. text.ReplaceLineEndings("\n").Replace('\f', '\n').Split('\n')]);
        else if (part.Website is { } website) _outside.OpenWebsite(website);
    }

    /// <summary>From a licence back to the list of them.</summary>
    [RelayCommand]
    private void CloseSheet()
    {
        if (Sheet is LicenceSheet) OpenLicences();
        else Sheet = null;
    }

    /// <param name="system">Not every program comes with every system.</param>
    internal LicencesSheet LicencesFor(string system)
    {
        ShippedPart[] parts = [BuiltIn.OnionHop, .. ShippedPrograms.Of(system), .. BuiltIn.Parts];
        return new LicencesSheet(
            Texts["about.licences"],
            Texts["about.licencesText"],
            [.. parts.Select(part => new LicenceRow(part, part.ReadText(_outside.ProgramFolder) is null ? part.Website?.Host : null))]);
    }

    private void Tell(UpdateAnswer? answer)
    {
        (_answer, _newest) = (answer, _updates.Newest);
        OnPropertyChanged(nameof(UpdateHint));
        OnPropertyChanged(nameof(UpdateButton));
    }

    private void OnStateChanged(Snapshot now)
    {
        // The question whether GitHub may see the user is only good for the state in which it was asked.
        if (_answer is UpdateAnswer.WouldBeSeen or UpdateAnswer.ProxyWouldBeSeen or UpdateAnswer.NotNow && now.State.GetType() != _now.State.GetType()) Tell(null);
        _now = now;
        OnPropertyChanged(nameof(LinksHint));
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        Sheet = null;
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(InsideText));
        OnPropertyChanged(nameof(Links));
        OnPropertyChanged(nameof(LinksHint));
        Tell(_answer);
    }
}
