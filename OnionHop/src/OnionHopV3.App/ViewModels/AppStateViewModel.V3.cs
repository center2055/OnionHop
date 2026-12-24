using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHopV3.App.Services;
using OnionHopV3.Core;
using OnionHopV3.Core.Models;
using OnionHopV3.Core.Services;

namespace OnionHopV3.App.ViewModels;

public sealed partial class AppStateViewModel
{
    public const string AccentViolet = "violet";
    public const string AccentIndigo = "indigo";
    public const string AccentCyan = "cyan";
    public const string AccentRose = "rose";
    /// <summary>Follow the accent colour the user picked in Windows, instead of one of ours.</summary>
    public const string AccentSystem = "system";

    public const string TorEngineAutomatic = "automatic";
    public const string TorEngineClassic = "classic";
    public const string TorEngineArti = "arti";
    public const string TorEngineArtiHop = "artihop";

    public const string RelayRefreshSixHours = "6h";
    public const string RelayRefreshTwelveHours = "12h";
    public const string RelayRefreshTwentyFourHours = "24h";

    public const string UpdateChannelStable = "stable";
    public const string UpdateChannelPreview = "preview";

    private static readonly ReleaseTag? RunningRelease = ReleaseTag.TryParse("v" + ReadSemanticVersion());

    private DateTimeOffset? _lastUpdateCheckUtc;
    private int _updateCheckSerial;

    public ObservableCollection<LocalizedOption> AccentColorOptions { get; } = [];
    public ObservableCollection<LocalizedOption> TextScaleOptions { get; } = [];
    public ObservableCollection<LocalizedOption> TorEngineOptions { get; } = [];
    public ObservableCollection<LocalizedOption> RelayRefreshIntervalOptions { get; } = [];
    public ObservableCollection<LocalizedOption> UpdateChannelOptions { get; } = [];

