using OnionHopV3.Core.Models;

namespace OnionHopV3.App.ViewModels;

/// <summary>
/// Whether the user wants the system proxy in Proxy Mode, apart from what the system does right now. Both used to
/// be one value: a session in TUN mode or with local ports only sets no system proxy, and that "off" was saved as if
/// it had been chosen, so the next session in Proxy Mode let all traffic out directly.
/// </summary>
internal sealed class SystemProxyWish
{
    private const int CurrentDefaultsVersion = 1;

    /// <summary>On unless the user switched it off, also where there is no settings file yet.</summary>
    public bool Wanted { get; set; } = true;

    /// <summary>Whether these settings had an old "off" that was switched on just now.</summary>
    public bool WasSwitchedOn { get; private set; }

    /// <summary>What the switch on Home shows: the real state while connected, otherwise what the next connect does.</summary>
    public bool Shown(bool connected, bool applied) => connected ? applied : Wanted;

    public void Load(UserSettings settings)
    {
        Wanted = Resolve(settings.SystemProxyEnabledByDefault, settings.SystemProxyDefaultsVersion);
        WasSwitchedOn = Wanted && settings.SystemProxyEnabledByDefault == false;
    }

    public void Save(UserSettings settings)
    {
        settings.SystemProxyEnabledByDefault = Wanted;
        settings.SystemProxyDefaultsVersion = CurrentDefaultsVersion;
    }

    /// <summary>
    /// Up to 3.12 nearly every settings file ended up with "off" without anybody having chosen it: new installations
    /// started with it, and so did everyone after a session in TUN mode. Such an "off" is switched on once. After that
    /// the saved settings carry the new defaults version, and an "off" is the user's choice and stays.
    /// </summary>
    internal static bool Resolve(bool? saved, int? savedDefaultsVersion) =>
        saved != false || (savedDefaultsVersion ?? 0) < CurrentDefaultsVersion;
}
