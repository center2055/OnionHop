using OnionHopV3.Core.Models;

namespace OnionHopV3.App.ViewModels;

/// <summary>
/// Whether the user wants the system proxy in Proxy Mode, apart from what the system does right now. Both used to
/// be one value: a session in TUN mode or with local ports only sets no system proxy, and that "off" was saved as if
/// it had been chosen, so the next session in Proxy Mode let all traffic out directly.
/// </summary>
internal sealed class SystemProxyWish
{
    /// <summary>On unless the user switched it off, also where there is no settings file yet.</summary>
    public bool Wanted { get; set; } = true;

    /// <summary>What the switch on Home shows: the real state while connected, otherwise what the next connect does.</summary>
    public bool Shown(bool connected, bool applied) => connected ? applied : Wanted;

    public void Load(UserSettings settings) => Wanted = settings.SystemProxyEnabledByDefault ?? true;

    public void Save(UserSettings settings) => settings.SystemProxyEnabledByDefault = Wanted;
}