    [ObservableProperty] private string _selectedAccentColor = AccentViolet;
    [ObservableProperty] private LocalizedOption? _selectedAccentColorOption;
    [ObservableProperty] private string _selectedTextScale = TextScaleDefaultValue;
    [ObservableProperty] private LocalizedOption? _selectedTextScaleOption;
    [ObservableProperty] private string _selectedTorEngineMode = TorEngineAutomatic;
    [ObservableProperty] private LocalizedOption? _selectedTorEngineOption;
    [ObservableProperty] private string _selectedRelayRefreshInterval = RelayRefreshTwelveHours;
    [ObservableProperty] private LocalizedOption? _selectedRelayRefreshIntervalOption;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(ShowUpdateNotice), nameof(UpdateNoticeTitle))]
    private string _selectedUpdateChannel = UpdateChannelStable;
    [ObservableProperty] private LocalizedOption? _selectedUpdateChannelOption;
    [ObservableProperty] private bool _clearSessionDataOnDisconnect;
    [ObservableProperty] private bool _dnsLeakProtectionEnabled = true;
    [ObservableProperty] private bool _clipboardProtectionEnabled;
    [ObservableProperty] private bool _persistentAdminHelperEnabled;
    [ObservableProperty] private bool _blockUdpTraffic = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(ShowUpdateNotice), nameof(UpdateNoticeTitle))]
    private string? _latestReleaseTag;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUpdateNotice))]
    private string? _hiddenReleaseTag;
    [ObservableProperty] private long _sessionBytesReceived;
    [ObservableProperty] private long _sessionBytesSent;
    [ObservableProperty] private int _sessionCircuitCount;
    [ObservableProperty] private int _sessionIdentityChanges;

    partial void OnPersistentAdminHelperEnabledChanged(bool value)
    {
        // Keep the runtime gate in sync immediately so the next connect sees the right value.
        _client.SetPersistentAdminHelperOptIn(value);

        if (_loadingSettings)
        {
            return;
        }

        // Turning the helper off should start removing any existing at-logon task right away, not only
        // on the next connect. This is a best-effort non-elevated attempt; the elevated cleanup still
        // runs on the next connect. Swallow failures (e.g. no rights / task absent).
        if (!value && OperatingSystem.IsWindows())
        {
            try
            {
                _client.TryRemovePersistentAdminHelper();
            }
            catch
            {
            }
        }
    }

    public bool BlockLanAccess
    {
        get => !AllowLanProxyAccess;
        set
        {
            if (AllowLanProxyAccess == !value)
            {
                return;
            }

            AllowLanProxyAccess = !value;
            OnPropertyChanged();
        }
    }

    public string TotalTransferredText => FormatDataSize(SessionBytesReceived + SessionBytesSent);
    public string DownloadedText => FormatDataSize(SessionBytesReceived);
    public string UploadedText => FormatDataSize(SessionBytesSent);
    public string SessionCircuitCountText => SessionCircuitCount.ToString(CultureInfo.CurrentCulture);
    public string SessionIdentityChangesText => SessionIdentityChanges.ToString(CultureInfo.CurrentCulture);
    public string SessionUptimeText => ShowConnectionElapsed && !string.IsNullOrWhiteSpace(ConnectionElapsed)
        ? ConnectionElapsed
        : LocalizationService.Get("Common.Idle");
    public string AdvancedConnectionSummary =>
        $"SOCKS {SocksProxyPort} | HTTP {HttpProxyPort} | Guard {ManualEntryFingerprintSummary} | Middle {ManualMiddleFingerprintSummary} | Exit {ManualExitFingerprintSummary}";

    public string ConnectionTone => IsConnected
        ? "success"
        : IsPreparingConnection || IsConnecting
            ? "info"
            : IsDisconnecting
                ? "warning"
                : "neutral";

    public string ProtectionTone => IsConnected ? "success" : "danger";
    public string ProtectionStatusText => IsConnected
        ? IsTunMode
            ? LocalizationService.Get("Status.ProtectionSystem")
            : LocalizationService.Get("Status.ProtectionProxy")
        : LocalizationService.Get("Status.ProtectionOff");
    public string ProtectionStatusDetail => IsConnected
        ? StatusMessage
        : LocalizationService.Get("Status.ProtectionOffDetail");

    public string StatusBarEngineText => SelectedTorEngineMode switch
    {
        TorEngineArti => LocalizationService.Get("Settings.TorEngineArti"),
        TorEngineArtiHop => LocalizationService.Get("Settings.TorEngineArtiHop"),
        TorEngineClassic => LocalizationService.Get("Settings.TorEngineClassic"),
        _ => LocalizationService.Get("Settings.TorEngineAutomatic")
    };

    public string StatusBarEngineDetailText => SelectedTorEngineMode switch
    {
        TorEngineArti => LocalizationService.Get("Settings.TorEnginePreviewHint"),
        TorEngineArtiHop => LocalizationService.Get("Settings.TorEngineArtiHopHint"),
        TorEngineClassic => LocalizationService.Get("Status.EngineClassicDetail"),
        _ => LocalizationService.Get("Status.EngineAutomaticDetail")
    };

    public string StatusBarVersionText => $"v{FormatVersion(GetCurrentAppVersion())}";

    private bool WantsPreviews => SelectedUpdateChannel == UpdateChannelPreview;
    private ReleaseTag? NewerRelease => UpdateService.FindNewer(LatestReleaseTag, RunningRelease, WantsPreviews);

    public bool IsUpdateAvailable => NewerRelease != null;
    public bool ShowUpdateNotice => AutoUpdate && NewerRelease is { } newer && newer.Tag != HiddenReleaseTag;
    public string UpdateNoticeTitle => string.Format(CultureInfo.CurrentCulture, LocalizationService.Get("Home.NewVersionTitle"), NewerRelease?.Number);
    public string UpdateNoticeBody => string.Format(CultureInfo.CurrentCulture, LocalizationService.Get("Home.NewVersionBody"), RunningRelease?.Number);

    public string TorEngineSelectionHint => SelectedTorEngineMode switch
    {
        TorEngineArti => LocalizationService.Get("Settings.TorEnginePreviewHint"),
        TorEngineArtiHop => LocalizationService.Get("Settings.TorEngineArtiHopHint"),
        _ => LocalizationService.Get("Settings.TorEngineHint")
    };

    partial void OnSelectedAccentColorChanged(string value)
    {
        var normalized = NormalizeAccentColor(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            SelectedAccentColor = normalized;
            return;
        }

        SelectedAccentColorOption = AccentColorOptions
            .FirstOrDefault(option => string.Equals(option.Value, normalized, StringComparison.Ordinal));
    }

    partial void OnSelectedAccentColorOptionChanged(LocalizedOption? value)
    {
        if (value != null && !string.Equals(SelectedAccentColor, value.Value, StringComparison.Ordinal))
        {
            SelectedAccentColor = value.Value;
        }
    }

    private static readonly string TextScaleDefaultValue = TextScale.DefaultPercent.ToString(CultureInfo.InvariantCulture);

    private static string NormalizeTextScale(int? percent) =>
        TextScale.Normalize(percent).ToString(CultureInfo.InvariantCulture);

    private static int ParseTextScale(string? value) =>
        TextScale.Normalize(int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent) ? percent : null);

    partial void OnSelectedTextScaleChanged(string value)
    {
        var normalized = NormalizeTextScale(ParseTextScale(value));
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            SelectedTextScale = normalized;
            return;
        }

        SelectedTextScaleOption = TextScaleOptions
            .FirstOrDefault(option => string.Equals(option.Value, normalized, StringComparison.Ordinal));
    }

    partial void OnSelectedTextScaleOptionChanged(LocalizedOption? value)
    {
        if (value != null && !string.Equals(SelectedTextScale, value.Value, StringComparison.Ordinal))
        {
            SelectedTextScale = value.Value;
        }
    }

    private void ApplyTextScale() => TextScale.Apply(ParseTextScale(SelectedTextScale));

    private void RefreshTextScaleOptions()
    {
        TextScaleOptions.Clear();
        foreach (var percent in TextScale.Steps)
        {
            var format = LocalizationService.Get(percent == TextScale.DefaultPercent ? "Settings.TextSizeDefault" : "Settings.TextSizePercent");
            TextScaleOptions.Add(new LocalizedOption(
                percent.ToString(CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture, format, percent)));
        }

        SelectedTextScaleOption = TextScaleOptions
            .FirstOrDefault(option => string.Equals(option.Value, SelectedTextScale, StringComparison.Ordinal))
            ?? TextScaleOptions.FirstOrDefault();
    }

    partial void OnSelectedTorEngineModeChanged(string value)
    {
        var normalized = NormalizeTorEngineMode(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            SelectedTorEngineMode = normalized;
            return;
        }

        SelectedTorEngineOption = TorEngineOptions
            .FirstOrDefault(option => string.Equals(option.Value, normalized, StringComparison.Ordinal));
    }

    partial void OnSelectedTorEngineOptionChanged(LocalizedOption? value)
    {
        if (value != null && !string.Equals(SelectedTorEngineMode, value.Value, StringComparison.Ordinal))
        {
            SelectedTorEngineMode = value.Value;
        }
    }

    partial void OnSelectedRelayRefreshIntervalChanged(string value)
    {
        var normalized = NormalizeRelayRefreshInterval(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            SelectedRelayRefreshInterval = normalized;
            return;
        }

        SelectedRelayRefreshIntervalOption = RelayRefreshIntervalOptions
            .FirstOrDefault(option => string.Equals(option.Value, normalized, StringComparison.Ordinal));
        StartBridgeDataRefreshTimer();
    }

    partial void OnSelectedRelayRefreshIntervalOptionChanged(LocalizedOption? value)
    {
        if (value != null && !string.Equals(SelectedRelayRefreshInterval, value.Value, StringComparison.Ordinal))
        {
            SelectedRelayRefreshInterval = value.Value;
        }
    }

    partial void OnSelectedUpdateChannelChanged(string value)
    {
        var normalized = NormalizeUpdateChannel(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            SelectedUpdateChannel = normalized;
            return;
        }

        SelectedUpdateChannelOption = UpdateChannelOptions
            .FirstOrDefault(option => string.Equals(option.Value, normalized, StringComparison.Ordinal));
    }

    partial void OnSelectedUpdateChannelOptionChanged(LocalizedOption? value)
    {
        if (value != null && !string.Equals(SelectedUpdateChannel, value.Value, StringComparison.Ordinal))
        {
            SelectedUpdateChannel = value.Value;
        }
    }

    partial void OnSessionBytesReceivedChanged(long value)
    {
        OnPropertyChanged(nameof(TotalTransferredText));
        OnPropertyChanged(nameof(DownloadedText));
    }

    partial void OnSessionBytesSentChanged(long value)
    {
        OnPropertyChanged(nameof(TotalTransferredText));
        OnPropertyChanged(nameof(UploadedText));
    }
    partial void OnSessionCircuitCountChanged(int value) => OnPropertyChanged(nameof(SessionCircuitCountText));
    partial void OnSessionIdentityChangesChanged(int value) => OnPropertyChanged(nameof(SessionIdentityChangesText));
    partial void OnConnectionElapsedChanged(string value) => OnPropertyChanged(nameof(SessionUptimeText));
    partial void OnAllowLanProxyAccessChanged(bool value) => OnPropertyChanged(nameof(BlockLanAccess));
    partial void OnSocksProxyPortChanged(string value) => OnPropertyChanged(nameof(AdvancedConnectionSummary));
    partial void OnHttpProxyPortChanged(string value) => OnPropertyChanged(nameof(AdvancedConnectionSummary));
    partial void OnShowAdvancedHomeConnectionDetailsChanged(bool value) => OnPropertyChanged(nameof(AdvancedConnectionSummary));

    private void StartV3BackgroundTasks()
    {
        Dispatcher.UIThread.Post(StartBridgeDataRefreshTimer);

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
            await RefreshBridgeDataIfStaleAsync().ConfigureAwait(false);
        });
    }

    private void StartBridgeDataRefreshTimer()
    {
        if (_disposed)
        {
            return;
        }

        _bridgeRefreshTimer?.Stop();
        _bridgeRefreshTimer = new DispatcherTimer
        {
            Interval = GetBridgeRefreshInterval()
        };
        _bridgeRefreshTimer.Tick += (_, _) => _ = Task.Run(RefreshBridgeDataIfStaleAsync);
        _bridgeRefreshTimer.Start();
    }

    private TimeSpan GetBridgeRefreshInterval()
    {
        return SelectedRelayRefreshInterval switch
        {
            RelayRefreshSixHours => TimeSpan.FromHours(6),
            RelayRefreshTwentyFourHours => TimeSpan.FromHours(24),
            _ => TimeSpan.FromHours(12)
        };
    }

    private bool IsBridgeDataStale(DateTimeOffset? lastUpdatedUtc)
    {
        if (!lastUpdatedUtc.HasValue || lastUpdatedUtc.Value == DateTimeOffset.MinValue)
        {
            return true;
        }

        return DateTimeOffset.UtcNow - lastUpdatedUtc.Value >= GetBridgeRefreshInterval();
    }

    private async Task RefreshBridgeDataIfStaleAsync()
    {
        if (_disposed || IsBridgeDataUpdateInProgress || !IsBridgeDataStale(LastBridgeDataUpdateUtc))
        {
            return;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await RefreshBridgeDataAsync();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        await completion.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Asks GitHub for the newest version, only through Tor and only while connected. The first look comes half a
    /// minute after connecting, because Tor is busy right then and Smart Connect may still move on to another
    /// strategy. After that it looks once an hour whether the last answer is a day old. No answer is not an error:
    /// the next look tries again. Runs on the UI thread, only the request itself does not.
    /// </summary>
    private async Task CheckForUpdatesWhileConnectedAsync()
    {
        var serial = ++_updateCheckSerial;
        await Task.Delay(TimeSpan.FromSeconds(30));

        while (AutoUpdate && IsConnected && serial == _updateCheckSerial)
        {
            if (UpdateService.IsCheckDue(_lastUpdateCheckUtc, DateTimeOffset.UtcNow))
            {
                var newest = await FindNewestReleaseThroughTorAsync();
                if (serial != _updateCheckSerial)
                {
                    return;
                }

                if (newest != null)
                {
                    _lastUpdateCheckUtc = DateTimeOffset.UtcNow;
                    LatestReleaseTag = newest.Tag;
                    ScheduleSave();
                }
            }

            await Task.Delay(TimeSpan.FromHours(1));
        }
    }

    private async Task<ReleaseTag?> FindNewestReleaseThroughTorAsync()
    {
        try
        {
            using var client = _client.CreateTorHttpClient(TimeSpan.FromSeconds(60), followRedirects: false);
            return client == null ? null : await UpdateService.FindNewestAsync(client, WantsPreviews);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The About page has loaded the list of releases, so the notice learns from it too.</summary>
    public void NoteReleases(IEnumerable<(string? Tag, bool Prerelease)> releases)
    {
        var tags = releases.Where(release => WantsPreviews || !release.Prerelease).Select(release => release.Tag);
        if (UpdateService.Newest(tags, WantsPreviews) is { } newest)
        {
            LatestReleaseTag = newest.Tag;
        }
    }

    [RelayCommand]
    private void OpenUpdatePage() => OpenLaunchPage(NewerRelease?.PageUrl);

    [RelayCommand]
    private void HideUpdateNotice() => HiddenReleaseTag = LatestReleaseTag;

    private void UpdateSessionTrafficTotals(long bytesReceived, long bytesSent)
    {
        SessionBytesReceived = Math.Max(0, bytesReceived);
        SessionBytesSent = Math.Max(0, bytesSent);
    }

    private void ApplyV3ClientStatus(bool previouslyConnected, OnionHopClient.StatusUpdate update)
    {
        if (!previouslyConnected && update.IsConnected)
        {
            SessionCircuitCount++;
            StartCountryStatsRefreshThroughTor();
            _ = CheckForUpdatesWhileConnectedAsync();
        }

        if (previouslyConnected && !update.IsConnected && ClearSessionDataOnDisconnect)
        {
            ResetSessionMetrics();
            LogLines.Clear();
            DnsLogLines.Clear();
            VpnLogLines.Clear();
            // Also purge the on-disk diagnostic log, which embeds paths/usernames, so "clear session
            // data" leaves nothing behind on a shared machine.
            OnionHopV3.Core.Services.StartupLogger.Clear();
        }
    }

    private void RegisterSessionIdentityChange()
    {
        SessionIdentityChanges++;
        if (IsConnected)
        {
            SessionCircuitCount++;
        }
    }

    private void ResetSessionMetrics()
    {
        SessionBytesReceived = 0;
        SessionBytesSent = 0;
        SessionCircuitCount = 0;
        SessionIdentityChanges = 0;
    }

    private void ResetV3Settings()
    {
        SelectedAccentColor = AccentViolet;
        SelectedTextScale = TextScaleDefaultValue;
        SelectedTorEngineMode = TorEngineAutomatic;
        SelectedRelayRefreshInterval = RelayRefreshTwelveHours;
        SelectedUpdateChannel = UpdateChannelStable;
        HiddenReleaseTag = null;
        _lastUpdateCheckUtc = null;
        ClearSessionDataOnDisconnect = false;
        DnsLeakProtectionEnabled = true;
        ClipboardProtectionEnabled = false;
        PersistentAdminHelperEnabled = false;
        BlockUdpTraffic = true;
        MiddleNodeFingerprint = string.Empty;
        StrictManualMiddleNodeFingerprint = true;
        ResetSessionMetrics();
    }

    private void HandleV3PropertyChange(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(SelectedAccentColor):
                ApplyTheme();
                break;
            case nameof(SelectedTextScale):
                ApplyTextScale();
                break;
            case nameof(IsConnected):
            case nameof(IsConnecting):
            case nameof(IsPreparingConnection):
            case nameof(IsDisconnecting):
            case nameof(ConnectionStatus):
            case nameof(StatusMessage):
            case nameof(SelectedConnectionMode):
                OnPropertyChanged(nameof(ConnectionTone));
                OnPropertyChanged(nameof(ProtectionTone));
                OnPropertyChanged(nameof(ProtectionStatusText));
                OnPropertyChanged(nameof(ProtectionStatusDetail));
                break;
            case nameof(SelectedTorEngineMode):
            case nameof(TunCoreMode):
                OnPropertyChanged(nameof(StatusBarEngineText));
                OnPropertyChanged(nameof(StatusBarEngineDetailText));
                OnPropertyChanged(nameof(TorEngineSelectionHint));
                break;
            case nameof(SelectedUpdateChannel):
                _lastUpdateCheckUtc = null; // The last answer was for the other channel.
                _ = CheckForUpdatesWhileConnectedAsync();
                break;
            case nameof(AutoUpdate):
                _ = CheckForUpdatesWhileConnectedAsync();
                break;
        }
    }

    private void LoadV3Settings(UserSettings settings)
    {
        SelectedAccentColor = NormalizeAccentColor(settings.AccentColor);
        SelectedTextScale = NormalizeTextScale(settings.TextScalePercent);
        SelectedTorEngineMode = NormalizeTorEngineMode(settings.TorEngineMode);
        SelectedRelayRefreshInterval = NormalizeRelayRefreshInterval(settings.RelayRefreshInterval);
        SelectedUpdateChannel = NormalizeUpdateChannel(settings.UpdateChannel);
        LatestReleaseTag = settings.LatestReleaseTag;
        HiddenReleaseTag = settings.HiddenReleaseTag;
        _lastUpdateCheckUtc = settings.LastUpdateCheckUtc;
        ClearSessionDataOnDisconnect = settings.ClearSessionDataOnDisconnect;
        // With the system proxy off, its rule for all lookups never came into effect. Whoever gets the proxy
        // switched on once (SystemProxyWish) does not get that rule with it: the computer's other programs
        // and names in the home network could stop working.
        DnsLeakProtectionEnabled = !_systemProxyWish.WasSwitchedOn && (settings.DnsLeakProtectionEnabled ?? true);
        ClipboardProtectionEnabled = settings.ClipboardProtectionEnabled;
        PersistentAdminHelperEnabled = settings.PersistentAdminHelperEnabled;
        SnowflakeProxyAutoStart = settings.SnowflakeProxyAutoStart;
        SnowflakeProxyCapacity = settings.SnowflakeProxyCapacity is >= 0 ? settings.SnowflakeProxyCapacity.Value : 0;

        // Honor the optional "start Snowflake proxy on launch" setting.
        StartSnowflakeProxyIfAutoStart();
    }

    private void SaveV3Settings(UserSettings settings)
    {
        settings.AccentColor = SelectedAccentColor;
        settings.TextScalePercent = ParseTextScale(SelectedTextScale);
        settings.TorEngineMode = SelectedTorEngineMode;
        settings.RelayRefreshInterval = SelectedRelayRefreshInterval;
        settings.UpdateChannel = SelectedUpdateChannel;
        settings.UpdateCheckDefaultsVersion = CurrentUpdateCheckDefaultsVersion;
        settings.LatestReleaseTag = LatestReleaseTag;
        settings.HiddenReleaseTag = HiddenReleaseTag;
        settings.LastUpdateCheckUtc = _lastUpdateCheckUtc;
        settings.ClearSessionDataOnDisconnect = ClearSessionDataOnDisconnect;
        settings.DnsLeakProtectionEnabled = DnsLeakProtectionEnabled;
        settings.ClipboardProtectionEnabled = ClipboardProtectionEnabled;
        settings.PersistentAdminHelperEnabled = PersistentAdminHelperEnabled;
        settings.SnowflakeProxyAutoStart = SnowflakeProxyAutoStart;
        settings.SnowflakeProxyCapacity = SnowflakeProxyCapacity;
    }

    private void RefreshV3LocalizedOptions()
    {
        RefreshAccentOptions();
        RefreshTextScaleOptions();
        RefreshTorEngineOptions();
        RefreshRelayRefreshOptions();
        RefreshUpdateChannelOptions();
        OnPropertyChanged(nameof(SessionUptimeText));
        OnPropertyChanged(nameof(StatusBarEngineText));
        OnPropertyChanged(nameof(StatusBarEngineDetailText));
        OnPropertyChanged(nameof(TorEngineSelectionHint));
        OnPropertyChanged(nameof(ProtectionStatusText));
        OnPropertyChanged(nameof(ProtectionStatusDetail));
        OnPropertyChanged(nameof(UpdateNoticeTitle));
        OnPropertyChanged(nameof(UpdateNoticeBody));
    }

    private void RefreshAccentOptions()
    {
        AccentColorOptions.Clear();
        AccentColorOptions.Add(new LocalizedOption(AccentViolet, LocalizationService.Get("Accent.Violet")));
        AccentColorOptions.Add(new LocalizedOption(AccentIndigo, LocalizationService.Get("Accent.Indigo")));
        AccentColorOptions.Add(new LocalizedOption(AccentCyan, LocalizationService.Get("Accent.Cyan")));
        AccentColorOptions.Add(new LocalizedOption(AccentRose, LocalizationService.Get("Accent.Rose")));
        AccentColorOptions.Add(new LocalizedOption(AccentSystem, LocalizationService.Get("Accent.System")));
        SelectedAccentColorOption = AccentColorOptions
            .FirstOrDefault(option => string.Equals(option.Value, SelectedAccentColor, StringComparison.Ordinal))
            ?? AccentColorOptions.FirstOrDefault();
    }

    private void RefreshTorEngineOptions()
    {
        TorEngineOptions.Clear();
        TorEngineOptions.Add(new LocalizedOption(TorEngineAutomatic, LocalizationService.Get("Settings.TorEngineAutomatic")));
        TorEngineOptions.Add(new LocalizedOption(TorEngineClassic, LocalizationService.Get("Settings.TorEngineClassic")));
        TorEngineOptions.Add(new LocalizedOption(TorEngineArti, LocalizationService.Get("Settings.TorEngineArti")));
        TorEngineOptions.Add(new LocalizedOption(TorEngineArtiHop, LocalizationService.Get("Settings.TorEngineArtiHop")));
        SelectedTorEngineOption = TorEngineOptions
            .FirstOrDefault(option => string.Equals(option.Value, SelectedTorEngineMode, StringComparison.Ordinal))
            ?? TorEngineOptions.FirstOrDefault();
    }

    private void RefreshRelayRefreshOptions()
    {
        RelayRefreshIntervalOptions.Clear();
        RelayRefreshIntervalOptions.Add(new LocalizedOption(RelayRefreshSixHours, LocalizationService.Get("Settings.RelayRefreshSixHours")));
        RelayRefreshIntervalOptions.Add(new LocalizedOption(RelayRefreshTwelveHours, LocalizationService.Get("Settings.RelayRefreshTwelveHours")));
        RelayRefreshIntervalOptions.Add(new LocalizedOption(RelayRefreshTwentyFourHours, LocalizationService.Get("Settings.RelayRefreshTwentyFourHours")));
        SelectedRelayRefreshIntervalOption = RelayRefreshIntervalOptions
            .FirstOrDefault(option => string.Equals(option.Value, SelectedRelayRefreshInterval, StringComparison.Ordinal))
            ?? RelayRefreshIntervalOptions.FirstOrDefault();
    }

    private void RefreshUpdateChannelOptions()
    {
        UpdateChannelOptions.Clear();
        UpdateChannelOptions.Add(new LocalizedOption(UpdateChannelStable, LocalizationService.Get("Settings.UpdateChannelStable")));
        UpdateChannelOptions.Add(new LocalizedOption(UpdateChannelPreview, LocalizationService.Get("Settings.UpdateChannelPreview")));
        SelectedUpdateChannelOption = UpdateChannelOptions
            .FirstOrDefault(option => string.Equals(option.Value, SelectedUpdateChannel, StringComparison.Ordinal))
            ?? UpdateChannelOptions.FirstOrDefault();
    }

    private void ApplyV3ThemeResources()
    {
        if (Application.Current == null)
        {
            return;
        }

        var fluent = Application.Current.Styles
            .OfType<FluentAvalonia.Styling.FluentAvaloniaTheme>()
            .FirstOrDefault();

        // "Follow Windows" is the absence of an override rather than a colour of its own: every accent
        // brush in V3Theme.axaml already binds to SystemAccentColor, and FluentAvaloniaTheme is
        // created with PreferUserAccentColor="True". Dropping our resource overrides and clearing
        // CustomAccentColor lets both fall back to whatever the user picked in Windows Settings,
        // including when they change it while OnionHop is running (feature request).
        if (string.Equals(SelectedAccentColor, AccentSystem, StringComparison.Ordinal))
        {
            foreach (var key in new[]
                     {
                         "AccentPrimaryBrush", "AccentSecondaryBrush", "AccentSoftBrush",
                         "AccentOutlineBrush", "AccentHeroBrush"
                     })
            {
                Application.Current.Resources.Remove(key);
            }

            if (fluent != null)
            {
                fluent.CustomAccentColor = null;
            }

            return;
        }

        var (primary, secondary, soft, outline, heroStart, heroEnd) = SelectedAccentColor switch
        {
            AccentIndigo => ("#8A74FF", "#4F7CFF", "#248A74FF", "#4A8A74FF", "#7B5CFF", "#4167F5"),
            AccentCyan => ("#5FD8FF", "#4F8CFF", "#245FD8FF", "#465FD8FF", "#2CA6D8", "#3558F8"),
            AccentRose => ("#FF7BCB", "#7A6BFF", "#24FF7BCB", "#4CFF7BCB", "#E056B0", "#6753F4"),
            _ => ("#A970FF", "#5D7CFF", "#2AA970FF", "#4AA970FF", "#7B4DDB", "#4D63F1")
        };

        Application.Current.Resources["AccentPrimaryBrush"] = new SolidColorBrush(Color.Parse(primary));
        Application.Current.Resources["AccentSecondaryBrush"] = new SolidColorBrush(Color.Parse(secondary));
        Application.Current.Resources["AccentSoftBrush"] = new SolidColorBrush(Color.Parse(soft));
        Application.Current.Resources["AccentOutlineBrush"] = new SolidColorBrush(Color.Parse(outline));

        // Drive FluentAvalonia's accent so the chosen color flows through every native control
        // (accent buttons, NavigationView selection, toggles, etc.), not just OnionHop's tokens.
        if (fluent != null)
        {
            fluent.CustomAccentColor = Color.Parse(primary);
        }
        Application.Current.Resources["AccentHeroBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse(heroStart), 0),
                new GradientStop(Color.Parse(heroEnd), 1)
            ]
        };
    }

    private static string NormalizeAccentColor(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            AccentIndigo => AccentIndigo,
            AccentCyan => AccentCyan,
            AccentRose => AccentRose,
            AccentSystem => AccentSystem,
            _ => AccentViolet
        };
    }

    private static string NormalizeTorEngineMode(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            TorEngineClassic => TorEngineClassic,
            TorEngineArti => TorEngineArti,
            TorEngineArtiHop => TorEngineArtiHop,
            _ => TorEngineAutomatic
        };
    }

    private static string NormalizeRelayRefreshInterval(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            RelayRefreshSixHours => RelayRefreshSixHours,
            RelayRefreshTwentyFourHours => RelayRefreshTwentyFourHours,
            _ => RelayRefreshTwelveHours
        };
    }

    private static string NormalizeUpdateChannel(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            UpdateChannelPreview => UpdateChannelPreview,
            _ => UpdateChannelStable
        };
    }

    private static string FormatDataSize(long bytes)
    {
        const double kilo = 1024d;
        const double mega = kilo * 1024d;
        const double giga = mega * 1024d;

        if (bytes < kilo)
        {
            return $"{bytes} B";
        }

        if (bytes < mega)
        {
            return $"{bytes / kilo:0.0} KB";
        }

        if (bytes < giga)
        {
            return $"{bytes / mega:0.00} MB";
        }

        return $"{bytes / giga:0.00} GB";
    }
}
