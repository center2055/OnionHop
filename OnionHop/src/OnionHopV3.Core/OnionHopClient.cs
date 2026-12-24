using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core.Dependencies;
using OnionHopV3.Core.Models;
using OnionHopV3.Core.Networking;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Platform.MacOS;
using OnionHopV3.Core.Platform.Windows;
using OnionHopV3.Core.Services;
using OnionHopV3.Core.Tor;

namespace OnionHopV3.Core;

public sealed class OnionHopClient : IDisposable
{
    public const int DefaultSocksPort = OnionHopConnectOptions.DefaultSocksPort;
    public const int DefaultHttpPort = OnionHopConnectOptions.DefaultHttpPort;
    public const int DefaultDnsPort = 53;
    private const int MaxBridgeLinesForLaunch = 64;
    private const int MaxBridgeArgumentCharsForLaunch = 12000;
    // Proxy-handshake "failure" warnings are emitted per dead bridge. With a large automatic bridge
    // set (up to MaxBridgeLinesForLaunch = 64) a partially blocked transport produces dozens of these
    // warnings even while one working bridge bootstraps fine, so a low absolute threshold wrongly
    // declared the whole transport "unstable" and aborted a connection that was actually succeeding
    // (issue #44, large-bridge-set / RU). Raised, and additionally gated on bootstrap progress below.
    private const int AutomaticBridgeProxyFailureThreshold = 24;
    // If Tor has bootstrapped at least this far, at least one bridge is working through this transport,
    // so we never treat it as unstable no matter how many of the other bridges failed their handshake.
    private const double AutomaticBridgeBootstrapProgressFloor = 0.10;
    private static readonly TimeSpan AutomaticBridgeProxyFailureWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AutomaticBridgeStabilityProbeDelay = TimeSpan.FromSeconds(4);

    public readonly record struct StatusUpdate(
        bool IsConnecting,
        bool IsConnected,
        bool IsDisconnecting,
        string ConnectionStatus,
        string StatusMessage,
        double ConnectionProgress,
        string CurrentIp,
        int SocksPort,
        int? HttpPort,
        TunnelCheckState TunnelCheck = TunnelCheckState.NotApplicable,
        bool KillSwitchHolding = false);

    /// <summary>
    /// Whether the tunnel is actually carrying this computer's traffic. The displayed IP cannot tell:
    /// it is fetched through Tor's SOCKS port, so it is a Tor exit whenever Tor runs, even if the
    /// tunnel is capturing nothing at all. That is how a user could see "all traffic via Tor" next to
    /// a Tor IP while their browser reported their real one (#83).
    /// </summary>
    public enum TunnelCheckState
    {
        /// <summary>Not in full-tunnel TUN mode, or not connected: nothing to check.</summary>
        NotApplicable,

        /// <summary>A new connection from this computer left through Tor.</summary>
        Verified,

        /// <summary>A new connection left with the IP this computer had before connecting.</summary>
        Leaking,

        /// <summary>No verdict: the lookup failed, or there is no pre-connect IP to compare with.</summary>
        Unverifiable
    }

    public readonly record struct DependencyUpdate(bool InProgress, string Status, double Progress);
    public readonly record struct BridgeDataRefreshStatus(
        bool UsedTorProxy,
        int AttemptedTypes,
        int UpdatedTypes,
        DateTimeOffset? LastUpdatedUtc);

    public event EventHandler<string>? Log;
    public event EventHandler<string>? DnsLog;
    public event EventHandler<string>? VpnLog;
    public event EventHandler<StatusUpdate>? StatusUpdated;
    public event EventHandler<DependencyUpdate>? DependencyUpdated;
    public event EventHandler<SnowflakeProxyStatus>? SnowflakeProxyStatusUpdated;
    // The bridge line(s) configured for the current connection (issue #56), so the UI can show a
    // copyable "Current Bridge" view. Raised with the real obfs4/webtunnel/etc. lines (before any
    // dnstt local-port rewrite), and with an empty list on disconnect.
    public event EventHandler<IReadOnlyList<string>>? BridgesApplied;

    private readonly string _baseDir;
    private readonly DependencyManager _deps = new();
    private readonly TorBridgeManager _bridgeManager;
    private readonly IProxyService _proxyService = PlatformHelper.CreateProxyService();
    private readonly object _proxyRestoreLock = new();
    private readonly IDnsProxyService _onionDnsProxyService = PlatformHelper.CreateDnsProxyService();
    // This client may have set a DNS rule and not taken it back. The rule is there for the whole computer,
    // so one that another OnionHop set, which may be connected, is not ours to remove.
    private volatile bool _dnsRuleMayBeSet;
    private readonly IKillSwitchService _killSwitchService = PlatformHelper.CreateKillSwitchService();
    private readonly HttpProxyBridgeService _httpProxyBridgeService;
    private readonly TorNodeDatabaseService _nodeDatabaseService = new();
    private readonly SingBoxLogProcessor _singBoxLogProcessor = new();

    private readonly TorService _torService;
    private readonly OnionServiceStore _onionServiceStore = new();

    // This computer's own address, as looked up without Tor. Home shows it while disconnected, and it
    // is the tunnel check's baseline (#83): if a fresh connection made after the tunnel is up still
    // leaves with it, the tunnel is not carrying traffic.
    private static readonly TimeSpan TunnelRecheckInterval = TimeSpan.FromSeconds(60);
    private readonly object _directIpLock = new();
    private DirectIpState _directIp = DirectIpState.Unknown;

    // The last own address any lookup found, however old. It cannot prove that the tunnel works, but a
    // connection that leaves with it did not go through Tor.
    private volatile string? _lastOwnIp;

    // Set from just before a tunnel starts until the teardown is through. What a direct lookup sees
    // in between can be the Tor exit, so it must not be recorded as this computer's own address. The
    // counter catches a tunnel that starts while a lookup is running.
    private volatile bool _tunnelMayBeUp;
    // The helper of the last tunnel was gone when the session ended, so nobody stopped the tunnel. Without
    // its Tor it lets nothing through, also after the session.
    private volatile bool _tunnelLeft;
    private int _tunnelSerial;
    private TunnelCheckState _tunnelCheck = TunnelCheckState.NotApplicable;
    private DateTime _lastTunnelCheckUtc = DateTime.MinValue;
    private int _tunnelCheckRunning;

    // Set once the kill switch has fired: the connection died under a full-tunnel session and all
    // outbound traffic is blocked. The block then stays up through the automatic teardown that
    // follows, until the user restores internet or connects again. That teardown used to lift it a
    // few seconds after it went up, which put traffic straight back on the real connection.
    private volatile bool _killSwitchHolding;
    private readonly ArtiService _artiService;
    private readonly ArtiHopService _artiHopService;
    private readonly SnowflakeProxyService _snowflakeProxyService;
    private readonly DnsttForwarderService _dnsttForwarder;
    private readonly VpnService _vpnService;
    private readonly AdminHelperClient _adminHelper = new();

    private Task<bool>? _torDependencyEnsureTask;
    private Task<bool>? _fullDependencyEnsureTask;
    private readonly object _dependencyEnsureLock = new();
    private PluggableTransportConfig? _ptConfig;

    private TaskCompletionSource<bool>? _bootstrapSource;

    private bool _isConnecting;
    private bool _isConnected;
    private bool _isDisconnecting;
    private string _connectionStatus = "Disconnected";
    private string _statusMessage = "Ready to route traffic through Tor.";
    private double _connectionProgress;
    // The engine's own bootstrap percentage for the current attempt (Tor's "Bootstrapped N%",
    // ArtiHop's "bootstrap progress"), read by WatchAttemptDeadlineAsync from another thread.
    private volatile int _bootstrapPercent;
    // The text of the last bootstrap step ("Connecting to a relay"), so a timeout can say where it stopped.
    private volatile string? _bootstrapSummary;
    // Tor was started again within the same attempt, which then gets its whole time budget back.
    private volatile bool _restartAttemptClock;
    private string _currentIp = "--.--.--.--";

    private bool _dependencyDownloadInProgress;
    private string _dependencyDownloadStatus = "Checking components...";
    private double _dependencyDownloadProgress;

    private DateTime _lastNewnymUtc = DateTime.MinValue;
    private OnionHopConnectOptions? _activeOptions;
    private bool _snowflakeAmpHintShown;
    private int _activeSocksPort = DefaultSocksPort;
    private int? _activeHttpPort;
    private string _activeProxyBindAddress = "127.0.0.1";
    // The one interface the proxy is shared on (LanBindAddress), and the relays serving it there.
    private IPAddress? _lanShareAddress;
    private readonly List<TcpRelay> _lanShareRelays = [];
    private int? _activeDnsPort;
    private string? _activeDnsBindAddress;
    // Whether a bridge of this session is found by its name, see ShouldRouteAllDnsNow.
    private bool _bridgesNeedLookups;
    private string _activeTorEngine = OnionHopConnectOptions.TorEngineClassic;
    private string _activeVpnCoreMode = OnionHopConnectOptions.TunCoreSingBox;
    private bool _macNetworkExtensionActive;
    private VpnLaunchConfig? _preparedMacVpnLaunchConfig;

    // How often the monitor asks the administrator helper about the tunnel. Shorter in tests.
    internal TimeSpan AdminVpnMonitorInterval { get; set; } = TimeSpan.FromSeconds(3);
    // One late answer (30 seconds) can be a computer that was busy. After the second, the helper hangs.
    private const int MaxMissedHelperAnswers = 2;
    private CancellationTokenSource? _adminVpnMonitorCts;
    private readonly object _bridgeFailureLock = new();
    private readonly Queue<DateTimeOffset> _recentTorProxyFailures = new();
    // Totals for the current connect attempt, used to hint (on failure) that the transport could not
    // reach bridges the pre-connect scan found reachable - typically a firewall blocking the helper.
    private int _totalTorProxyFailures;
    private int _lastReachableBridgeCount;
    // #81: set when the tunnel failed because Windows would not assign the IPv6 address, and set once
    // the tunnel has been rebuilt IPv4-only so the fallback is only attempted a single time.
    private bool _sawTunIpv6AddressFailure;
    private bool _tunIpv6FallbackApplied;
    // Cancels a tunnel restart that is still running when the session ends.
    private CancellationTokenSource? _tunnelRestartCts;

    public OnionHopClient(string? baseDirectory = null)
    {
        _baseDir = string.IsNullOrWhiteSpace(baseDirectory) ? ResolveDefaultBaseDirectory() : baseDirectory!;
        _bridgeManager = new TorBridgeManager(_baseDir);

        _torService = new TorService(RaiseLog);
        _artiService = new ArtiService(RaiseLog);
        _artiHopService = new ArtiHopService(RaiseLog);
        _snowflakeProxyService = new SnowflakeProxyService(RaiseLog);
        _dnsttForwarder = new DnsttForwarderService(RaiseLog);
        _vpnService = new VpnService(RaiseLog);
        _httpProxyBridgeService = new HttpProxyBridgeService(RaiseLog);

        _torService.OutputReceived += OnTorDataReceived;
        _torService.Exited += OnTorExited;
        _artiService.OutputReceived += OnArtiOutputReceived;
        _artiService.Exited += OnArtiExited;
        _artiHopService.OutputReceived += OnArtiHopOutputReceived;
        _artiHopService.Exited += OnArtiHopExited;
        _snowflakeProxyService.StatusChanged += OnSnowflakeProxyStatusChanged;

        _vpnService.OutputLineReceived += OnVpnOutputLine;
        _vpnService.Exited += OnSingBoxExited;

        _singBoxLogProcessor.SetSourceLabel(_activeVpnCoreMode);
        _singBoxLogProcessor.LogReceived += RaiseLog;
        _singBoxLogProcessor.LogReceived += RaiseVpnLog;
        _singBoxLogProcessor.DnsLogReceived += RaiseDnsLog;
    }

    private static string ResolveDefaultBaseDirectory()
    {
        try
        {
            var localAppData = AppDirectories.LocalData;
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                var runtimeDir = Path.Combine(localAppData, "OnionHop");
                Directory.CreateDirectory(runtimeDir);
                return runtimeDir;
            }
        }
        catch
        {
        }

        return AppContext.BaseDirectory;
    }

    public string BaseDirectory => _baseDir;

    private void EnsureGeoIpFile(string targetPath, string fileName)
    {
        if (File.Exists(targetPath))
        {
            return;
        }

        // Look for the file next to the application binary (app bundle).
        var bundlePath = Path.Combine(AppContext.BaseDirectory, fileName);
        RaiseLog($"GeoIP check: target={targetPath} exists={File.Exists(targetPath)}, bundle={bundlePath} exists={File.Exists(bundlePath)}, BaseDir={AppContext.BaseDirectory}");

        // Also try the executable's actual directory (for macOS .app bundles)
        var exePath = Environment.ProcessPath;
        var exeDir = exePath != null ? Path.GetDirectoryName(exePath) : null;
        if (exeDir != null && !string.Equals(exeDir, AppContext.BaseDirectory, StringComparison.Ordinal))
        {
            var exeDirPath = Path.Combine(exeDir, fileName);
            RaiseLog($"GeoIP check (exe dir): {exeDirPath} exists={File.Exists(exeDirPath)}");
            if (File.Exists(exeDirPath))
            {
                bundlePath = exeDirPath;
            }
        }

        if (File.Exists(bundlePath))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                File.Copy(bundlePath, targetPath, true);
                RaiseLog($"Copied {fileName} from app bundle to {targetPath}");
            }
            catch (Exception ex)
            {
                RaiseLog($"Warning: Failed to copy {fileName}: {ex.Message}");
            }
        }
        else
        {
            RaiseLog($"Warning: {fileName} not found at {targetPath} or {bundlePath}. Exit country selection will not work.");
        }
    }

    public IReadOnlyList<string> GetBridgeTypes()
    {
        return TorBridgeManager.GetBridgeTypeKeys(_ptConfig);
    }

    public string? GetRecommendedBridgeType()
    {
        return _ptConfig?.RecommendedDefault;
    }

    /// <summary>
    /// Resolve the raw bridge lines that <paramref name="options"/> would use (collector / bridge
    /// service / offline, per the selected source), without connecting. Used by the CLI bridge
    /// scanner to fetch candidates to probe.
    /// </summary>
    public Task<IReadOnlyList<string>> GetBridgeLinesForTypeAsync(OnionHopConnectOptions options, CancellationToken token = default)
    {
        return _bridgeManager.GetBridgeLinesAsync(options, _ptConfig, RaiseLog, token);
    }

    /// <summary>True for the meta "automatic" bridge type.</summary>
    public static bool IsAutomaticBridgeType(string? bridgeType) => TorBridgeManager.IsAutomaticBridgeType(bridgeType);

    /// <summary>Whether TUN mode can ask for root through polkit on this Linux system (#90).</summary>
    public static bool CanElevateTunnelWithPkexec => VpnService.CanElevateWithPkexec;

    /// <summary>True when a bridge transport has a fixed IP:port that can be reachability-probed.</summary>
    public static bool BridgeTypeHasProbeableEndpoint(string? bridgeType) => TorBridgeManager.BridgeTypeHasProbeableEndpoint(bridgeType);

    public DateTimeOffset? GetLastBridgeDataUpdateUtc()
    {
        return _bridgeManager.GetLatestBridgeCacheUpdateUtc();
    }

    public void LoadCachedBridgeMetadata()
    {
        try
        {
            // Merge any bridge types newly shipped in the bundle (e.g. dnstt) into the cached runtime
            // pt_config before reading it, so upgrading users see new transports without a connect or
            // reinstall. No-op when the runtime config is absent or already current.
            var ptConfigPath = Path.Combine(_baseDir, "tor", "pluggable_transports", "pt_config.json");
            DependencyManager.EnsurePluggableTransportConfig(ptConfigPath, RaiseLog);
            _ptConfig = DependencyManager.TryLoadPluggableTransportConfig(_baseDir, RaiseLog);
        }
        catch (Exception ex)
        {
            RaiseLog($"Bridge metadata cache load failed: {ex.Message}");
        }
    }

    public bool CanUseMacNetworkExtension()
    {
        return MacNetworkExtensionService.IsConfigured();
    }

    /// <summary>
    /// Measure which bridge transports get through from this network, so Smart Connect can skip the
    /// ones that certainly fail. All transports are probed at the same time, within one budget:
    /// <list type="bullet">
    /// <item>obfs4/webtunnel/vanilla: fetch their candidate bridges and scan them (TCP, and
    /// webtunnel's real WebSocket upgrade), the same scan used before launch. The fetch doubles as
    /// a prefetch: the attempt reuses what it found.</item>
    /// <item>fronted transports (snowflake, meek, conjure, dnstt): a TLS handshake, with the host as
    /// SNI, to the hosts they connect to first: their domain fronts, SQS queue or DoH resolver. A
    /// censor blocks these by SNI, which a TCP probe alone does not see.</item>
    /// </list>
    /// The result maps transport -> (reachable bridges or hosts, fastest ms); a transport missing
    /// from it could not be measured in time. This is the safe form of "racing": cheap probes up
    /// front, then a single clean connect - never multiple live Tor processes mutating system
    /// proxy/DNS/TUN state at once.
    /// </summary>
    public Task<IReadOnlyDictionary<string, (int ReachableCount, int? FastestPingMs)>> ProbeTransportReachabilityAsync(
        OnionHopConnectOptions options,
        IReadOnlyList<string> transports,
        TimeSpan budget,
        CancellationToken token)
        => ProbeTransportReachabilityAsync(transports.Select(transport => (transport, options)).ToList(), budget, token);

    /// <param name="candidates">
    /// Each transport with the options its attempt will use; Smart Connect's carry Tor's bridge lines
    /// for the user's country, so those are what gets probed.
    /// </param>
    public async Task<IReadOnlyDictionary<string, (int ReachableCount, int? FastestPingMs)>> ProbeTransportReachabilityAsync(
        IReadOnlyList<(string Transport, OnionHopConnectOptions Options)> candidates,
        TimeSpan budget,
        CancellationToken token)
    {
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        budgetCts.CancelAfter(budget);

        var probes = candidates
            .Select(candidate => (Transport: candidate.Transport?.Trim().ToLowerInvariant() ?? string.Empty, candidate.Options))
            .Where(candidate => candidate.Transport.Length > 0 && !TorBridgeManager.IsAutomaticBridgeType(candidate.Transport))
            .DistinctBy(candidate => candidate.Transport)
            .Select(candidate => ProbeTransportAsync(
                candidate.Transport,
                candidate.Options with { SelectedBridgeType = candidate.Transport, UseTorBridges = true },
                budgetCts.Token))
            .ToList();
        var outcomes = await Task.WhenAll(probes).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();

        var result = new Dictionary<string, (int, int?)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (transport, outcome) in outcomes)
        {
            if (outcome is { } measured)
            {
                result[transport] = measured;
            }
        }

        return result;
    }

    // How long one fronted host gets for its TCP connect and TLS handshake, and how many hosts of a
    // transport are tried (they are tried at the same time).
    private static readonly TimeSpan FrontedProbeTimeout = TimeSpan.FromSeconds(4);
    private const int MaxFrontedProbeHosts = 6;

    // One transport's probe. Null when it could not be measured: the budget ran out, the user
    // cancelled (the caller checks), or there was nothing to probe.
    private async Task<(string Transport, (int ReachableCount, int? FastestPingMs)? Outcome)> ProbeTransportAsync(
        string transport,
        OnionHopConnectOptions options,
        CancellationToken token)
    {
        try
        {
            if (TorBridgeManager.BridgeTypeHasProbeableEndpoint(transport))
            {
                var lines = await _bridgeManager.GetBridgeLinesAsync(options, _ptConfig, _ => { }, token).ConfigureAwait(false);
                if (lines.Count == 0)
                {
                    return (transport, null);
                }

                var scan = await BridgeScanService.ScanAsync(lines, 24, TimeSpan.FromSeconds(3), progress: null, token).ConfigureAwait(false);
                return (transport, SummarizeReachability(scan.Where(result => result.IsWorking).Select(result => result.PingMs)));
            }

            var hosts = FrontedProbeHosts(transport, options, _ptConfig);
            if (hosts.Count == 0)
            {
                return (transport, null);
            }

            var handshakes = await Task.WhenAll(hosts.Select(host => BridgeScanService.ProbeTlsAsync(host, 443, FrontedProbeTimeout, token))).ConfigureAwait(false);
            return (transport, SummarizeReachability(handshakes.Where(ms => ms.HasValue)));
        }
        catch
        {
            return (transport, null);
        }
    }

    private static (int ReachableCount, int? FastestPingMs) SummarizeReachability(IEnumerable<int?> reachablePings)
    {
        var pings = reachablePings.ToList();
        var fastest = pings.Where(ping => ping.HasValue).Select(ping => ping!.Value).DefaultIfEmpty(int.MaxValue).Min();
        return (pings.Count, fastest == int.MaxValue ? null : fastest);
    }

    /// <summary>
    /// The hosts a fronted transport's attempt connects to first, from the lines that attempt will
    /// use: Tor's lines for the user's country when Smart Connect has them, else the bundled ones
    /// (pt_config, then the scanner's built-in set), with the AMP rewrite applied when AMP is on,
    /// since that moves Snowflake to a Google front.
    /// </summary>
    internal static IReadOnlyList<string> FrontedProbeHosts(string transport, OnionHopConnectOptions options, PluggableTransportConfig? config)
    {
        IReadOnlyList<string> lines = (options.CountryBridgeLines ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => TorBridgeManager.IsLineForBridgeType(line, transport))
            .ToList();
        if (lines.Count == 0)
        {
            if (config?.Bridges != null && config.Bridges.TryGetValue(transport, out var bundled) && bundled.Count > 0)
            {
                lines = bundled;
            }
            else if (BridgeSourceService.BuiltInBridges.TryGetValue(transport, out var builtIn))
            {
                lines = builtIn;
            }

            lines = TorBridgeManager.ApplySnowflakeAmpCacheToBridges(options, lines, static _ => { });
        }

        return lines
            .SelectMany(BridgeScanService.ExtractConnectHosts)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxFrontedProbeHosts)
            .ToList();
    }

    public async Task<BridgeDataRefreshStatus> RefreshBridgeDistributionAsync(OnionHopConnectOptions options, CancellationToken token = default)
    {
        if (!await EnsureTorDependenciesAsync(token).ConfigureAwait(false))
        {
            RaiseLog("Bridge data refresh skipped: dependencies are not available.");
            return new BridgeDataRefreshStatus(
                UsedTorProxy: false,
                AttemptedTypes: 0,
                UpdatedTypes: 0,
                LastUpdatedUtc: _bridgeManager.GetLatestBridgeCacheUpdateUtc());
        }

        var bridgeTypes = ResolveBridgeDistributionRefreshTypes(options);
        if (bridgeTypes.Count == 0)
        {
            RaiseLog("Bridge data refresh skipped: no eligible bridge types were found.");
            return new BridgeDataRefreshStatus(
                UsedTorProxy: false,
                AttemptedTypes: 0,
                UpdatedTypes: 0,
                LastUpdatedUtc: _bridgeManager.GetLatestBridgeCacheUpdateUtc());
        }

        var useTorProxy = _isConnected && IsTorRuntimeRunning && _activeSocksPort > 0;
        HttpClient? httpClient = null;
        try
        {
            if (useTorProxy)
            {
                httpClient = Socks5HttpClient.Create("127.0.0.1", _activeSocksPort, TimeSpan.FromSeconds(35));
                RaiseLog($"Bridge data refresh: routing requests through Tor SOCKS 127.0.0.1:{_activeSocksPort}.");
            }
            else
            {
                RaiseLog("Bridge data refresh: Tor is not active, using direct network access.");
            }

            var summary = await _bridgeManager
                .RefreshBridgeDataAsync(bridgeTypes, RaiseLog, token, httpClient)
                .ConfigureAwait(false);

            if (summary.UpdatedTypes > 0)
            {
                RaiseLog($"Bridge data refresh complete: {summary.UpdatedTypes}/{summary.AttemptedTypes} bridge type(s) updated.");
            }
            else
            {
                RaiseLog("Bridge data refresh completed, but no new usable bridge lines were fetched.");
            }

            return new BridgeDataRefreshStatus(
                UsedTorProxy: useTorProxy,
                AttemptedTypes: summary.AttemptedTypes,
                UpdatedTypes: summary.UpdatedTypes,
                LastUpdatedUtc: summary.LastUpdatedUtc);
        }
        finally
        {
            httpClient?.Dispose();
        }
    }

    /// <summary>
    /// The relay counts per country from Onionoo, through Tor while connected (Onionoo is on
    /// torproject.org, which censoring countries block), else directly, falling back to the last saved
    /// list or the one that ships with OnionHop.
    /// </summary>
    public async Task<IReadOnlyList<TorCountryNodeStats>> GetCountryStatsAsync(CancellationToken token = default)
    {
        using var torClient = CreateTorHttpClient(TimeSpan.FromSeconds(90));
        return await _nodeDatabaseService.GetCountryStatsAsync(RaiseLog, token, torClient).ConfigureAwait(false);
    }

    public async Task<(long BytesRead, long BytesWritten)?> TryGetTorTrafficBytesAsync(CancellationToken token = default)
    {
        try
        {
            if (!_torService.IsRunning || string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal))
            {
                return null;
            }

            return await _torService.TryGetTrafficBytesAsync(token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Fingerprints of the relays the classic tor engine is currently connected to (bridges show up
    /// as their own fingerprints), for the "in use" indicator on the bridges view (#69). Returns an
    /// empty list when the engine has no control port (Arti/ArtiHop) or tor is not running.
    /// </summary>
    public async Task<IReadOnlyList<string>> TryGetConnectedRelayFingerprintsAsync(CancellationToken token = default)
    {
        try
        {
            if (!_torService.IsRunning || string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal))
            {
                return Array.Empty<string>();
            }

            return await _torService.TryGetConnectedOrFingerprintsAsync(token).ConfigureAwait(false) ?? Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Publish every enabled onion service through Tor's control port. Each one keeps the key it was
    /// first created with, so its `.onion` address survives reconnects and app restarts; a service
    /// published for the first time gets its key and address written back to the store (#77).
    ///
    /// Only the classic Tor engine exposes a control port, so this is a no-op on Arti/ArtiHop. A
    /// failure here never fails the connection: the tunnel is up and useful either way.
    /// </summary>
    private async Task PublishOnionServicesAsync()
    {
        if (!_torService.IsRunning || string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal))
        {
            return;
        }

        List<OnionService> services;
        try
        {
            services = _onionServiceStore.Load().Where(s => s.Enabled).ToList();
        }
        catch (Exception ex)
        {
            RaiseLog($"Onion services: could not read the service list ({ex.Message}).");
            return;
        }

        if (services.Count == 0)
        {
            return;
        }

        foreach (var service in services)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var result = await _torService.PublishOnionServiceAsync(
                    service.PrivateKey,
                    service.OnionPort,
                    service.TargetHost,
                    service.TargetPort,
                    cts.Token).ConfigureAwait(false);

                if (result == null)
                {
                    RaiseLog($"Onion service \"{DescribeService(service)}\" could not be published.");
                    continue;
                }

                var isNew = string.IsNullOrWhiteSpace(service.PrivateKey);
                service.Address = result.ServiceId;
                service.PrivateKey = result.PrivateKey;
                _onionServiceStore.Update(service);

                RaiseLog(
                    $"Onion service \"{DescribeService(service)}\" published at {service.Hostname}:{service.OnionPort} " +
                    $"-> {service.TargetHost}:{service.TargetPort}." +
                    (isNew ? " Keep this address private: anyone who has it can reach that device." : string.Empty));
            }
            catch (Exception ex)
            {
                RaiseLog($"Onion service \"{DescribeService(service)}\" could not be published: {ex.Message}");
            }
        }
    }

    private static string DescribeService(OnionService service) =>
        string.IsNullOrWhiteSpace(service.Label) ? $"{service.TargetHost}:{service.TargetPort}" : service.Label;

    public Task<bool> EnsureDependenciesAsync(CancellationToken token = default)
        => EnsureDependenciesAsync(requireVpnDependencies: true, token);

    public Task<bool> EnsureTorDependenciesAsync(CancellationToken token = default)
        => EnsureDependenciesAsync(requireVpnDependencies: false, token);

    private async Task<bool> EnsureDependenciesAsync(bool requireVpnDependencies, CancellationToken token)
    {
        var task = GetOrCreateDependencyEnsureTask(requireVpnDependencies, token);
        try
        {
            var success = await task.ConfigureAwait(false);
            if (!success)
            {
                ClearDependencyEnsureTask(task);
                return false;
            }

            if (requireVpnDependencies)
            {
                PromoteTorDependencyTask(task);
            }

            return true;
        }
        catch
        {
            ClearDependencyEnsureTask(task);
            throw;
        }
    }

    private Task<bool> GetOrCreateDependencyEnsureTask(bool requireVpnDependencies, CancellationToken token)
    {
        lock (_dependencyEnsureLock)
        {
            // A full dependency check also satisfies tor-only requirements.
            if (!requireVpnDependencies && _fullDependencyEnsureTask != null)
            {
                return _fullDependencyEnsureTask;
            }

            var cached = requireVpnDependencies ? _fullDependencyEnsureTask : _torDependencyEnsureTask;
            if (cached != null)
            {
                return cached;
            }

            var created = EnsureDependenciesCoreAsync(requireVpnDependencies, token);
            if (requireVpnDependencies)
            {
                _fullDependencyEnsureTask = created;
            }
            else
            {
                _torDependencyEnsureTask = created;
            }

            return created;
        }
    }

    private void PromoteTorDependencyTask(Task<bool> task)
    {
        lock (_dependencyEnsureLock)
        {
            if (ReferenceEquals(_fullDependencyEnsureTask, task))
            {
                _torDependencyEnsureTask = task;
            }
        }
    }

    private void ClearDependencyEnsureTask(Task<bool> task)
    {
        lock (_dependencyEnsureLock)
        {
            if (ReferenceEquals(_torDependencyEnsureTask, task))
            {
                _torDependencyEnsureTask = null;
            }

            if (ReferenceEquals(_fullDependencyEnsureTask, task))
            {
                _fullDependencyEnsureTask = null;
            }
        }
    }

    public async Task<bool> EnsureAdminHelperAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            StartupLogger.Write("OnionHopClient.EnsureAdminHelperAsync: calling _adminHelper.EnsureConnectedAsync...");
            var result = await _adminHelper.EnsureConnectedAsync().ConfigureAwait(false);
            StartupLogger.Write($"OnionHopClient.EnsureAdminHelperAsync: _adminHelper.EnsureConnectedAsync returned {result}");
            return result;
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"OnionHopClient.EnsureAdminHelperAsync EXCEPTION: {ex.GetType().Name}: {ex.Message}");
            RaiseLog($"EnsureAdminHelperAsync failed: {ex.Message}");
            return false;
        }
    }

    // Sync the persistent-helper opt-in gate immediately so a settings-toggle change is reflected
    // without waiting for the next connect (connect also sets this from the connect options).
    public void SetPersistentAdminHelperOptIn(bool enabled)
    {
        AdminHelperClient.PersistentHelperOptIn = enabled;
    }

    // Best-effort, non-elevated removal of the at-logon persistent helper task. Used when the user
    // turns the opt-in setting off so an existing task starts going away before the next connect. The
    // elevated path (RemovePersistentHelper) still runs on the next connect as a guaranteed cleanup.
    public void TryRemovePersistentAdminHelper()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            WindowsPersistentAdminHelper.TryRemoveForCurrentUser(message => StartupLogger.Write(message));
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"OnionHopClient.TryRemovePersistentAdminHelper failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The last connect ended because the pinned exit relay is not in Tor's relay list, or is no exit.
    /// No other way into Tor helps then, so Smart Connect stops instead of trying the rest.
    /// </summary>
    public bool PinnedExitUnavailable { get; private set; }

    /// <summary>
    /// The last connect failed over something on this computer, before Tor was started or after Tor had
    /// connected: no internet, a missing component, a declined permission prompt, the tunnel. That says
    /// nothing about whether this way into Tor gets through here, so Smart Connect does not remember it.
    /// </summary>
    public bool FailedOutsideTor { get; private set; }

    private sealed class PinnedExitUnavailableException(string message) : InvalidOperationException(message);

    public async Task ConnectAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        PinnedExitUnavailable = false;
        StartupLogger.Write("OnionHopClient.ConnectAsync: Starting...");
        
        if (_isConnecting)
        {
            StartupLogger.Write("OnionHopClient.ConnectAsync: Already connecting, returning");
            return;
        }

        if (_isConnected)
        {
            StartupLogger.Write("OnionHopClient.ConnectAsync: Already connected, disconnecting first");
            await DisconnectAsync().ConfigureAwait(false);
            return;
        }

        FailedOutsideTor = true;
        try
        {
            await ConnectCoreAsync(options, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Only the steps before Tor is started end up here (the component check and download, the
            // port choice). Left alone, the client would stay "connecting" and refuse every later connect.
            var message = ex is OperationCanceledException && token.IsCancellationRequested
                ? "Connection canceled."
                : $"Failed to connect: {ex.Message}";
            RaiseLog(message);
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: message,
                progress: 0);
        }
    }

    private async Task ConnectCoreAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        options = WithoutUnansweredDns(options, RaiseLog);
        ClearPreparedMacVpnLaunchConfig();

        // Gate the at-logon persistent admin helper to the opt-in setting (default false). When false,
        // the elevated helper removes any leftover startup task instead of installing one.
        AdminHelperClient.PersistentHelperOptIn = options.PersistentAdminHelperEnabled;

        SetStatus(
            isConnecting: true,
            isConnected: false,
            isDisconnecting: false,
            connectionStatus: "Connecting...",
            statusMessage: "Checking internet connectivity and preparing Tor...",
            progress: 0.02);

        // A kill switch block stops everything, including the connectivity check below and Tor
        // itself. Connecting again is the user's decision to end it, so lift it first.
        if ((_killSwitchHolding || await Task.Run(() => _killSwitchService.IsEmergencyBlockActive()).ConfigureAwait(false))
            && !await ReleaseKillSwitchAsync().ConfigureAwait(false))
        {
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: "The kill switch is still blocking all traffic and could not be lifted, so OnionHop cannot connect.",
                progress: 0);
            return;
        }

        StartupLogger.Write("OnionHopClient.ConnectAsync: Checking internet connectivity...");
        var connectivity = await InternetConnectivityProbe.CheckAsync(token).ConfigureAwait(false);
        if (connectivity.State == InternetConnectivityState.Offline)
        {
            RaiseLog($"Connect blocked: {connectivity.Reason}");
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: "No internet connection detected. Check your network and try again.",
                progress: 0);
            return;
        }

        if (connectivity.State == InternetConnectivityState.Unknown)
        {
            RaiseLog($"Internet check warning: {connectivity.Reason} Continuing connection attempt.");
        }

        _statusMessage = "Checking local Tor components...";
        _connectionProgress = Math.Max(_connectionProgress, 0.05);
        PublishStatus();

        StartupLogger.Write("OnionHopClient.ConnectAsync: Checking dependencies...");
        var effectiveTorEngine = ResolveEffectiveTorEngine(options);
        if (string.Equals(effectiveTorEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal) &&
            string.IsNullOrWhiteSpace(ResolveArtiPath()))
        {
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: "Arti engine selected, but no arti binary was found. Install arti, bundle it under the app's arti folder, or set ONIONHOP_ARTI_PATH.",
                progress: 0);
            RaiseLog("Arti engine selected, but no arti binary was found. Searched ONIONHOP_ARTI_PATH, bundled arti folder, runtime directory, and PATH.");
            return;
        }

        if (string.Equals(effectiveTorEngine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal) &&
            string.IsNullOrWhiteSpace(ResolveArtiHopPath()))
        {
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: "ArtiHop engine selected, but no artihop binary was found. Build it from github.com/center2055/ArtiHop, bundle it under the app's artihop folder, or set ONIONHOP_ARTIHOP_PATH.",
                progress: 0);
            RaiseLog("ArtiHop engine selected, but no artihop binary was found. Searched ONIONHOP_ARTIHOP_PATH, bundled artihop folder, runtime directory, and PATH.");
            return;
        }

        var requiresVpnDependencies = IsTunMode(options);
        // Arti and ArtiHop are self-contained SOCKS runtimes and do not need the Tor/PT dependency bundle.
        var dependenciesReady = IsArtiFamilyEngine(effectiveTorEngine) && !requiresVpnDependencies
            ? true
            : requiresVpnDependencies
                ? await EnsureDependenciesAsync(token).ConfigureAwait(false)
                : await EnsureTorDependenciesAsync(token).ConfigureAwait(false);
        if (!dependenciesReady)
        {
            StartupLogger.Write("OnionHopClient.ConnectAsync: Dependencies check failed!");
            var dependencyStatus = string.IsNullOrWhiteSpace(_dependencyDownloadStatus)
                ? "Failed to verify or download required components."
                : _dependencyDownloadStatus;
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: dependencyStatus,
                progress: 0);
            return;
        }
        StartupLogger.Write("OnionHopClient.ConnectAsync: Dependencies OK");

        var preferredSocksPort = NormalizePreferredProxyPort(options.PreferredSocksPort, DefaultSocksPort);
        _activeSocksPort = PortSelector.FindAvailablePort(preferredSocksPort, additionalAttempts: 30);
        if (_activeSocksPort != preferredSocksPort)
        {
            RaiseLog($"SOCKS port {preferredSocksPort} is busy. Using {_activeSocksPort}.");
        }

        var preferredHttpPort = NormalizePreferredProxyPort(options.PreferredHttpPort, DefaultHttpPort);
        _activeHttpPort = PortSelector.FindAvailablePort(
            preferredHttpPort,
            additionalAttempts: 30,
            excludedPorts: [_activeSocksPort]);
        if (_activeHttpPort != preferredHttpPort)
        {
            RaiseLog($"HTTP tunnel port {preferredHttpPort} is busy. Using {_activeHttpPort}.");
        }

        _activeDnsPort = null;
        _activeDnsBindAddress = null;
        var lanShareError = ResolveLanShare(options);
        _activeProxyBindAddress = options.AllowLanProxyAccess && _lanShareAddress == null ? "0.0.0.0" : "127.0.0.1";
        if (options.AllowLanProxyAccess && lanShareError == null)
        {
            RaiseLog(_lanShareAddress == null
                ? "LAN proxy access enabled: SOCKS/HTTP listeners will accept connections from local network interfaces."
                : $"LAN proxy access enabled on {_lanShareAddress} only: SOCKS/HTTP accept connections from that interface and this computer.");
        }

        if (options.OnionDnsProxyEnabled)
        {
            var dnsEndpoint = SelectOnionDnsEndpoint(out var attemptedDnsCandidates);
            if (dnsEndpoint.HasValue)
            {
                _activeDnsBindAddress = dnsEndpoint.Value.Address;
                _activeDnsPort = DefaultDnsPort;
                if (!string.Equals(_activeDnsBindAddress, "127.0.0.1", StringComparison.Ordinal))
                {
                    RaiseLog($"Onion DNS proxying: 127.0.0.1:{DefaultDnsPort} busy. Using {_activeDnsBindAddress}:{DefaultDnsPort}.");
                }
            }
            else
            {
                var attemptedList = attemptedDnsCandidates.Count == 0
                    ? "none"
                    : string.Join(", ", attemptedDnsCandidates);
                RaiseLog($"Onion DNS proxying requested, but all tested loopback candidates on TCP/UDP port 53 are busy ({attemptedList}). Continuing without DNS proxying.");
            }
        }

        var automaticConnectTimeout = options.UseTorBridges
            ? TorBridgeManager.IsAutomaticBridgeType(options.SelectedBridgeType)
                ? TimeSpan.FromSeconds(360)
                : TimeSpan.FromSeconds(240)
            : TimeSpan.FromSeconds(60);

        // Smart Connect fails each strategy fast so it can escalate to the next one. Because bridges
        // are now reachability-vetted before launch, a working strategy bootstraps in well under a
        // minute; a long per-strategy wait just delays the fallback that would actually connect. This
        // applies only when Smart Connect set it AND the user hasn't pinned an explicit timeout.
        if (options.SmartConnectAttemptTimeoutSeconds is > 0 and var attemptSeconds &&
            !options.ConnectionTimeoutSeconds.HasValue)
        {
            automaticConnectTimeout = TimeSpan.FromSeconds(attemptSeconds);
        }

        var connectTimeout = ResolveConnectTimeout(options.ConnectionTimeoutSeconds, automaticConnectTimeout);

        // A Smart Connect attempt's short budget stretches while Tor is visibly getting through (see
        // WatchAttemptDeadlineAsync). A timeout the user set stays exact.
        var progressAwareDeadline = connectTimeout.HasValue &&
                                    options.SmartConnectAttemptTimeoutSeconds is > 0 &&
                                    !options.ConnectionTimeoutSeconds.HasValue;
        if (progressAwareDeadline)
        {
            RaiseLog($"Connection timeout: {(int)connectTimeout!.Value.TotalSeconds}s, longer while Tor keeps making progress (up to {(int)ProgressingAttemptCap.TotalSeconds}s).");
        }
        else if (connectTimeout.HasValue)
        {
            RaiseLog($"Connection timeout: {(int)connectTimeout.Value.TotalSeconds}s.");
        }
        else
        {
            RaiseLog("Connection timeout disabled: waiting until bootstrap succeeds or user cancels.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var stopDeadlineWatch = new CancellationTokenSource();
        _bootstrapPercent = 0;
        _bootstrapSummary = null;
        _restartAttemptClock = false;
        if (progressAwareDeadline)
        {
            _ = WatchAttemptDeadlineAsync(connectTimeout!.Value, timeoutCts, stopDeadlineWatch.Token);
        }
        else if (connectTimeout.HasValue)
        {
            timeoutCts.CancelAfter(connectTimeout.Value);
        }

        _activeOptions = options;
        _snowflakeAmpHintShown = false;
        _lastReachableBridgeCount = 0;
        _sawTunIpv6AddressFailure = false;
        _tunIpv6FallbackApplied = false;
        lock (_bridgeFailureLock)
        {
            _totalTorProxyFailures = 0;
        }
        SetStatus(
            isConnecting: true,
            isConnected: false,
            isDisconnecting: false,
            connectionStatus: "Connecting...",
            statusMessage: "Starting Tor and bootstrapping network...",
            progress: 0.1);

        _currentIp = "Resolving...";
        PublishStatus();

        try
        {
            RenewTunnelCheckBaseline(options);

            if (lanShareError != null)
            {
                throw new InvalidOperationException(lanShareError);
            }

            var xrayTunCompatibilityProxyApplied = false;
            RaiseLog($"Connecting. Engine={ResolveEffectiveTorEngine(options)}, Mode={options.SelectedConnectionMode}, Hybrid={options.UseHybridRouting}, Exit={options.SelectedLocation}, Bridges={(options.UseTorBridges ? options.SelectedBridgeType : "off")}");

            // A crashed/killed earlier session can leave the OS proxy enabled and pointing at that
            // session's (now dead, per-session) ports, breaking all browsing - in TUN mode nothing
            // would ever correct it ("connected but no websites load"). Heal our own leftovers before
            // this connect; foreign proxies are never touched.
            ClearDeadSystemProxy();

            OnionHopConnectOptions resolvedOptions;
            FailedOutsideTor = false;
            try
            {
                resolvedOptions = await StartTorWithBridgeFallbackAsync(options, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (PinnedExitUnavailableException ex) when (!options.StrictManualExitNodeFingerprint)
            {
                // "Strict" is off, so the user allows another exit. Tor has no such fallback of its own
                // (StrictNodes does not apply to ExitNodes): start it again without the pinned relay.
                RaiseLog($"Note: {ex.Message}");
                await CleanupFailedBridgeAttemptAsync().ConfigureAwait(false);
                _bootstrapPercent = 0;
                _bootstrapSummary = null;
                _restartAttemptClock = true;
                resolvedOptions = await StartTorWithBridgeFallbackAsync(
                    options with { ExitNodeFingerprint = null }, timeoutCts.Token).ConfigureAwait(false);
            }

            FailedOutsideTor = true;
            _activeOptions = resolvedOptions;

            var allDnsOverTor = false;
            if (resolvedOptions.OnionDnsProxyEnabled)
            {
                if (ShouldManageOnionDnsInsideMacTun(resolvedOptions))
                {
                    RaiseLog(".onion DNS proxying will be managed by the macOS tunnel session.");
                }
                else if (_activeDnsPort == DefaultDnsPort && !string.IsNullOrWhiteSpace(_activeDnsBindAddress))
                {
                    // Full system-wide DNS-over-Tor only applies in Proxy Mode. In TUN/VPN mode the
                    // tunnel core (sing-box/xray) already hijacks and forces DNS through Tor, so an
                    // additional system-wide DNS rule would conflict with it.
                    //
                    // It must ALSO follow the system-proxy state: if the user pre-set the system proxy
                    // OFF, system traffic goes direct, so pinning all DNS to Tor's resolver would send
                    // lookups to a resolver the direct traffic can't reach -> ERR_NAME_NOT_RESOLVED and
                    // nothing loads. DNS and the proxy go together (both on or both off); we still keep
                    // the .onion rule so onion addresses resolve either way.
                    //
                    // "Local proxy only (manual apps)" scope NEVER touches the system proxy, so system
                    // traffic is always direct there -> full DNS-over-Tor must NOT be applied (otherwise
                    // every app's name resolution is pinned to Tor while its traffic stays direct, which
                    // is exactly the "network stops working for all programs" regression we are fixing).
                    //
                    // And not with bridges that are found by a name, see ShouldRouteAllDnsNow.
                    var systemProxyActive = UsesSystemProxyScope(resolvedOptions) && resolvedOptions.ApplySystemProxyOnConnect;
                    var routeAllDns = ShouldRouteAllDnsNow(resolvedOptions);
                    if (resolvedOptions.FullDnsOverTor && !routeAllDns && !IsTunMode(resolvedOptions) && !systemProxyActive)
                    {
                        RaiseLog("DNS leak protection is on but the system proxy is off, so system-wide DNS-over-Tor is not applied (it would break name resolution while traffic is direct). Turn the system proxy ON to route DNS through Tor too.");
                    }

                    _dnsRuleMayBeSet = true;
                    if (OperatingSystem.IsWindows() && !PlatformHelper.IsAdministrator())
                    {
                        var enabled = await _adminHelper.EnableOnionDnsProxyAsync(_activeDnsBindAddress!, routeAllDns).ConfigureAwait(false);
                        if (!enabled)
                        {
                            var reason = _adminHelper.LastFailure;
                            throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason)
                                ? "DNS-over-Tor could not be enabled by the privileged helper."
                                : $"DNS-over-Tor could not be enabled by the privileged helper: {reason}");
                        }

                        allDnsOverTor = routeAllDns;
                        RaiseLog(routeAllDns
                            ? $"Full DNS-over-Tor leak protection enabled (helper-managed, nameserver={_activeDnsBindAddress})."
                            : $".onion DNS proxying enabled (helper-managed, nameserver={_activeDnsBindAddress}).");
                    }
                    else
                    {
                        // Linux and macOS only have the rule for .onion.
                        allDnsOverTor = _onionDnsProxyService.Enable(_activeDnsBindAddress!, routeAllDns, RaiseLog)
                                        && routeAllDns && OperatingSystem.IsWindows();
                    }
                }
            }

            if (IsTunMode(resolvedOptions))
            {
                _connectionProgress = Math.Max(_connectionProgress, 0.9);
                _statusMessage = resolvedOptions.UseHybridRouting
                    ? "Tor is running. Starting Hybrid tunnel (web via Tor)..."
                    : "Tor is running. Starting VPN tunnel (all traffic via Tor)...";
                PublishStatus();

                await StartSingBoxVpnAsync(resolvedOptions, timeoutCts.Token).ConfigureAwait(false);
            }

            if (_activeHttpPort.HasValue)
            {
                await StartHttpProxyBridgeAsync(timeoutCts.Token).ConfigureAwait(false);
            }

            StartLanShareRelays();

            if (IsTunMode(resolvedOptions) &&
                string.Equals(_activeVpnCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal))
            {
                _proxyService.ApplyTorProxy(_activeSocksPort, _activeHttpPort, RaiseLog);
                xrayTunCompatibilityProxyApplied = true;
                RaiseLog(_activeHttpPort.HasValue
                    ? "xray compatibility mode: system HTTP/SOCKS proxy fallback enabled to ensure browser traffic uses Tor."
                    : "xray compatibility mode: system SOCKS proxy fallback enabled to ensure browser traffic uses Tor.");
            }

            if (IsLoopbackUpstreamProxyInFullTunnel(resolvedOptions))
            {
                RaiseLog(
                    $"Note: the upstream proxy ({resolvedOptions.UpstreamProxyHost}) runs on this machine, but TUN/VPN mode routes every " +
                    "other program through the tunnel - including that proxy - so its traffic is sent through Tor, which is itself trying " +
                    "to get out through the proxy, and the connection stalls. Use Proxy Mode with the upstream proxy, or switch to Hybrid " +
                    "routing and add the proxy application to the split-tunnelling bypass list.");
            }

            if (IsTunMode(resolvedOptions) && !_proxyService.IsApplied &&
                _proxyService.GetEnabledSystemProxy() is { } foreignProxy)
            {
                // Our own stale leftovers were healed at connect start, so this proxy is somebody
                // else's. The tunnel routes everything by itself; a system proxy pointing at a dead
                // or wrong endpoint is exactly the "connected but no websites load /
                // ERR_PROXY_CONNECTION_FAILED" report.
                RaiseLog($"Note: a system proxy is enabled ({foreignProxy}). TUN/VPN mode routes all traffic by itself and needs no proxy - " +
                         "if websites do not load, disable that proxy (and any manual proxy in your browser) and retry.");
            }

            // Hybrid routing is a deliberate privacy trade-off, and until now nothing said so on
            // connect: a user would run a leak test, see their real IP and their own country's
            // resolver, and reasonably conclude the app was broken. Proxy Mode has had a notice like
            // this for a while; hybrid needs one just as much.
            if (IsTunMode(resolvedOptions) && resolvedOptions.UseHybridRouting)
            {
                RaiseLog(
                    "Privacy notice (Hybrid routing): only the apps you listed go through Tor. Everything else connects " +
                    "directly with your real IP, so an IP or DNS leak test run in a browser you did not add will correctly " +
                    "show your real address and your own ISP or resolver. That is split tunnelling working as configured, " +
                    "not a fault. Lookups now follow the traffic: apps routed through Tor resolve over Tor, and apps left " +
                    "direct resolve directly. For a single result with no direct traffic at all, turn Split Tunneling off " +
                    "and use full-tunnel TUN/VPN mode.");
            }
            else if (IsTunMode(resolvedOptions) && OperatingSystem.IsWindows())
            {
                // The most likely explanation for #83: on Windows a connection keeps using the network
                // interface that owns its source address, so anything a program opened BEFORE the tunnel
                // came up stays outside it until it reconnects. Browsers keep connections to sites open
                // for minutes, so reloading an IP-check page can show the real address while the tunnel
                // is working perfectly for everything new.
                RaiseLog(
                    "Note: programs that were already online before the tunnel started can keep those existing connections " +
                    "outside Tor until they reconnect. Browsers hold connections open for minutes, so restart your browser " +
                    "after connecting to be sure every page goes through Tor.");
            }

            if (!IsTunMode(resolvedOptions))
            {
                if (UsesSystemProxyScope(resolvedOptions))
                {
                    if (resolvedOptions.ApplySystemProxyOnConnect)
                    {
                        var systemHttpPort = UsesSocksOnlySystemProxyScope(resolvedOptions) ? null : _activeHttpPort;
                        _proxyService.ApplyTorProxy(_activeSocksPort, systemHttpPort, RaiseLog);
                        if (systemHttpPort is null && _proxyService.IsApplied)
                        {
                            RaiseLog($"System proxy SOCKS browser/.onion mode enabled (socks={_activeProxyBindAddress}:{_activeSocksPort}).");
                        }
                    }
                    else
                    {
                        // User pre-set the system proxy to OFF for this connection; leave OS settings
                        // untouched. Apps pointed at the SOCKS port still go through Tor, and the
                        // Home "System proxy" toggle can flip it on live without reconnecting.
                        RaiseLog($"System proxy left OFF by preference; system traffic goes direct. Point apps at socks5://{_activeProxyBindAddress}:{_activeSocksPort} for Tor, or toggle System proxy ON from Home.");
                    }
                }
                else
                {
                    RaiseLog(BuildManualProxyHint(_activeProxyBindAddress, _activeSocksPort, _activeHttpPort));
                }

                RaiseLog(
                    "Privacy notice (Proxy Mode): the system proxy only routes proxy-aware app traffic through Tor. " +
                    "WebRTC, QUIC/HTTP3 (UDP), and apps that ignore the system proxy can still expose your real IP " +
                    "and are a common reason some geo-blocked or sanctioned sites fail to load. " +
                    (allDnsOverTor
                        ? "DNS is forced through Tor (DNS leak protection). "
                        : !resolvedOptions.FullDnsOverTor
                            ? "DNS may leak (DNS leak protection is off). "
                            : UsesSystemProxyScope(resolvedOptions) && resolvedOptions.ApplySystemProxyOnConnect
                                ? "DNS may leak (names that apps do not send through the proxy are looked up on your network). "
                                : "System DNS is left direct in this mode, so only apps pointed at the SOCKS port get Tor DNS (full DNS-over-Tor needs the system proxy ON). ") +
                    "For leak-free routing (no WebRTC/DNS/IP leaks), use TUN/VPN Mode (Admin), or disable WebRTC in your browser " +
                    "(Firefox: media.peerconnection.enabled=false; Chromium: a WebRTC-leak-prevent extension).");
            }

            _isConnected = true;
            // A direct lookup may have filled this in while connecting. It is not the exit's address.
            _currentIp = "Resolving...";
            // Clear the connecting flag here rather than only in the finally below. Everything after
            // this point (the IP refresh, the geo cache warm-up) runs with the connection already up,
            // and leaving both flags set meant a runtime that died in that window hit DisconnectAsync's
            // "busy connecting" guard and was silently ignored, stranding the UI on "Disconnecting..."
            // until the user clicked Disconnect (#81).
            _isConnecting = false;
            _connectionStatus = "Connected";
            _connectionProgress = 1;
            _statusMessage = IsTunMode(resolvedOptions)
                ? (resolvedOptions.UseHybridRouting
                    ? "Tor is running. Hybrid routing is active (browser via Tor)."
                    : xrayTunCompatibilityProxyApplied
                        ? "Tor is running. xray compatibility proxy is active (browser traffic via Tor)."
                    : "Tor is running. VPN tunnel is active (all traffic via Tor).")
                : UsesSystemProxyScope(resolvedOptions)
                    ? (_proxyService.IsApplied
                        ? "Tor is running. System proxy mode is active."
                        : "Tor is running. System proxy is off (apps can use the SOCKS port directly).")
                    : "Tor is running. Local proxy mode is active (configure apps manually).";
            PublishStatus();

            await RefreshIpAsync(updateStatusMessage: false, CancellationToken.None).ConfigureAwait(false);
            StartExitIpRetryIfUnknown();

            // Refresh the geo rule-set cache through Tor in the background (issue #68 follow-up):
            // raw.githubusercontent.com is blocked exactly where those rules matter most, so fetch
            // the .srs lists over the circuit we now have. The next TUN start then references them
            // as local files with no GitHub dependency.
            StartGeoRuleSetBackgroundRefresh(resolvedOptions);
            StartCircumventionSettingsBackgroundRefresh();

            // Publish the user's onion services now that Tor has a circuit. Tor holds these only for
            // the lifetime of the process, so this runs on every connect, re-using each saved key so
            // the address someone was already given keeps working (#77).
            await PublishOnionServicesAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var canceledByUser = token.IsCancellationRequested;
            int proxyFailures;
            lock (_bridgeFailureLock)
            {
                proxyFailures = _totalTorProxyFailures;
            }

            var canceledMessage = canceledByUser || !connectTimeout.HasValue
                ? "Connection canceled."
                : DescribeAttemptTimeout(
                    _bootstrapPercent,
                    _bootstrapSummary,
                    proxyFailures,
                    torPhases: string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineClassic, StringComparison.Ordinal));
            RaiseLog(canceledMessage);
            MaybeLogTransportBlockedHint();
            await DisconnectCoreAsync(disableStatusUpdate: true).ConfigureAwait(false);
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: canceledMessage,
                progress: 0);
        }
        catch (Exception ex)
        {
            PinnedExitUnavailable = ex is PinnedExitUnavailableException;
            RaiseLog($"Connect failed: {ex.Message}");
            await DisconnectCoreAsync(disableStatusUpdate: true).ConfigureAwait(false);
            SetStatus(
                isConnecting: false,
                isConnected: false,
                isDisconnecting: false,
                connectionStatus: "Disconnected",
                statusMessage: $"Failed to connect: {ex.Message}",
                progress: 0);
        }
        finally
        {
            stopDeadlineWatch.Cancel();
            _isConnecting = false;
            PublishStatus();
        }
    }

    // Smart Connect gives each attempt a short budget so a blocked transport fails fast. But once Tor
    // has finished a handshake through the transport (15% bootstrapped), the transport works and only
    // the download is slow, typical of Snowflake on a throttled network. Ending such an attempt at
    // its budget and moving on threw away the one route that was getting through. So past the budget
    // an attempt keeps going while its bootstrap still moves, up to a hard cap.
    private const int TransportGetsThroughPercent = 15;
    private static readonly TimeSpan ProgressStallWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProgressingAttemptCap = TimeSpan.FromMinutes(4);

    private async Task WatchAttemptDeadlineAsync(TimeSpan budget, CancellationTokenSource attempt, CancellationToken stop)
    {
        var started = DateTime.UtcNow;
        var lastPercent = 0;
        var lastProgressUtc = started;
        var extended = false;
        try
        {
            while (!attempt.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stop).ConfigureAwait(false);
                var now = DateTime.UtcNow;
                if (_restartAttemptClock)
                {
                    _restartAttemptClock = false;
                    started = now;
                    lastProgressUtc = now;
                }

                var percent = _bootstrapPercent;
                // Any change counts: a lower number means Tor started over (the automatic-bridge
                // fallback moving to its next transport), which is activity too.
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    lastProgressUtc = now;
                }

                var decision = DecideAttemptDeadline(now - started, budget, percent, now - lastProgressUtc);
                if (decision == AttemptDeadline.Continue)
                {
                    continue;
                }

                if (decision == AttemptDeadline.Extend)
                {
                    if (!extended)
                    {
                        extended = true;
                        RaiseLog($"Tor is getting through ({percent}% bootstrapped); giving this attempt more time while it keeps progressing.");
                    }

                    continue;
                }

                if (extended)
                {
                    RaiseLog($"Tor stopped making progress at {percent}%; ending this attempt.");
                }

                attempt.Cancel();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // The attempt finished (connected or failed) before its deadline.
        }
        catch (ObjectDisposedException)
        {
            // Same, raced with the attempt's cleanup.
        }
    }

    internal enum AttemptDeadline
    {
        Continue,
        Extend,
        End
    }

    internal static AttemptDeadline DecideAttemptDeadline(TimeSpan elapsed, TimeSpan budget, int bootstrapPercent, TimeSpan sinceLastProgress)
    {
        if (elapsed < budget)
        {
            return AttemptDeadline.Continue;
        }

        var gettingThrough = bootstrapPercent >= TransportGetsThroughPercent;
        return gettingThrough && sinceLastProgress < ProgressStallWindow && elapsed < ProgressingAttemptCap
            ? AttemptDeadline.Extend
            : AttemptDeadline.End;
    }

    public Task DisconnectAsync() => DisconnectAsync(force: false);

    /// <summary>
    /// Tears the connection down. The "busy connecting" guard exists so a user clicking Disconnect
    /// mid-connect cannot interleave with the connect sequence, but it must not apply when a runtime
    /// has just died underneath us: that call comes from a crash handler, and swallowing it left the
    /// app stuck showing "... stopped unexpectedly. Disconnecting..." forever (#81). Those callers
    /// pass <paramref name="force"/>.
    /// </summary>
    private async Task DisconnectAsync(bool force)
    {
        if (!force && _isConnecting)
        {
            return;
        }

        if (!_isConnected && !IsTorRuntimeRunning)
        {
            return;
        }

        _isDisconnecting = true;
        SetStatus(
            isConnecting: false,
            isConnected: _isConnected,
            isDisconnecting: true,
            connectionStatus: "Disconnecting...",
            statusMessage: "Stopping Tor...",
            progress: 0.2);

        await DisconnectCoreAsync(disableStatusUpdate: false).ConfigureAwait(false);
    }

    /// <summary>True while a kill switch block is up and waiting for the user to lift it.</summary>
    public bool IsKillSwitchHolding => _killSwitchHolding;

    /// <summary>
    /// Called when something the session depends on (the tunnel core, Tor, Arti) died underneath it,
    /// before the automatic teardown. With the kill switch on in full-tunnel mode this blocks all
    /// outbound traffic and keeps it blocked, since once the tunnel is gone everything would
    /// otherwise go straight out on the real connection. Does nothing when the kill switch does not
    /// apply or has already fired.
    /// </summary>
    private async Task TripKillSwitchIfEnabledAsync(string reason)
    {
        if (_killSwitchHolding || _isDisconnecting || !_isConnected || _activeOptions is not { } options
            || !IsTunMode(options) || !options.KillSwitchEnabled || options.UseHybridRouting)
        {
            return;
        }

        // Set first, so a teardown racing this call cannot lift the block it is about to raise.
        _killSwitchHolding = true;
        try
        {
            if (PlatformHelper.IsAdministrator() || OperatingSystem.IsMacOS())
            {
                _killSwitchService.EnableEmergencyBlock(RaiseLog);
            }
            else if (OperatingSystem.IsWindows())
            {
                // A helper that hangs or has just crashed still counts as connected here. The first
                // command finds out and drops it, and the second one then starts a new helper.
                if (!await _adminHelper.EnsureConnectedAsync().ConfigureAwait(false)
                    || !(await _adminHelper.EnableKillSwitchAsync().ConfigureAwait(false)
                         || (!_adminHelper.IsConnected && await _adminHelper.EnableKillSwitchAsync().ConfigureAwait(false))))
                {
                    _killSwitchHolding = false;
                    RaiseLog("Kill switch could not be enabled (admin helper unavailable).");
                    return;
                }
            }
            else
            {
                _killSwitchHolding = false;
                RaiseLog("Kill switch could not be enabled: elevated privileges are required.");
                return;
            }
        }
        catch (Exception ex)
        {
            _killSwitchHolding = false;
            RaiseLog($"Kill switch could not be enabled: {ex.Message}");
            return;
        }

        // Both ways of raising the block swallow their own errors, so confirm it is really there
        // before Home claims traffic is blocked. macOS is skipped: reading pf rules needs root.
        if (!OperatingSystem.IsMacOS() && !_killSwitchService.IsEmergencyBlockActive())
        {
            _killSwitchHolding = false;
            RaiseLog($"Kill switch could not be enabled after {reason}: the firewall rule did not take. " +
                     "Traffic is not blocked.");
            return;
        }

        RaiseLog($"Kill switch engaged because {reason}. All internet traffic stays blocked until you " +
                 "restore it on the Home page or connect again.");
        PublishStatus();
    }

    /// <summary>
    /// Lifts the kill switch block. Only the user decides this, by pressing "Restore internet" or by
    /// connecting again; nothing automatic calls it. Returns false when the block is still up.
    /// </summary>
    public Task<bool> ReleaseKillSwitchAsync() =>
        LiftKillSwitchAsync("Kill switch lifted.", "Kill switch lifted. Traffic is back to your normal connection.");

    /// <summary>The tunnel came back by itself (the IPv6 retry), so its traffic is covered again.</summary>
    private Task LiftKillSwitchAfterRecoveryAsync() => _killSwitchHolding
        ? LiftKillSwitchAsync("The tunnel is back, so the kill switch block was lifted.", statusMessage: null)
        : Task.CompletedTask;

    private async Task<bool> LiftKillSwitchAsync(string logLine, string? statusMessage)
    {
        var holding = _killSwitchHolding;
        var released = await Task.Run(async () =>
        {
            // A block this session raised is always taken down: detecting it needs root on macOS
            // (pfctl), so "not detected" is only trusted for blocks nobody here knows about.
            if (!holding && !_killSwitchService.IsEmergencyBlockActive())
            {
                return true;
            }

            if (PlatformHelper.IsAdministrator() || !OperatingSystem.IsWindows())
            {
                _killSwitchService.DisableEmergencyBlock(RaiseLog);
            }
            else
            {
                // The user asked for this, so starting the admin helper (a UAC prompt) is fine here.
                await _adminHelper.DisableKillSwitchAsync().ConfigureAwait(false);
            }

            return !_killSwitchService.IsEmergencyBlockActive();
        }).ConfigureAwait(false);

        if (released)
        {
            _killSwitchHolding = false;
            if (holding)
            {
                if (statusMessage != null)
                {
                    _statusMessage = statusMessage;
                }

                RaiseLog(logLine);
            }
        }
        else
        {
            RaiseLog("The kill switch block could not be removed. Try again, or restart the computer: the block " +
                     "is also cleared at the next system start.");
        }

        PublishStatus();
        return released;
    }

    /// <summary>
    /// A kill switch block outlives the app on purpose, so a restart can find one still up. Report it
    /// as holding, so the Home page offers to restore internet instead of connecting just failing.
    /// </summary>
    /// <summary>Tor-only mode (#94) needs Windows Firewall, so it exists on Windows only.</summary>
    public static bool IsTorOnlyModeAvailable => OperatingSystem.IsWindows();

    /// <summary>Whether Tor-only mode is on: Windows Firewall lets only Tor's programs out, connected or not.</summary>
    public static bool IsTorOnlyModeOn => TorOnlyFirewall.IsOn;

    /// <summary>
    /// Turns Tor-only mode on or off through Windows Firewall, which needs administrator rights:
    /// directly when OnionHop runs elevated, else through the administrator helper (UAC prompt).
    /// </summary>
    public async Task<(bool Success, string Message)> SetTorOnlyModeAsync(bool on)
    {
        if (!IsTorOnlyModeAvailable)
        {
            return (false, "Tor-only mode is only available on Windows.");
        }

        if (on)
        {
            // Tor and its transports run from a copy in the user's folder, made on the first connect.
            // Make it now, so the programs that get rules exist.
            await EnsureTorDependenciesAsync().ConfigureAwait(false);
        }

        var programs = CollectTorOnlyPrograms();
        if (on && !programs.Any(path => string.Equals(Path.GetFileName(path), "tor.exe", StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "Tor was not found in OnionHop's folders, so Tor-only mode would block it too.");
        }

        if (WindowsAdmin.IsAdministrator())
        {
            return await Task.Run(() => on
                ? TorOnlyFirewall.Enable(programs, RaiseLog)
                : TorOnlyFirewall.Disable(RaiseLog)).ConfigureAwait(false);
        }

        var (success, message) = await _adminHelper.SetTorOnlyModeAsync(on, programs).ConfigureAwait(false);
        RaiseLog(success
            ? (on ? "Tor-only mode on: only Tor's programs can reach the internet, also while disconnected." : "Tor-only mode off.")
            : $"Tor-only mode could not be turned {(on ? "on" : "off")}: {message}");
        return (success, success ? (on ? "Tor-only mode is on." : "Tor-only mode is off.") : message);
    }

    /// <summary>
    /// Turns Tor-only mode off from an elevated process without a client: the uninstaller runs this,
    /// so removing OnionHop never leaves the firewall blocking everything but programs that are gone.
    /// Does nothing when the mode is off.
    /// </summary>
    public static (bool Success, string Message) TurnOffTorOnlyModeElevated(Action<string> log) =>
        OperatingSystem.IsWindows()
            ? TorOnlyFirewall.Disable(log)
            : (true, "Tor-only mode is only available on Windows.");

    /// <summary>OnionHop's own programs that Tor-only mode lets out, as they exist now.</summary>
    internal IReadOnlyList<string> CollectTorOnlyPrograms()
    {
        var roots = new[] { AppContext.BaseDirectory, _baseDir };
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            candidates.Add(Environment.ProcessPath);
        }

        foreach (var root in roots)
        {
            foreach (var name in TorOnlyFirewall.AllowedProgramNames)
            {
                candidates.Add(Path.Combine(root, name));
                candidates.Add(Path.Combine(root, "tor", name));
                candidates.Add(Path.Combine(root, "tor", "pluggable_transports", name));
                candidates.Add(Path.Combine(root, "arti", name));
                candidates.Add(Path.Combine(root, "artihop", name));
            }
        }

        return TorOnlyFirewall.FilterAllowedPrograms(candidates, roots);
    }

    public async Task DetectKillSwitchLeftOnAsync()
    {
        if (_killSwitchHolding || _isConnected || _isConnecting)
        {
            return;
        }

        var active = await Task.Run(() => _killSwitchService.IsEmergencyBlockActive()).ConfigureAwait(false);
        if (active && !_killSwitchHolding && !_isConnected && !_isConnecting)
        {
            _killSwitchHolding = true;
            RaiseLog("The kill switch from an earlier session is still blocking all internet traffic.");
            PublishStatus();
        }
    }

    // Shown on Home. The app has them in all its languages (RuntimeStatusResourceMap).
    public const string DnsRuleLeftMessage =
        "A DNS rule left by an earlier session keeps programs from finding websites. " +
        "Press Connect and allow the Windows permission prompt, and OnionHop removes it.";
    public const string DnsRuleRemovedMessage =
        "Removed a DNS rule that an earlier session had left behind. Name lookups work again.";
    public const string TunnelLeftMessage =
        "The administrator helper stopped, and its tunnel may still be running. If no website opens, " +
        "press Connect and allow the Windows permission prompt, and OnionHop ends it.";

    /// <summary>
    /// Ends a tunnel that ran on after its helper had crashed. This brings up a permission prompt, so it is
    /// for the moment in which the user presses Connect.
    /// </summary>
    public async Task EndLeftoverTunnelAsync()
    {
        if (_tunnelLeft && await _adminHelper.StopVpnAsync(alsoLeftover: true).ConfigureAwait(false))
        {
            _tunnelLeft = false;
        }
    }

    /// <summary>
    /// Removes the DNS rule of a session that ended in a crash or a power cut. As long as it is there,
    /// no program on this computer can look up a name, because the Tor it points to is gone. Without
    /// <paramref name="mayAskForPermission"/> this only uses the administrator rights that are there.
    /// Returns true when the rule is still there.
    /// </summary>
    public async Task<bool> RemoveLeftoverDnsRuleAsync(bool mayAskForPermission)
    {
        if (_isConnected || _isConnecting || !await Task.Run(_onionDnsProxyService.IsRuleLeftOver).ConfigureAwait(false))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows() || PlatformHelper.IsAdministrator())
        {
            await Task.Run(() => _onionDnsProxyService.Disable(RaiseLog)).ConfigureAwait(false);
        }
        else
        {
            _ = mayAskForPermission
                ? await _adminHelper.DisableOnionDnsProxyAsync().ConfigureAwait(false)
                : await _adminHelper.DisableOnionDnsProxyIfAvailableAsync().ConfigureAwait(false);
        }

        var isLeft = await Task.Run(_onionDnsProxyService.IsRuleLeftOver).ConfigureAwait(false);
        if (_isConnected || _isConnecting)
        {
            return false;
        }

        _statusMessage = isLeft ? DnsRuleLeftMessage : DnsRuleRemovedMessage;
        RaiseLog(_statusMessage);
        PublishStatus();
        return isLeft;
    }

    /// <summary>
    /// Clears the system proxy of a session that ended in a crash or a power cut (Windows). As long as it is
    /// set, no browser can open a website, because the Tor it points to is gone.
    /// </summary>
    public void ClearLeftoverSystemProxy()
    {
        if (!_isConnected && !_isConnecting)
        {
            ClearDeadSystemProxy();
        }
    }

    /// <summary>
    /// Ends the tunnel of an OnionHop with administrator rights that crashed (Windows). Tor is gone by then,
    /// so the whole computer is offline while it runs. With <paramref name="killSwitch"/> the block of the
    /// kill switch takes its place, so nothing gets out until the user restores the internet or connects.
    /// </summary>
    public void EndTunnelLeftByCrash(bool killSwitch)
    {
        if (!OperatingSystem.IsWindows() || _isConnected || _isConnecting)
        {
            return;
        }

        if (!PlatformHelper.IsAdministrator())
        {
            if (WindowsLeftoverTunnel.FindCores().Count > 0 && WindowsLeftoverTunnel.HasAdapter(VpnService.TunInterfaceName))
            {
                // Connect ends it, with the permission of the user.
                _tunnelLeft = true;
                _statusMessage = TunnelLeftMessage;
                RaiseLog(_statusMessage);
                PublishStatus();
            }

            return;
        }

        var cores = VpnService.FindLeftoverCores(_baseDir);
        if (cores.Count == 0)
        {
            return;
        }

        if (killSwitch)
        {
            _killSwitchHolding = true;
            _killSwitchService.EnableEmergencyBlock(RaiseLog);
            _killSwitchHolding = _killSwitchService.IsEmergencyBlockActive();
        }

        foreach (var core in cores)
        {
            using (core)
            {
                try
                {
                    core.Kill(entireProcessTree: true);
                    core.WaitForExit(3000);
                    RaiseLog("Ended a tunnel that was left running by an earlier session.");
                }
                catch (Exception ex)
                {
                    RaiseLog($"A tunnel left by an earlier session could not be ended: {ex.Message}");
                }
            }
        }

        PublishStatus();
    }

    /// <summary>
    /// For the installer and the uninstaller, which have administrator rights, once OnionHop is closed:
    /// removes what a crashed session can leave in the settings of Windows. With <paramref name="everything"/>
    /// (an uninstall) also what is there on purpose, because nobody would be there to remove it later.
    /// </summary>
    public void RemoveLeftovers(bool everything)
    {
        if (!OperatingSystem.IsWindows() || !PlatformHelper.IsAdministrator())
        {
            return;
        }

        ClearLeftoverSystemProxy();
        _onionDnsProxyService.Disable(RaiseLog);
        if (everything)
        {
            EndTunnelLeftByCrash(killSwitch: false);
            _killSwitchService.DisableEmergencyBlock(RaiseLog);
        }
    }

    // The proxy of another OnionHop that is connected stays: without it, traffic would go out directly there.
    private void ClearDeadSystemProxy()
    {
        try
        {
            if (WindowsProxyService.IsDeadOnionHopProxy(_proxyService.GetEnabledSystemProxy()))
            {
                _proxyService.ClearStaleTorProxy(RaiseLog);
            }
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Could not look for a leftover system proxy: {ex.Message}");
        }
    }

    /// <summary>
    /// True when the system proxy is currently pointed at Tor.
    /// </summary>
    public bool IsSystemProxyEnabled => _proxyService.IsApplied;

    /// <summary>
    /// Proxy Mode protects traffic only while the OS proxy actually points at Tor, and that setting
    /// can be reset underneath us by Windows, another VPN, a cleanup tool or a browser. Nothing
    /// noticed, because "applied" was only ever our own in-memory flag: the toggle still read ON
    /// while traffic left directly with the user's real IP, and the workaround people found was
    /// turning the toggle off and on again (tester report). Called periodically while connected.
    /// </summary>
    public void VerifySystemProxyStillApplied()
    {
        if (!_isConnected || _isConnecting || _isDisconnecting)
        {
            return;
        }

        var options = _activeOptions;
        if (options == null || IsTunMode(options) || !UsesSystemProxyScope(options) || !_proxyService.IsApplied)
        {
            return;
        }

        try
        {
            var httpPort = UsesSocksOnlySystemProxyScope(options) ? null : _activeHttpPort;
            lock (_proxyRestoreLock)
            {
                _proxyService.ReapplyIfLost(_activeSocksPort, httpPort, RaiseLog);
            }
        }
        catch
        {
            // A watchdog must never be the thing that breaks a working session.
        }
    }

    /// <summary>
    /// Puts back the proxy setting from before the session. This comes first whenever a session or the app
    /// ends: a system that shuts down kills the app after a few seconds, however far it got with stopping
    /// Tor. Several threads may call it at once then.
    /// </summary>
    public void RestoreSystemProxy()
    {
        try
        {
            lock (_proxyRestoreLock)
            {
                if (_proxyService.IsApplied)
                {
                    _proxyService.RestorePreviousProxy(RaiseLog);
                }
            }
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Failed to restore the system proxy: {ex.Message}");
            RaiseLog($"Could not restore the system proxy: {ex.Message}");
        }
    }

    /// <summary>
    /// True when the system proxy can be toggled independently of the Tor connection,
    /// i.e. we are connected in a Proxy-Mode system scope (not TUN, not local-only).
    /// </summary>
    public bool CanToggleSystemProxy =>
        _isConnected &&
        !_isDisconnecting &&
        IsTorRuntimeRunning &&
        _activeOptions is { } options &&
        !IsTunMode(options) &&
        UsesSystemProxyScope(options);

    /// <summary>
    /// Turn the system proxy on/off WITHOUT stopping Tor. This lets the user temporarily
    /// route system traffic directly (e.g. to use a separate VPN) while keeping the Tor
    /// circuit alive; apps pointed straight at the SOCKS port keep working either way.
    /// </summary>
    public bool SetSystemProxyEnabled(bool enable)
    {
        if (_activeOptions is not { } options || !_isConnected || _isDisconnecting || !IsTorRuntimeRunning)
        {
            return false;
        }

        if (IsTunMode(options) || !UsesSystemProxyScope(options))
        {
            // Nothing to toggle: TUN mode captures traffic at the OS layer, and local-only
            // scope never installs a system proxy in the first place.
            return false;
        }

        bool changed;
        lock (_proxyRestoreLock)
        {
            if (enable && (!_isConnected || _isDisconnecting))
            {
                // The session ended while this waited, and nobody would restore the proxy any more.
                return false;
            }

            changed = _proxyService.IsApplied != enable;
            if (changed && enable)
            {
                var systemHttpPort = UsesSocksOnlySystemProxyScope(options) ? null : _activeHttpPort;
                _proxyService.ApplyTorProxy(_activeSocksPort, systemHttpPort, RaiseLog);
            }
            else if (changed)
            {
                _proxyService.RestorePreviousProxy(RaiseLog);
            }
        }

        if (changed && enable)
        {
            // Re-apply DNS-over-Tor together with the proxy so name resolution and traffic stay
            // consistent.
            _ = ApplyOnionDnsProxyAsync();
            if (_proxyService.IsApplied)
            {
                RaiseLog("System proxy re-enabled: programs that use it go through Tor again (Tor stayed connected).");
            }
        }
        else if (changed)
        {
            // Critical: also lift the system-wide DNS-over-Tor rule. Otherwise DNS stays pinned to
            // Tor's resolver while traffic goes direct (or via a separate VPN), which breaks name
            // resolution entirely ("no site loads"). DNS follows the proxy state.
            _ = RemoveDnsRuleAsync();
            RaiseLog("System proxy disabled while Tor stays connected: system traffic and DNS now go direct. " +
                     $"Apps pointed at SOCKS 127.0.0.1:{_activeSocksPort} (or HTTP {_activeHttpPort?.ToString() ?? "off"}) still use Tor.");
        }

        PublishStatus();
        return true;
    }

    // Applies the system-wide DNS-over-Tor rule for the active connection (mirrors the connect-time
    // logic). Used when (re)enabling the system proxy so DNS routing tracks the proxy state.
    private async Task ApplyOnionDnsProxyAsync()
    {
        if (_activeOptions is not { } options || !options.OnionDnsProxyEnabled)
        {
            return;
        }

        if (ShouldManageOnionDnsInsideMacTun(options) ||
            _activeDnsPort != DefaultDnsPort ||
            string.IsNullOrWhiteSpace(_activeDnsBindAddress))
        {
            return;
        }

        var routeAllDns = ShouldRouteAllDnsNow(options with { ApplySystemProxyOnConnect = true });
        _dnsRuleMayBeSet = true;
        try
        {
            var enabled = OperatingSystem.IsWindows() && !PlatformHelper.IsAdministrator()
                ? await _adminHelper.EnableOnionDnsProxyAsync(_activeDnsBindAddress!, routeAllDns).ConfigureAwait(false)
                : _onionDnsProxyService.Enable(_activeDnsBindAddress!, routeAllDns, RaiseLog);
            if (!enabled && routeAllDns && OperatingSystem.IsWindows())
            {
                RaiseLog("WARNING: DNS leak protection could not be switched on again. Programs that look up names themselves ask your " +
                         $"network's DNS until you connect again. {_adminHelper.LastFailure}".TrimEnd());
            }
        }
        catch (Exception ex)
        {
            RaiseLog($"DNS-over-Tor re-enable failed: {ex.Message}");
        }
    }

    private async Task RemoveDnsRuleAsync()
    {
        if (!_dnsRuleMayBeSet)
        {
            return;
        }

        _dnsRuleMayBeSet = false;
        try
        {
            if (OperatingSystem.IsWindows() && !PlatformHelper.IsAdministrator())
            {
                if (!await _adminHelper.DisableOnionDnsProxyIfAvailableAsync().ConfigureAwait(false))
                {
                    _dnsRuleMayBeSet = true;
                }
            }
            else
            {
                _onionDnsProxyService.Disable(RaiseLog);
            }
        }
        catch (Exception ex)
        {
            RaiseLog($"DNS-over-Tor disable failed: {ex.Message}");
        }
    }

    // --- Snowflake proxy (volunteer / "act as a Snowflake bridge") ----------------------------
    // Donor-side and fully independent of the user's own Tor connection: it relays other (censored)
    // users' traffic into Tor over WebRTC. Can run whether or not OnionHop itself is connected.

    public bool IsSnowflakeProxyRunning => _snowflakeProxyService.IsRunning;

    public SnowflakeProxyStatus GetSnowflakeProxyStatus() => _snowflakeProxyService.CurrentStatus();

    public async Task<bool> StartSnowflakeProxyAsync(uint capacity, CancellationToken token = default)
    {
        if (_snowflakeProxyService.IsRunning)
        {
            return true;
        }

        var proxyPath = ResolveSnowflakeProxyPath();
        if (string.IsNullOrWhiteSpace(proxyPath))
        {
            RaiseLog("Snowflake proxy binary was not found. Build it (download-deps.ps1 with the Go toolchain), bundle it under the app's snowflake folder, or set ONIONHOP_SNOWFLAKE_PROXY_PATH.");
            return false;
        }

        try
        {
            await _snowflakeProxyService.StartAsync(new SnowflakeProxyConfig
            {
                ProxyPath = proxyPath,
                Capacity = capacity,
                SummaryIntervalSeconds = 60,
                WorkingDirectory = Path.GetDirectoryName(proxyPath)
            }, token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            RaiseLog($"Failed to start the Snowflake proxy: {ex.Message}");
            return false;
        }
    }

    public void StopSnowflakeProxy()
    {
        _snowflakeProxyService.Stop();
    }

    private void OnSnowflakeProxyStatusChanged(object? sender, SnowflakeProxyStatus status)
    {
        SnowflakeProxyStatusUpdated?.Invoke(this, status);
    }

    private string? ResolveSnowflakeProxyPath()
    {
        var envPath = Environment.GetEnvironmentVariable("ONIONHOP_SNOWFLAKE_PROXY_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        var candidates = new[]
        {
            Path.Combine(_baseDir, "snowflake", PlatformHelper.SnowflakeProxyBinaryName),
            Path.Combine(AppContext.BaseDirectory, "snowflake", PlatformHelper.SnowflakeProxyBinaryName),
            Path.Combine(AppContext.BaseDirectory, PlatformHelper.SnowflakeProxyBinaryName)
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return PlatformHelper.IsCommandAvailable(PlatformHelper.SnowflakeProxyBinaryName)
            ? PlatformHelper.SnowflakeProxyBinaryName
            : null;
    }

    private string? ResolveDnsttClientPath()
    {
        var envPath = Environment.GetEnvironmentVariable("ONIONHOP_DNSTT_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        var name = PlatformHelper.DnsttClientBinaryName;
        var candidates = new[]
        {
            Path.Combine(_baseDir, "tor", "pluggable_transports", name),
            Path.Combine(AppContext.BaseDirectory, "tor", "pluggable_transports", name),
            Path.Combine(_baseDir, "tor", name),
            Path.Combine(AppContext.BaseDirectory, name)
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return PlatformHelper.IsCommandAvailable(name) ? name : null;
    }

    /// <summary>
    /// dnstt is a local forwarder, not a Tor pluggable transport. For each dnstt bridge line, start a
    /// dnstt-client tunnel on a local port and replace the line with a vanilla Bridge pointing at that
    /// port; non-dnstt lines pass through unchanged. Forwarders are torn down in StopTorProcess.
    /// </summary>
    private async Task<IReadOnlyList<string>> StartDnsttForwardersAsync(IReadOnlyList<string> bridgeLines, CancellationToken token)
    {
        _dnsttForwarder.StopAll();

        if (bridgeLines.Count == 0 || bridgeLines.All(line => DnsttForwarderService.TryParse(line) == null))
        {
            return bridgeLines;
        }

        var exePath = ResolveDnsttClientPath();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            // dnstt bridges were selected but no dnstt-client binary is bundled/available for this
            // platform. Log it once clearly (rather than once per bridge) and drop the dnstt lines so
            // any non-dnstt bridges in the set can still be used. download-deps.(ps1|sh) builds it.
            var depsScript = OperatingSystem.IsWindows() ? "download-deps.ps1" : "download-deps.sh";
            RaiseLog($"dnstt bridges were selected but no dnstt-client binary is available on this platform. Build/bundle it with {depsScript} or set ONIONHOP_DNSTT_PATH. Ignoring dnstt bridges for this connection.");
            var nonDnstt = bridgeLines.Where(line => DnsttForwarderService.TryParse(line) == null).ToList();
            return nonDnstt;
        }

        var result = new List<string>(bridgeLines.Count);
        var usedPorts = new List<int> { _activeSocksPort };
        if (_activeDnsPort.HasValue)
        {
            usedPorts.Add(_activeDnsPort.Value);
        }

        var nextPreferred = 8000;

        foreach (var line in bridgeLines)
        {
            token.ThrowIfCancellationRequested();
            var bridge = DnsttForwarderService.TryParse(line);
            if (bridge == null)
            {
                result.Add(line);
                continue;
            }

            var port = PortSelector.FindAvailablePort(nextPreferred, 50, usedPorts);
            usedPorts.Add(port);
            nextPreferred = port + 1;

            if (!_dnsttForwarder.Start(exePath, bridge, port))
            {
                RaiseLog($"Skipping dnstt bridge (domain {bridge.Domain}); the dnstt-client forwarder did not start.");
                continue;
            }

            // dnstt-client opens its local listener right away; wait for it before pointing Tor at it.
            if (!await WaitForSocksPortReadyAsync(port, token, 8000).ConfigureAwait(false))
            {
                RaiseLog($"dnstt forwarder for {bridge.Domain} did not open 127.0.0.1:{port} in time; skipping.");
                continue;
            }

            result.Add($"127.0.0.1:{port} {bridge.Fingerprint}");
        }

        return result;
    }

    /// <summary>
    /// Full-tunnel TUN mode promises that everything leaves through Tor, but the IP shown on Home is
    /// fetched through Tor's SOCKS port and so is a Tor exit no matter what the tunnel is doing. This
    /// asks the question the user actually cares about: does a new connection from this computer,
    /// made the way any browser would make one, come out through Tor? If it still comes out with the
    /// address the machine had before connecting, the tunnel is not carrying traffic (#83).
    ///
    /// The app's own sockets are routed like every other program's on every platform (OnionHop is
    /// deliberately not in the tunnel's direct list, and nothing excludes it by user id), which is
    /// what makes a "leaking" verdict trustworthy.
    /// </summary>
    private int _linuxFirewallHintLogged;

    /// <summary>
    /// On Linux the Mixed and System stacks hand TCP to the kernel through the tunnel interface, and
    /// a firewall that denies incoming traffic by default (ufw, firewalld) drops it there: DNS still
    /// resolves, but no connection gets through, and the tunnel check times out (#97). Say so once
    /// per connect when the check cannot get through with one of those stacks.
    /// </summary>
    private void LogLinuxFirewallHintOnce(OnionHopConnectOptions options)
    {
        if (!TunStackNeedsFirewallRule(OperatingSystem.IsLinux(), options.TunCoreMode, options.TunStackMode)
            || Interlocked.Exchange(ref _linuxFirewallHintLogged, 1) == 1)
        {
            return;
        }

        RaiseLog("If nothing loads in TUN mode: with the Mixed or System TUN stack, a firewall such as ufw or firewalld " +
                 "drops the tunnel's connections. Set the TUN stack to gVisor (Settings, or --tun-stack gvisor), " +
                 "or allow incoming traffic on the tunnel interface, e.g. `sudo ufw allow in on OnionHop`.");
    }

    internal static bool TunStackNeedsFirewallRule(bool linux, string? tunCoreMode, string? tunStackMode) =>
        linux
        && !string.Equals(tunCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.OrdinalIgnoreCase)
        && TorLogHelper.NormalizeTunStackModeForSingBox(tunStackMode, linux) != "gvisor";

    private async Task VerifyTunnelCarriesTrafficAsync(bool force)
    {
        var options = _activeOptions;
        if (!_isConnected || options == null || !IsTunMode(options) || options.UseHybridRouting)
        {
            return;
        }

        if (!force && DateTime.UtcNow - _lastTunnelCheckUtc < TunnelRecheckInterval)
        {
            return;
        }

        if (Interlocked.Exchange(ref _tunnelCheckRunning, 1) == 1)
        {
            return;
        }

        try
        {
            _lastTunnelCheckUtc = DateTime.UtcNow;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var seen = await IpLookupService.TryFetchIpOverFreshConnectionAsync(RaiseLog, cts.Token).ConfigureAwait(false);
            if (!_isConnected || _isDisconnecting)
            {
                return;
            }

            var baseline = DirectIp.Ip;
            var verdict = TunnelCheckVerdict(baseline, _lastOwnIp, seen);

            // A bypass rule (site, IP range, country or category) sends some destinations direct on
            // purpose, and the lookup service can be one of them: a country rule for the US covers
            // most of these services. Coming back with the real IP is then expected, not a leak, so
            // it must not raise the red "not protected" banner.
            var explainedByRules = verdict == TunnelCheckState.Leaking && HasDirectRoutingRules(options);
            if (explainedByRules)
            {
                verdict = TunnelCheckState.Unverifiable;
            }

            var changed = verdict != _tunnelCheck;
            _tunnelCheck = verdict;

            if (changed)
            {
                RaiseLog(verdict switch
                {
                    TunnelCheckState.Verified =>
                        $"Tunnel check passed: a new connection from this computer left through Tor ({seen}).",
                    TunnelCheckState.Leaking =>
                        "WARNING: tunnel check FAILED. A new connection from this computer left with your real IP instead of " +
                        "going through Tor, so your traffic is NOT protected even though Tor is running. Check the Sing-box or " +
                        "Xray tab under Logs for routing errors. Do not rely on this connection for anything sensitive until this passes.",
                    _ when explainedByRules =>
                        "Tunnel check inconclusive: the test connection went out directly, but your routing rules send some " +
                        "destinations direct on purpose and the test service may be one of them.",
                    _ => baseline == null
                        ? "Tunnel check skipped: OnionHop had not seen this computer's own IP shortly before connecting, so there is nothing to compare against."
                        : "Tunnel check could not complete (the lookup failed). It will retry."
                });
                if (verdict == TunnelCheckState.Unverifiable && !explainedByRules && baseline != null)
                {
                    LogLinuxFirewallHintOnce(options);
                }

                PublishStatus();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RaiseLog($"Tunnel check failed to run: {ex.Message}");
            LogLinuxFirewallHintOnce(options);
        }
        finally
        {
            Interlocked.Exchange(ref _tunnelCheckRunning, 0);
        }
    }

    /// <summary>
    /// The verdict only claims "leaking" when a fresh connection came out with exactly the address
    /// seen before connecting, which cannot happen if the tunnel carried it. Anything it cannot
    /// compare fairly - no baseline, a failed lookup, or an IPv4 baseline against an IPv6 answer - is
    /// reported as unverifiable rather than guessed, so the warning never fires on a technicality.
    /// </summary>
    internal static TunnelCheckState TunnelCheckVerdict(string? baselineIp, string? lastOwnIp, string? seenIp)
    {
        var verdict = TunnelCheckVerdict(baselineIp, seenIp);
        return verdict == TunnelCheckState.Unverifiable && TunnelCheckVerdict(lastOwnIp, seenIp) == TunnelCheckState.Leaking
            ? TunnelCheckState.Leaking
            : verdict;
    }

    internal static TunnelCheckState TunnelCheckVerdict(string? baselineIp, string? seenIp)
    {
        if (!IPAddress.TryParse(baselineIp?.Trim(), out var baseline)
            || !IPAddress.TryParse(seenIp?.Trim(), out var seen))
        {
            return TunnelCheckState.Unverifiable;
        }

        if (baseline.AddressFamily != seen.AddressFamily)
        {
            return TunnelCheckState.Unverifiable;
        }

        return baseline.Equals(seen) ? TunnelCheckState.Leaking : TunnelCheckState.Verified;
    }

    /// <summary>True when the user has rules that send some traffic around Tor even in full tunnel.</summary>
    internal static bool HasDirectRoutingRules(OnionHopConnectOptions options) =>
        !string.IsNullOrWhiteSpace(options.BypassRoutingRules)
        || !string.IsNullOrWhiteSpace(options.BypassCountries)
        || !string.IsNullOrWhiteSpace(options.BypassSiteCategories);

    private static readonly string? UserProfileDirectory = GetUserProfileDirectory();

    private static string? GetUserProfileDirectory()
    {
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrWhiteSpace(profile) ? null : profile.TrimEnd('\\', '/');
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Replace the user's profile directory in a log line with a placeholder. Nearly every path OnionHop
    /// logs lives under it (data directory, Tor, transports), and on most machines that directory is
    /// named after the person: "C:\Users\Jane Doe\...". Those logs get pasted into public issues.
    /// Paths are logged plain, JSON-escaped and with forward slashes, so all three spellings are covered.
    /// </summary>
    internal static string ScrubPersonalPaths(string message, string? profileDirectory)
    {
        if (string.IsNullOrEmpty(message) || string.IsNullOrEmpty(profileDirectory) || profileDirectory.Length < 4)
        {
            return message;
        }

        var placeholder = profileDirectory.Contains('\\') ? "%USERPROFILE%" : "~";
        var escaped = profileDirectory.Replace("\\", "\\\\", StringComparison.Ordinal);
        var forward = profileDirectory.Replace('\\', '/');

        // Longest first, so the escaped spelling is not half-replaced by the plain one.
        foreach (var spelling in new[] { escaped, profileDirectory, forward }.Distinct().OrderByDescending(s => s.Length))
        {
            message = message.Replace(spelling, placeholder, StringComparison.OrdinalIgnoreCase);
        }

        return message;
    }

    /// <summary>
    /// Users are asked to paste their logs into public GitHub issues, and the direct IP check used to
    /// write their real address into them in full. Keep enough to tell networks apart when debugging
    /// ("91.236.x.x"), drop the part that identifies the connection.
    /// </summary>
    internal static string MaskIpForLog(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip.Trim(), out var address))
        {
            return ip ?? string.Empty;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var octets = address.ToString().Split('.');
            return $"{octets[0]}.{octets[1]}.x.x";
        }

        var groups = address.ToString().Split(':');
        return groups.Length >= 2 ? $"{groups[0]}:{groups[1]}:x:x" : "x:x";
    }

    public async Task RefreshIpAsync(bool updateStatusMessage, CancellationToken token)
    {
        if (_killSwitchHolding && !_isConnected)
        {
            // Nothing gets out while the kill switch holds, so a lookup could only fail and log it.
            return;
        }

        var torFirst = _isConnected && IsTorRuntimeRunning;
        RaiseLog($"IP check: torFirst={torFirst}, isConnected={_isConnected}, runtime={_activeTorEngine}, runtimeRunning={IsTorRuntimeRunning}, socksPort={_activeSocksPort}");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(18));

        try
        {
            string? ip = null;

            if (torFirst)
            {
                // The SOCKS lookup below only proves Tor works. Whether the rest of the machine goes
                // through it is a separate question, re-asked here on its own schedule (#83).
                _ = VerifyTunnelCarriesTrafficAsync(force: updateStatusMessage);

                ip = await IpLookupService.TryFetchTorExitIpAsync(_activeSocksPort, RaiseLog, cts.Token).ConfigureAwait(false);
                RaiseLog($"IP check via SOCKS: result='{ip}'");
                if (!string.IsNullOrWhiteSpace(ip))
                {
                    _currentIp = ip;
                    if (updateStatusMessage)
                    {
                        _statusMessage = "Tor exit IP refreshed.";
                    }
                    PublishStatus();
                    return;
                }

                if (!IPAddress.TryParse(_currentIp?.Trim(), out _))
                {
                    _currentIp = "--.--.--.--";
                }
                if (updateStatusMessage)
                {
                    _statusMessage = "Unable to refresh Tor exit IP right now.";
                }
                PublishStatus();
                return;
            }

            ip = await LookUpDirectIpAsync(RaiseLog, cts.Token).ConfigureAwait(false);
            RaiseLog($"IP check via DIRECT (not through Tor): result='{MaskIpForLog(ip)}'");
            if (_isConnected && IsTorRuntimeRunning)
            {
                // A connect finished meanwhile and looks up the exit itself.
                return;
            }

            if (!string.IsNullOrWhiteSpace(ip))
            {
                _currentIp = ip;
                if (updateStatusMessage)
                {
                    _statusMessage = torFirst
                        ? "Tor IP lookup failed. Showing direct IP."
                        : "Direct IP refreshed.";
                }
                PublishStatus();
                return;
            }

            _currentIp = "--.--.--.--";
            if (updateStatusMessage)
            {
                _statusMessage = "Unable to fetch IP.";
            }
            PublishStatus();
        }
        catch (OperationCanceledException)
        {
            _currentIp = "--.--.--.--";
            if (updateStatusMessage)
            {
                _statusMessage = "IP lookup timed out.";
            }
            PublishStatus();
        }
    }

    /// <summary>
    /// The regular check behind the app's timer. Connected, it refreshes the exit address. Not
    /// connected, it asks for this computer's own address only when it is needed: nothing is known
    /// yet, the computer is on another network, or a failed lookup is due for another try. With
    /// <paramref name="windowOpened"/> it asks only when the last answer is old.
    /// </summary>
    public async Task RefreshIpIfNeededAsync(bool windowOpened = false)
    {
        if (_isConnected)
        {
            await RefreshIpAsync(updateStatusMessage: false, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        if (_isConnecting || _isDisconnecting || _killSwitchHolding)
        {
            return;
        }

        var due = windowOpened
            ? DirectIp.IsOld(DateTime.UtcNow)
            : DirectIp.LookupDue(LanAddressFinder.GetNetworkFingerprint(), DateTime.UtcNow);
        if (due)
        {
            // The address on screen may be the one of the previous network.
            _currentIp = "Resolving...";
            PublishStatus();
            await RefreshIpAsync(updateStatusMessage: false, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        if (windowOpened)
        {
            return;
        }

        // Nothing to ask. Show what is known, also when Smart Connect or a connect found it.
        var known = DirectIp;
        if (!known.Running && !_isConnecting && !_isConnected)
        {
            _currentIp = known.Shown ?? "--.--.--.--";
        }

        PublishStatus();
    }

    /// <summary>
    /// Looks up this computer's own address and remembers it for Home and the tunnel check. While a
    /// tunnel may be up the answer is returned but not remembered. Null when the lookup failed.
    /// </summary>
    internal async Task<string?> LookUpDirectIpAsync(Action<string> log, CancellationToken token)
    {
        // Read before the flag. StartSingBoxVpnAsync sets the flag first and counts second, so a
        // tunnel that starts at any moment after this line is noticed below.
        var tunnelSerial = Volatile.Read(ref _tunnelSerial);
        if (_tunnelMayBeUp)
        {
            return await IpLookupService.TryFetchDirectIpAsync(log, token).ConfigureAwait(false);
        }

        var network = await Task.Run(LanAddressFinder.GetNetworkFingerprint).ConfigureAwait(false);
        lock (_directIpLock)
        {
            _directIp = _directIp.Starting(network);
        }

        var ip = await IpLookupService.TryFetchDirectIpAsync(log, token).ConfigureAwait(false);
        lock (_directIpLock)
        {
            if (Volatile.Read(ref _tunnelSerial) == tunnelSerial)
            {
                _directIp = _directIp.Finished(network, ip, DateTime.UtcNow);
                _lastOwnIp = ip ?? _lastOwnIp;
            }
            else
            {
                _directIp = _directIp.Abandoned(network);
            }
        }

        return ip;
    }

    /// <summary>
    /// Makes sure the tunnel check compares against an address from now, not from hours ago. Nothing
    /// waits for the lookup: when it is not done before the tunnel starts, the check cannot confirm the
    /// tunnel. It still notices a leak by the last address it knows.
    /// </summary>
    private void RenewTunnelCheckBaseline(OnionHopConnectOptions options)
    {
        if (!IsTunMode(options) || options.UseHybridRouting)
        {
            return;
        }

        var network = LanAddressFinder.GetNetworkFingerprint();
        lock (_directIpLock)
        {
            if (_directIp.IsBaselineFor(network, DateTime.UtcNow))
            {
                return;
            }

            _directIp = DirectIpState.Unknown;
        }

        _ = Task.Run(async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            await LookUpDirectIpAsync(RaiseLog, cts.Token).ConfigureAwait(false);
        });
    }

    private DirectIpState DirectIp
    {
        get
        {
            lock (_directIpLock)
            {
                return _directIp;
            }
        }
    }

    public async Task<bool> ChangeIdentityAsync(CancellationToken token)
    {
        if (!_isConnected || !IsTorRuntimeRunning)
        {
            _statusMessage = "Connect to Tor before requesting a new identity.";
            PublishStatus();
            return false;
        }

        if (string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal))
        {
            return await ChangeArtiHopIdentityAsync(token).ConfigureAwait(false);
        }

        if (IsUsingArtiRuntime)
        {
            _statusMessage = "Arti mode does not expose OnionHop's classic NEWNYM control yet. Disconnect and reconnect to rotate circuits.";
            RaiseLog("New Identity skipped: Arti runtime does not provide the classic Tor control-port NEWNYM flow used by OnionHop.");
            PublishStatus();
            return false;
        }

        if (DateTime.UtcNow - _lastNewnymUtc < TimeSpan.FromSeconds(10))
        {
            _statusMessage = "Please wait a moment before requesting another identity.";
            PublishStatus();
            return false;
        }

        _statusMessage = "Requesting a new Tor circuit...";
        PublishStatus();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        var success = await _torService.SendControlSignalAsync("SIGNAL NEWNYM", cts.Token).ConfigureAwait(false);
        if (!success)
        {
            _statusMessage = "Unable to request a new identity. Check Tor is running.";
            PublishStatus();
            return false;
        }

        _lastNewnymUtc = DateTime.UtcNow;
        await Task.Delay(1200, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// ArtiHop 0.2+ swaps to fresh circuits for new streams on NEWNYM, over its loopback control
    /// listener. Older builds have none; reconnecting rotates circuits there.
    /// </summary>
    private async Task<bool> ChangeArtiHopIdentityAsync(CancellationToken token)
    {
        if (!_artiHopService.HasControlEndpoint)
        {
            _statusMessage = "This ArtiHop build cannot switch circuits on request. Disconnect and reconnect to rotate circuits.";
            RaiseLog("New Identity skipped: the bundled ArtiHop has no control listener (added in ArtiHop 0.2.0).");
            PublishStatus();
            return false;
        }

        if (DateTime.UtcNow - _lastNewnymUtc < TimeSpan.FromSeconds(10))
        {
            _statusMessage = "Please wait a moment before requesting another identity.";
            PublishStatus();
            return false;
        }

        _statusMessage = "Requesting a new Tor circuit...";
        PublishStatus();

        if (!await _artiHopService.SendNewIdentityAsync(token).ConfigureAwait(false))
        {
            _statusMessage = "Unable to request a new identity from ArtiHop.";
            PublishStatus();
            return false;
        }

        _lastNewnymUtc = DateTime.UtcNow;
        RaiseLog("ArtiHop: new identity requested; new connections use fresh circuits.");
        await Task.Delay(1200, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
        return true;
    }

    /// <summary>A loopback TCP port nothing is listening on right now.</summary>
    private static int FindFreeLoopbackPort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public async Task ChangeExitCountryAsync(string? countryCode, CancellationToken token)
    {
        if (!_isConnected || !IsTorRuntimeRunning)
        {
            return;
        }

        // ArtiHop 0.3+ takes the country over its control listener; streams opened afterwards use it.
        if (string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal) &&
            _artiHopService.CanChangeExitCountry)
        {
            using var hopCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            hopCts.CancelAfter(TimeSpan.FromSeconds(8));
            if (!await _artiHopService.SendExitCountryAsync(countryCode, hopCts.Token).ConfigureAwait(false))
            {
                RaiseLog("ArtiHop did not take the new exit country; reconnect to apply it.");
                return;
            }

            RaiseLog(string.IsNullOrWhiteSpace(countryCode)
                ? "Exit country cleared (Automatic). New connections use any exit."
                : $"Exit country changed to {countryCode.ToUpperInvariant()}. New connections use exits there.");
            await Task.Delay(1500, token).ConfigureAwait(false);
            await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
            return;
        }

        if (IsUsingArtiRuntime)
        {
            RaiseLog("Exit country changes are not applied live with this engine; reconnect to apply them, or use the Classic engine.");
            return;
        }

        var exitNodesValue = string.IsNullOrWhiteSpace(countryCode)
            ? ""
            : $"{{{countryCode}}}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(8));

        var strictCmd = string.IsNullOrWhiteSpace(countryCode)
            ? "SETCONF StrictNodes=0"
            : "SETCONF StrictNodes=1";

        await _torService.SendControlSignalAsync($"SETCONF ExitNodes=\"{exitNodesValue}\"", cts.Token).ConfigureAwait(false);
        await _torService.SendControlSignalAsync(strictCmd, cts.Token).ConfigureAwait(false);
        await _torService.SendControlSignalAsync("SIGNAL NEWNYM", cts.Token).ConfigureAwait(false);

        RaiseLog(string.IsNullOrWhiteSpace(countryCode)
            ? "Exit country cleared (Automatic). Requesting new circuit..."
            : $"Exit country changed to {{{countryCode}}}. Requesting new circuit...");

        _lastNewnymUtc = DateTime.UtcNow;
        await Task.Delay(1500, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
    }

    public async Task<bool> ChangeExitFingerprintAsync(string? fingerprint, bool strict, CancellationToken token)
    {
        if (!_isConnected || !IsTorRuntimeRunning)
        {
            return false;
        }

        if (IsUsingArtiRuntime)
        {
            RaiseLog("Preferred exit relay changes are not applied live in Arti mode; reconnect with classic Tor for live exit pinning.");
            return false;
        }

        var normalized = fingerprint?.Trim().TrimStart('$') ?? string.Empty;
        var exitNodesValue = string.IsNullOrWhiteSpace(normalized)
            ? string.Empty
            : $"${normalized}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(8));

        var strictCmd = string.IsNullOrWhiteSpace(exitNodesValue) || !strict
            ? "SETCONF StrictNodes=0"
            : "SETCONF StrictNodes=1";

        var exitNodesApplied = await _torService
            .SendControlSignalAsync($"SETCONF ExitNodes=\"{exitNodesValue}\"", cts.Token)
            .ConfigureAwait(false);
        var strictNodesApplied = await _torService
            .SendControlSignalAsync(strictCmd, cts.Token)
            .ConfigureAwait(false);
        var newCircuitRequested = await _torService
            .SendControlSignalAsync("SIGNAL NEWNYM", cts.Token)
            .ConfigureAwait(false);

        if (!exitNodesApplied || !strictNodesApplied || !newCircuitRequested)
        {
            RaiseLog("Preferred exit relay was saved, but Tor did not accept the live control-port update.");
            return false;
        }

        RaiseLog(string.IsNullOrWhiteSpace(exitNodesValue)
            ? "Preferred exit relay cleared. Requesting new circuit..."
            : $"Preferred exit relay changed to {exitNodesValue}. Requesting new circuit...");

        _lastNewnymUtc = DateTime.UtcNow;
        await Task.Delay(1500, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ChangeEntryFingerprintAsync(string? fingerprint, bool strict, CancellationToken token)
    {
        if (!_isConnected || !IsTorRuntimeRunning)
        {
            return false;
        }

        if (IsUsingArtiRuntime)
        {
            RaiseLog("Preferred guard relay changes are not applied live in Arti mode; reconnect with classic Tor for live guard pinning.");
            return false;
        }

        var normalized = fingerprint?.Trim().TrimStart('$') ?? string.Empty;
        var entryNodesValue = string.IsNullOrWhiteSpace(normalized)
            ? string.Empty
            : $"${normalized}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(8));

        var strictCmd = string.IsNullOrWhiteSpace(entryNodesValue) || !strict
            ? "SETCONF StrictNodes=0"
            : "SETCONF StrictNodes=1";

        var entryNodesApplied = await _torService
            .SendControlSignalAsync($"SETCONF EntryNodes=\"{entryNodesValue}\"", cts.Token)
            .ConfigureAwait(false);
        var strictNodesApplied = await _torService
            .SendControlSignalAsync(strictCmd, cts.Token)
            .ConfigureAwait(false);
        var newCircuitRequested = await _torService
            .SendControlSignalAsync("SIGNAL NEWNYM", cts.Token)
            .ConfigureAwait(false);

        if (!entryNodesApplied || !strictNodesApplied || !newCircuitRequested)
        {
            RaiseLog("Preferred guard relay was saved, but Tor did not accept the live control-port update.");
            return false;
        }

        RaiseLog(string.IsNullOrWhiteSpace(entryNodesValue)
            ? "Preferred guard relay cleared. Requesting new circuit..."
            : $"Preferred guard relay changed to {entryNodesValue}. Requesting new circuit...");

        _lastNewnymUtc = DateTime.UtcNow;
        await Task.Delay(1500, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> ChangeMiddleFingerprintAsync(string? fingerprint, bool strict, CancellationToken token)
    {
        if (!_isConnected || !IsTorRuntimeRunning)
        {
            return false;
        }

        if (IsUsingArtiRuntime)
        {
            RaiseLog("Preferred middle relay changes are not applied live in Arti mode; reconnect with classic Tor for live middle pinning.");
            return false;
        }

        var normalized = fingerprint?.Trim().TrimStart('$') ?? string.Empty;
        var middleNodesValue = string.IsNullOrWhiteSpace(normalized)
            ? string.Empty
            : $"${normalized}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromSeconds(8));

        var strictCmd = string.IsNullOrWhiteSpace(middleNodesValue) || !strict
            ? "SETCONF StrictNodes=0"
            : "SETCONF StrictNodes=1";

        var middleNodesApplied = await _torService
            .SendControlSignalAsync($"SETCONF MiddleNodes=\"{middleNodesValue}\"", cts.Token)
            .ConfigureAwait(false);
        var strictNodesApplied = await _torService
            .SendControlSignalAsync(strictCmd, cts.Token)
            .ConfigureAwait(false);
        var newCircuitRequested = await _torService
            .SendControlSignalAsync("SIGNAL NEWNYM", cts.Token)
            .ConfigureAwait(false);

        if (!middleNodesApplied || !strictNodesApplied || !newCircuitRequested)
        {
            RaiseLog("Preferred middle relay was saved, but Tor did not accept the live control-port update.");
            return false;
        }

        RaiseLog(string.IsNullOrWhiteSpace(middleNodesValue)
            ? "Preferred middle relay cleared. Requesting new circuit..."
            : $"Preferred middle relay changed to {middleNodesValue}. Requesting new circuit...");

        _lastNewnymUtc = DateTime.UtcNow;
        await Task.Delay(1500, token).ConfigureAwait(false);
        await RefreshIpAsync(updateStatusMessage: true, token).ConfigureAwait(false);
        return true;
    }

    public void Dispose()
    {
        // Tor and the tunnel are ended below. Without this, that counts as a crash, and the kill switch
        // blocks the internet although nobody is left to lift the block.
        _isDisconnecting = true;

        try
        {
            _adminVpnMonitorCts?.Cancel();
            _adminVpnMonitorCts = null;
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to cancel VPN monitor: {ex.Message}");
        }

        RestoreSystemProxy();

        _ = RemoveDnsRuleAsync();

        try
        {
            _httpProxyBridgeService.Stop();
            StopLanShareRelays();
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to stop HTTP proxy bridge: {ex.Message}");
        }

        try
        {
            _ = StopSingBoxProcess();
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to stop VPN core: {ex.Message}");
        }

        try
        {
            StopTorProcess();
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to stop Tor: {ex.Message}");
        }

        try
        {
            if (_adminHelper.IsConnected)
            {
                _adminHelper.ShutdownIfConnectedAsync().Wait(TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to shutdown admin helper: {ex.Message}");
        }

        _adminHelper.Dispose();
        try
        {
            _snowflakeProxyService.Dispose();
        }
        catch (Exception ex)
        {
            StartupLogger.Write($"Dispose: failed to stop Snowflake proxy: {ex.Message}");
        }

        _vpnService.Dispose();
        _artiService.Dispose();
        _artiHopService.Dispose();
        _dnsttForwarder.Dispose();
        _torService.Dispose();
    }

    private async Task<bool> EnsureDependenciesCoreAsync(bool requireVpnDependencies, CancellationToken token)
    {
        StartupLogger.Write("EnsureDependenciesCoreAsync: Starting dependency check...");
        
        void Progress(DependencyManager.DependencyUpdate update)
        {
            _dependencyDownloadInProgress = update.InProgress;
            _dependencyDownloadStatus = update.Status;
            _dependencyDownloadProgress = update.Progress;
            PublishDependency();
        }

        var success = await _deps.EnsureAsync(_baseDir, requireVpnDependencies, Progress, RaiseLog, token).ConfigureAwait(false);
        StartupLogger.Write($"EnsureDependenciesCoreAsync: _deps.EnsureAsync returned {success}");
        if (!success)
        {
            return false;
        }

        FixBaseDirectoryPermissions();

        _ptConfig = DependencyManager.TryLoadPluggableTransportConfig(_baseDir, RaiseLog);
        return true;
    }

    private void FixBaseDirectoryPermissions()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || geteuid() == 0)
        {
            return;
        }

        // Check if any subdirectories are inaccessible (root-owned from a previous TUN session).
        var dirsToFix = new List<string>();
        foreach (var subDir in new[] { "tor", "vpn", "tor-data" })
        {
            var dirPath = Path.Combine(_baseDir, subDir);
            if (!Directory.Exists(dirPath))
            {
                continue;
            }

            var testFile = Path.Combine(dirPath, ".write-test");
            try
            {
                File.WriteAllText(testFile, "test");
                File.Delete(testFile);
            }
            catch
            {
                dirsToFix.Add(dirPath);
            }
        }

        if (dirsToFix.Count == 0)
        {
            return;
        }

        RaiseLog($"Detected {dirsToFix.Count} directory(ies) with wrong ownership. Requesting admin privileges to fix...");

        // Use macOS osascript to prompt for admin password and fix permissions.
        if (OperatingSystem.IsMacOS())
        {
            try
            {
                var uid = geteuid();
                var userName = Environment.UserName;
                var dirs = string.Join(" ", dirsToFix.Select(d => $"\\\"{d}\\\""));
                var script = $"do shell script \"chown -R {userName}:staff {dirs} && chmod -R u+rwX {dirs}\" with administrator privileges";

                var psi = new ProcessStartInfo("osascript", $"-e '{script}'")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                proc?.WaitForExit(30000);

                if (proc?.ExitCode == 0)
                {
                    RaiseLog("Successfully fixed directory permissions.");
                }
                else
                {
                    var err = proc?.StandardError.ReadToEnd();
                    RaiseLog($"Permission fix was declined or failed: {err}");
                }
            }
            catch (Exception ex)
            {
                RaiseLog($"Failed to request permission fix: {ex.Message}");
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            // On Linux, try pkexec for a graphical sudo prompt.
            try
            {
                var userName = Environment.UserName;
                var dirs = string.Join(" ", dirsToFix.Select(d => $"\"{d}\""));
                var command = $"chown -R {userName} {dirs} && chmod -R u+rwX {dirs}";
                string tool;
                string arguments;

                if (PlatformHelper.IsCommandAvailable("pkexec"))
                {
                    tool = "pkexec";
                    arguments = $"sh -c \"{command}\"";
                }
                else if (PlatformHelper.IsCommandAvailable("sudo"))
                {
                    tool = "sudo";
                    arguments = $"sh -c \"{command}\"";
                    RaiseLog("pkexec was not found. Falling back to sudo for the permission repair prompt.");
                }
                else
                {
                    RaiseLog("Permission fix requires pkexec or sudo on Linux.");
                    return;
                }

                var psi = new ProcessStartInfo(tool, arguments)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                proc?.WaitForExit(30000);

                if (proc?.ExitCode == 0)
                {
                    RaiseLog("Successfully fixed directory permissions.");
                }
                else
                {
                    var error = proc?.StandardError.ReadToEnd();
                    RaiseLog(string.IsNullOrWhiteSpace(error)
                        ? "Permission fix was declined or failed."
                        : $"Permission fix was declined or failed: {error.Trim()}");
                }
            }
            catch (Exception ex)
            {
                RaiseLog($"Failed to request permission fix: {ex.Message}");
            }
        }
    }

    private void FixBaseDirectoryOwnershipForNonRoot()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        if (geteuid() != 0)
        {
            return; // Only makes sense when running as root.
        }

        // Determine the real user's uid/gid so we can restore ownership.
        // Avoid P/Invoke stat() — the struct layout varies across OS/arch and causes crashes.
        uint targetUid;
        uint targetGid;
        try
        {
            // Try stat via shell command — safe across all platforms.
            if (OperatingSystem.IsMacOS())
            {
                // macOS stat: -f "%u %g" prints uid and gid
                var output = PlatformHelper.RunCommand("stat", $"-f \"%u %g\" \"{_baseDir}\"");
                var parts = output?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts?.Length >= 2 && uint.TryParse(parts[0], out targetUid) && uint.TryParse(parts[1], out targetGid))
                {
                    // Successfully parsed uid/gid from stat
                }
                else
                {
                    targetUid = 0;
                    targetGid = 0;
                }
            }
            else
            {
                // Linux stat: -c "%u %g" prints uid and gid
                var output = PlatformHelper.RunCommand("stat", $"-c \"%u %g\" \"{_baseDir}\"");
                var parts = output?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts?.Length >= 2 && uint.TryParse(parts[0], out targetUid) && uint.TryParse(parts[1], out targetGid))
                {
                    // Successfully parsed uid/gid from stat
                }
                else
                {
                    targetUid = 0;
                    targetGid = 0;
                }
            }

            // Fallback: use SUDO_UID/SUDO_GID environment variables
            if (targetUid == 0)
            {
                var sudoUid = Environment.GetEnvironmentVariable("SUDO_UID");
                var sudoGid = Environment.GetEnvironmentVariable("SUDO_GID");
                if (sudoUid == null || !uint.TryParse(sudoUid, out targetUid))
                {
                    return;
                }
                targetGid = sudoGid != null && uint.TryParse(sudoGid, out var gid) ? gid : targetUid;
            }
        }
        catch
        {
            return;
        }

        if (targetUid == 0)
        {
            return; // Base dir is also root-owned; no user to restore to.
        }

        RaiseLog($"Fixing ownership of base directory subdirectories to uid={targetUid} gid={targetGid}");

        foreach (var subDir in new[] { "tor", "vpn", "tor-data" })
        {
            var dirPath = Path.Combine(_baseDir, subDir);
            if (!Directory.Exists(dirPath))
            {
                continue;
            }

            try
            {
                RecursiveChmodAndChown(dirPath, targetUid, targetGid);
            }
            catch (Exception ex)
            {
                RaiseLog($"Warning: could not fix permissions on '{dirPath}': {ex.Message}");
            }
        }
    }

    private static void RecursiveChmodAndChown(string path, uint uid, uint gid)
    {
        chmod(path, 0b111_101_101); // 0755
        chown(path, uid, gid);

        foreach (var file in Directory.GetFiles(path))
        {
            var isExecutable = !Path.HasExtension(file)
                || file.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".so", StringComparison.OrdinalIgnoreCase);
            chmod(file, isExecutable ? 0b111_101_101u : 0b110_100_100u); // 0755 or 0644
            chown(file, uid, gid);
        }

        foreach (var dir in Directory.GetDirectories(path))
        {
            RecursiveChmodAndChown(dir, uid, gid);
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int chmod(string pathname, uint mode);

    [DllImport("libc", SetLastError = true)]
    private static extern int chown(string pathname, uint owner, uint group);

    [DllImport("libc")]
    private static extern uint geteuid();

    private async Task DisconnectCoreAsync(bool disableStatusUpdate)
    {
        var tunnelStopped = Task.CompletedTask;
        var dnsRuleRemoved = Task.CompletedTask;
        try
        {
            // Tearing the session down blocks for a while: it kills the tunnel core and waits on it,
            // removes routes, proxy settings and DNS rules by spawning helper processes, then stops
            // Tor and waits on that too. All of it used to run synchronously before the first await,
            // which meant it ran on whichever thread called Disconnect - the UI thread - so the window
            // locked up for seconds every time someone disconnected (tester report). None of it needs
            // the UI thread, so it goes to the thread pool; the crash handlers already reached this
            // same code from background threads, so running it off the UI thread is nothing new.
            await Task.Run(() =>
            {
                RestoreSystemProxy();
                _httpProxyBridgeService.Stop();
                StopLanShareRelays();
                _tunnelRestartCts?.Cancel();
                tunnelStopped = StopSingBoxProcess();

                // A kill switch that has fired outlives this teardown on purpose (see
                // _killSwitchHolding). Otherwise clear any block left over from an earlier session.
                if (!_killSwitchHolding && _killSwitchService.IsEmergencyBlockActive())
                {
                    if (PlatformHelper.IsAdministrator())
                    {
                        _killSwitchService.DisableEmergencyBlock(RaiseLog);
                    }
                    else if (OperatingSystem.IsMacOS())
                    {
                        _killSwitchService.DisableEmergencyBlock(RaiseLog);
                    }
                    else if (OperatingSystem.IsWindows())
                    {
                        _ = Task.Run(async () => await _adminHelper.DisableKillSwitchIfAvailableAsync().ConfigureAwait(false));
                    }
                }

                dnsRuleRemoved = RemoveDnsRuleAsync();
                StopTorProcess();
            }).ConfigureAwait(false);

            await Task.Delay(250).ConfigureAwait(false);

            // When disconnecting as root, fix ownership so the next non-root session
            // can access tor binaries, libraries, and data files.
            FixBaseDirectoryOwnershipForNonRoot();
        }
        finally
        {
            _activeOptions = null;
            _isConnected = false;
            _isDisconnecting = false;
            _tunnelMayBeUp = false;
            // A new session gets a fresh verdict, checked as soon as it is up.
            _tunnelCheck = TunnelCheckState.NotApplicable;
            _lastTunnelCheckUtc = DateTime.MinValue;
            Interlocked.Exchange(ref _linuxFirewallHintLogged, 0);
            _connectionStatus = "Disconnected";
            _connectionProgress = 0;
            _activeSocksPort = DefaultSocksPort;
            _activeHttpPort = null;
            _activeDnsPort = null;
            _activeDnsBindAddress = null;
            _activeTorEngine = OnionHopConnectOptions.TorEngineClassic;
            _activeVpnCoreMode = OnionHopConnectOptions.TunCoreSingBox;
            _macNetworkExtensionActive = false;
            ClearPreparedMacVpnLaunchConfig();
            _singBoxLogProcessor.SetSourceLabel(_activeVpnCoreMode);

            if (!disableStatusUpdate)
            {
                _statusMessage = _killSwitchHolding
                    ? "The kill switch is blocking all internet traffic. Restore it on the Home page or connect again."
                    : "Tor stopped. Traffic is back to normal.";
                _currentIp = _killSwitchHolding ? "--.--.--.--" : "Resolving...";
                // The session may have lasted for hours, so ask again from the start.
                lock (_directIpLock)
                {
                    _directIp = DirectIpState.Unknown;
                }
            }
            else
            {
                // A connect that failed or was canceled. No lookup follows, so do not leave
                // "Resolving..." standing.
                _currentIp = _killSwitchHolding ? "--.--.--.--" : DirectIp.Shown ?? "--.--.--.--";
            }

            PublishStatus();

            // Nothing gets out while the kill switch holds, so an IP lookup could only fail.
            if (!disableStatusUpdate && !_killSwitchHolding)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Without its administrator helper this client could not end the tunnel or remove
                        // the rule, and nothing is back to normal.
                        await Task.WhenAll(tunnelStopped, dnsRuleRemoved).ConfigureAwait(false);
                        var ruleLeft = await RemoveLeftoverDnsRuleAsync(mayAskForPermission: false).ConfigureAwait(false);
                        if ((ruleLeft || _tunnelLeft) && !_isConnected && !_isConnecting)
                        {
                            if (_tunnelLeft)
                            {
                                _statusMessage = TunnelLeftMessage;
                                RaiseLog(_statusMessage);
                            }

                            _currentIp = "--.--.--.--";
                            PublishStatus();
                            return;
                        }

                        await RefreshIpAsync(updateStatusMessage: false, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                });
            }
        }
    }

    /// <summary>The state <see cref="StatusUpdated"/> last reported, read on demand.</summary>
    public StatusUpdate CurrentStatus => new(
        IsConnecting: _isConnecting,
        IsConnected: _isConnected,
        IsDisconnecting: _isDisconnecting,
        ConnectionStatus: _connectionStatus,
        StatusMessage: _statusMessage,
        ConnectionProgress: _connectionProgress,
        CurrentIp: _currentIp,
        SocksPort: _activeSocksPort,
        HttpPort: _activeHttpPort,
        TunnelCheck: _tunnelCheck,
        KillSwitchHolding: _killSwitchHolding);

    private void PublishStatus()
    {
        StatusUpdated?.Invoke(this, CurrentStatus);
    }

    private void PublishDependency()
    {
        DependencyUpdated?.Invoke(this, new DependencyUpdate(_dependencyDownloadInProgress, _dependencyDownloadStatus, _dependencyDownloadProgress));
    }

    private void SetStatus(bool isConnecting, bool isConnected, bool isDisconnecting, string connectionStatus, string statusMessage, double progress)
    {
        _isConnecting = isConnecting;
        _isConnected = isConnected;
        _isDisconnecting = isDisconnecting;
        _connectionStatus = connectionStatus;
        _statusMessage = statusMessage;
        _connectionProgress = progress;
        PublishStatus();
    }

    private static bool IsTunMode(OnionHopConnectOptions options)
    {
        return string.Equals(options.SelectedConnectionMode, OnionHopConnectOptions.ConnectionModeTun, StringComparison.Ordinal);
    }

    private bool IsTorRuntimeRunning => _torService.IsRunning || _artiService.IsRunning || _artiHopService.IsRunning;

    // ArtiHop shares Arti's SOCKS-only limitations (no Tor control port, so no live entry/middle/exit
    // pinning and no traffic-byte counters), so it is treated as part of the "Arti family" runtime.
    // New Identity is the exception: ArtiHop 0.2+ handles it over its own control listener.
    private bool IsUsingArtiRuntime =>
        string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal) ||
        string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal);

    private string ResolveEffectiveTorEngine(OnionHopConnectOptions options)
    {
        if (string.Equals(options.TorEngineMode, OnionHopConnectOptions.TorEngineArti, StringComparison.OrdinalIgnoreCase))
        {
            if (RequiresClassicTorEngine(options))
            {
                RaiseLog("Arti cannot route through an upstream proxy; switching to the classic Tor engine for this connection.");
                return OnionHopConnectOptions.TorEngineClassic;
            }

            return OnionHopConnectOptions.TorEngineArti;
        }

        if (string.Equals(options.TorEngineMode, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.OrdinalIgnoreCase))
        {
            // ArtiHop now supports bridges + pluggable transports natively (via Arti), so it no longer
            // drops to classic Tor for a censored/bridged connection. The one capability it still lacks
            // is upstream-proxy routing, so fall back to classic Tor only for that.
            if (RequiresClassicTorEngine(options))
            {
                RaiseLog("ArtiHop cannot route through an upstream proxy; switching to the classic Tor engine for this connection.");
                return OnionHopConnectOptions.TorEngineClassic;
            }

            return OnionHopConnectOptions.TorEngineArtiHop;
        }

        return OnionHopConnectOptions.TorEngineClassic;
    }

    // True when the connection needs a capability the Arti family (Arti + ArtiHop) still lacks. Both now
    // support bridges + pluggable transports natively, so the only remaining gap is upstream-proxy
    // routing, which only the classic Tor engine performs. Country/relay pinning is also ignored by the
    // Arti family but still connects, so it is not included here.
    internal static bool RequiresClassicTorEngine(OnionHopConnectOptions options)
    {
        return options.UpstreamProxyEnabled
               && !string.IsNullOrWhiteSpace(options.UpstreamProxyHost);
    }

    private static bool IsArtiFamilyEngine(string engine) =>
        string.Equals(engine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal) ||
        string.Equals(engine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal);

    private static bool IsAutomaticLocation(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ||
               string.Equals(value.Trim(), OnionHopConnectOptions.AutomaticLocationLabel, StringComparison.OrdinalIgnoreCase);
    }

    private string? ResolveArtiPath()
    {
        var envPath = Environment.GetEnvironmentVariable("ONIONHOP_ARTI_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        var candidates = new[]
        {
            Path.Combine(_baseDir, "arti", PlatformHelper.ArtiBinaryName),
            Path.Combine(AppContext.BaseDirectory, "arti", PlatformHelper.ArtiBinaryName),
            Path.Combine(AppContext.BaseDirectory, PlatformHelper.ArtiBinaryName)
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return PlatformHelper.IsCommandAvailable(PlatformHelper.ArtiBinaryName)
            ? PlatformHelper.ArtiBinaryName
            : null;
    }

    private string? ResolveArtiHopPath()
    {
        var envPath = Environment.GetEnvironmentVariable("ONIONHOP_ARTIHOP_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
        {
            return envPath;
        }

        var candidates = new[]
        {
            Path.Combine(_baseDir, "artihop", PlatformHelper.ArtiHopBinaryName),
            Path.Combine(AppContext.BaseDirectory, "artihop", PlatformHelper.ArtiHopBinaryName),
            Path.Combine(AppContext.BaseDirectory, PlatformHelper.ArtiHopBinaryName)
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return PlatformHelper.IsCommandAvailable(PlatformHelper.ArtiHopBinaryName)
            ? PlatformHelper.ArtiHopBinaryName
            : null;
    }

    private void RaiseLog(string message)
    {
        Log?.Invoke(this, ScrubPersonalPaths(message, UserProfileDirectory));
    }

    private void RaiseDnsLog(string message)
    {
        DnsLog?.Invoke(this, ScrubPersonalPaths(message, UserProfileDirectory));
    }

    private void RaiseVpnLog(string message)
    {
        VpnLog?.Invoke(this, ScrubPersonalPaths(message, UserProfileDirectory));
    }

    private async Task<OnionHopConnectOptions> StartTorWithBridgeFallbackAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        var effectiveEngine = ResolveEffectiveTorEngine(options);
        if (string.Equals(effectiveEngine, OnionHopConnectOptions.TorEngineArti, StringComparison.Ordinal))
        {
            _activeOptions = options;
            await StartArtiAsync(options, token).ConfigureAwait(false);
            return options;
        }

        if (string.Equals(effectiveEngine, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.Ordinal))
        {
            _activeOptions = options;
            await StartArtiHopAsync(options, token).ConfigureAwait(false);
            return options;
        }

        if (!options.UseTorBridges || !TorBridgeManager.IsAutomaticBridgeType(options.SelectedBridgeType))
        {
            _activeOptions = options;
            await StartTorAsync(options, token).ConfigureAwait(false);
            return options;
        }

        var attempts = TorBridgeManager.BuildAutomaticBridgeFallbackOrder(options);
        if (attempts.Count == 0)
        {
            attempts = ["webtunnel", "snowflake", "obfs4"];
        }

        Exception? lastError = null;
        for (var index = 0; index < attempts.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            ResetBridgeFailureTracking();

            var bridgeType = attempts[index];
            var attemptOptions = CloneOptionsWithBridgeType(options, bridgeType);
            RaiseLog($"Automatic bridges: trying {bridgeType} ({index + 1}/{attempts.Count})...");
            _activeOptions = attemptOptions;

            try
            {
                await StartTorAsync(attemptOptions, token).ConfigureAwait(false);
                await EnsureAutomaticBridgeAttemptStabilityAsync(attemptOptions, bridgeType, token).ConfigureAwait(false);
                RaiseLog($"Automatic bridges: connected using {bridgeType}.");
                return attemptOptions;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (PinnedExitUnavailableException)
            {
                // Another transport does not bring the pinned exit relay back.
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                RaiseLog($"Automatic bridges: {bridgeType} failed: {ex.Message}");
                await CleanupFailedBridgeAttemptAsync().ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException(lastError == null
            ? "Automatic bridges failed: no usable bridge transport succeeded."
            : $"Automatic bridges failed: {lastError.Message}");
    }

    private async Task CleanupFailedBridgeAttemptAsync()
    {
        try
        {
            StopTorProcess();
        }
        catch
        {
        }

        try
        {
            await Task.Delay(200).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task EnsureAutomaticBridgeAttemptStabilityAsync(OnionHopConnectOptions options, string bridgeType, CancellationToken token)
    {
        if (!options.UseTorBridges || string.IsNullOrWhiteSpace(bridgeType))
        {
            return;
        }

        await Task.Delay(AutomaticBridgeStabilityProbeDelay, token).ConfigureAwait(false);
        var failures = CountRecentTorProxyFailures();

        // If Tor is already making real bootstrap progress, a working bridge has been found through this
        // transport, so the handshake warnings are just the other (dead) bridges in the set - do not
        // abort, or we'd kill a connection that is on its way up (issue #44).
        var bootstrapProgress = _connectionProgress;
        if (!ShouldAbortAutomaticBridgeTransportAsUnstable(failures, bootstrapProgress))
        {
            if (failures > 0)
            {
                var note = bootstrapProgress >= AutomaticBridgeBootstrapProgressFloor
                    ? " (continuing — Tor is bootstrapping)"
                    : string.Empty;
                RaiseLog($"Automatic bridges: observed {failures} proxy handshake warning(s) during {bridgeType} startup{note}.");
            }

            return;
        }

        throw new InvalidOperationException($"{bridgeType} bridges appear unstable ({failures} proxy handshake failures during startup).");
    }

    /// <summary>
    /// Decides whether an automatic-bridge transport should be abandoned as "unstable" during startup.
    /// Only true when there are many per-bridge proxy-handshake failures AND Tor has made no meaningful
    /// bootstrap progress: a large bridge set in a partially censored network produces lots of failures
    /// even while one bridge works, so progress is the authoritative "this transport is alive" signal.
    /// </summary>
    internal static bool ShouldAbortAutomaticBridgeTransportAsUnstable(int proxyHandshakeFailures, double bootstrapProgress)
    {
        return proxyHandshakeFailures >= AutomaticBridgeProxyFailureThreshold
            && bootstrapProgress < AutomaticBridgeBootstrapProgressFloor;
    }

    private static OnionHopConnectOptions CloneOptionsWithBridgeType(OnionHopConnectOptions options, string bridgeType)
    {
        return options with { SelectedBridgeType = bridgeType };
    }

    private IReadOnlyList<string> ResolveBridgeDistributionRefreshTypes(OnionHopConnectOptions options)
    {
        var ordered = new List<string>();
        var availableTypes = new HashSet<string>(TorBridgeManager.GetBridgeTypeKeys(_ptConfig), StringComparer.OrdinalIgnoreCase);

        static bool IsAlwaysExcluded(string bridgeType)
        {
            return string.Equals(bridgeType, TorBridgeManager.AutomaticBridgeType, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(bridgeType, "custom", StringComparison.OrdinalIgnoreCase);
        }

        bool IsEligible(string bridgeType)
        {
            if (string.IsNullOrWhiteSpace(bridgeType) || IsAlwaysExcluded(bridgeType))
            {
                return false;
            }

            return availableTypes.Count == 0 || availableTypes.Contains(bridgeType);
        }

        var selectedBridgeType = options.SelectedBridgeType?.Trim();
        if (TorBridgeManager.IsAutomaticBridgeType(selectedBridgeType))
        {
            foreach (var bridgeType in TorBridgeManager.BuildAutomaticBridgeFallbackOrder(options))
            {
                if (IsEligible(bridgeType))
                {
                    ordered.Add(bridgeType);
                }
            }
        }
        else if (IsEligible(selectedBridgeType ?? string.Empty))
        {
            ordered.Add(selectedBridgeType!);
        }

        foreach (var fallbackType in new[] { "webtunnel", "snowflake", "obfs4" })
        {
            if (IsEligible(fallbackType))
            {
                ordered.Add(fallbackType);
            }
        }

        if (ordered.Count == 0)
        {
            ordered.AddRange(["webtunnel", "snowflake", "obfs4"]);
        }

        return ordered
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Select(type => type.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task StartTorAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        _activeTorEngine = OnionHopConnectOptions.TorEngineClassic;
        _bootstrapSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => _bootstrapSource.TrySetCanceled(token));

        var torDir = Path.Combine(_baseDir, "tor");
        var torPath = Path.Combine(torDir, PlatformHelper.TorBinaryName);
        var geoIpPath = Path.Combine(torDir, "geoip");
        var geoIp6Path = Path.Combine(torDir, "geoip6");

        StartupLogger.Write($"StartTorAsync: torPath={torPath}, exists={File.Exists(torPath)}, baseDir={_baseDir}");
        RaiseLog($"Paths: baseDir={_baseDir}, torPath={torPath} (exists={File.Exists(torPath)}), geoip exists={File.Exists(geoIpPath)}, geoip6 exists={File.Exists(geoIp6Path)}, AppBaseDir={AppContext.BaseDirectory}");

        // Ensure GeoIP files exist — copy from app bundle directory if missing.
        // Without these files Tor cannot map relays to countries, making ExitNodes useless.
        EnsureGeoIpFile(geoIpPath, "geoip");
        EnsureGeoIpFile(geoIp6Path, "geoip6");

        IReadOnlyList<string>? bridgeLines = null;
        List<string>? normalizedPlugins = null;
        _bridgesNeedLookups = options.UseTorBridges;
        if (options.UseTorBridges)
        {
            bridgeLines = await _bridgeManager.GetBridgeLinesAsync(options, _ptConfig, RaiseLog, token).ConfigureAwait(false);
            if (bridgeLines.Count == 0)
            {
                var message = _bridgeManager.BridgeValidationMessage;
                if (string.IsNullOrWhiteSpace(message))
                {
                    message = "Bridges enabled but no bridge lines are configured.";
                }
                throw new InvalidOperationException(message);
            }

            // Reachability-first: before handing Tor a pile of bridges (many of which are blocked in
            // censored regions), TCP-probe them in parallel and keep only the ones that are actually
            // reachable from this network, fastest first. This turns "wait up to minutes for Tor to
            // bootstrap against dead bridges" into "in a few seconds, only try bridges that respond".
            bridgeLines = await FilterReachableBridgesAsync(bridgeLines, token).ConfigureAwait(false);

            bridgeLines = LimitBridgeLinesForLaunch(bridgeLines, RaiseLog);
            _bridgesNeedLookups = TorBridgeManager.BridgesNeedLookups(bridgeLines);
            BridgesApplied?.Invoke(this, bridgeLines);

            // dnstt bridges aren't pluggable transports: spin up a local dnstt-client forwarder for
            // each and replace it with a vanilla Bridge to the local port (so Tor needs no PT for it).
            bridgeLines = await StartDnsttForwardersAsync(bridgeLines, token).ConfigureAwait(false);
            if (bridgeLines.Count == 0)
            {
                throw new InvalidOperationException("Bridges enabled but no usable bridges remained (dnstt forwarders could not start; build dnstt-client via download-deps.ps1).");
            }

            var pluginLines = _bridgeManager.GetClientTransportPlugins(options, bridgeLines, torDir, _ptConfig, RaiseLog);
            if (pluginLines.Count == 0 && TorBridgeManager.BridgeLinesNeedClientTransportPlugins(bridgeLines))
            {
                var message = _bridgeManager.BridgeValidationMessage;
                if (string.IsNullOrWhiteSpace(message))
                {
                    message = "Bridges enabled but no transport plugins were found.";
                }
                throw new InvalidOperationException(message);
            }

            normalizedPlugins = pluginLines
                .Select(TorBridgeManager.NormalizeClientTransportPlugin)
                .Where(normalized => !string.IsNullOrWhiteSpace(normalized))
                .ToList();
        }

        // No lookup here: Tor is not running yet, and where Onionoo is blocked a direct lookup held up
        // every connect for its 30-second timeout. The list is only used to name the country and warn.
        var countries = _nodeDatabaseService.GetCountryStatsWithoutLookup();
        var countryCode = TorNodeDatabaseService.NormalizeSelectionToCountryCode(options.SelectedLocation, countries);
        var entryCode = TorNodeDatabaseService.NormalizeSelectionToCountryCode(options.SelectedEntryLocation, countries);

        RaiseLog($"Exit selection: SelectedLocation='{options.SelectedLocation}', resolved countryCode='{countryCode}', countries fetched={countries.Count}");
        if (!string.IsNullOrWhiteSpace(options.ExitNodeFingerprint))
        {
            RaiseLog(DescribePinnedExitRelay(options.ExitNodeFingerprint, options.StrictManualExitNodeFingerprint));
        }
        if (!string.IsNullOrWhiteSpace(entryCode))
        {
            RaiseLog($"Entry selection: SelectedEntryLocation='{options.SelectedEntryLocation}', resolved entryCode='{entryCode}'");
        }

        if (countries.Count > 0 &&
            !string.IsNullOrWhiteSpace(countryCode) &&
            !TorNodeDatabaseService.HasExitNodes(countries, countryCode))
        {
            RaiseLog($"Selected exit country '{options.SelectedLocation}' currently reports no running exit nodes. Continuing with the selected country.");
        }

        if (countries.Count > 0 &&
            !string.IsNullOrWhiteSpace(entryCode) &&
            !TorNodeDatabaseService.HasEntryNodes(countries, entryCode))
        {
            RaiseLog($"Selected entry country '{options.SelectedEntryLocation}' has no running guard nodes. Falling back to Automatic.");
            entryCode = string.Empty;
        }

        var entryFingerprint = options.EntryNodeFingerprint;
        if (options.UseTorBridges && (!string.IsNullOrWhiteSpace(entryCode) || !string.IsNullOrWhiteSpace(entryFingerprint)))
        {
            // Tor does not allow UseBridges together with EntryNodes.
            // When bridges are enabled we silently ignore the entry pin to avoid a hard failure.
            RaiseLog("Note: Entry node pinning is not compatible with Tor bridges and will be ignored.");
            entryCode = null;
            entryFingerprint = null;
        }

        var allowedPorts = ParseAllowedPorts(options.AllowedPorts);
        var maxCircuitMinutes = Math.Clamp(options.MaxCircuitInactivityMinutes <= 0 ? 10 : options.MaxCircuitInactivityMinutes, 5, 120);

        var config = new TorLaunchConfig
        {
            TorPath = torPath,
            SocksPort = _activeSocksPort,
            SocksListenAddress = _activeProxyBindAddress,
            AdditionalSocksListenAddresses = _lanShareAddress is { } lan ? [lan.ToString()] : null,
            HttpTunnelPort = null,
            HttpTunnelListenAddress = null,
            DnsPort = options.OnionDnsProxyEnabled ? _activeDnsPort : null,
            DnsListenAddress = _activeDnsBindAddress,
            GeoIpPath = geoIpPath,
            GeoIp6Path = geoIp6Path,
            BridgeLines = bridgeLines,
            ClientTransportPlugins = normalizedPlugins,
            AllowedPorts = options.RestrictedFirewallMode ? allowedPorts : null,
            MaxCircuitDirtinessSeconds = maxCircuitMinutes * 60,
            ExitCountryCode = countryCode,
            EntryNodeFingerprint = entryFingerprint,
            MiddleNodeFingerprint = options.MiddleNodeFingerprint,
            ExitNodeFingerprint = options.ExitNodeFingerprint,
            StrictManualEntryNodeFingerprint = options.StrictManualEntryNodeFingerprint,
            StrictManualMiddleNodeFingerprint = options.StrictManualMiddleNodeFingerprint,
            StrictManualExitNodeFingerprint = options.StrictManualExitNodeFingerprint,
            EntryCountryCode = entryCode,
            ClientUseIpv6 = ParseToggleMode(options.TorIpv6Mode),
            HardwareAccel = ParseToggleMode(options.HardwareAccelerationMode),
            ConnectionPadding = ParseConnectionPaddingMode(options.ConnectionPaddingMode),
            UpstreamProxyKind = options.UpstreamProxyEnabled ? options.UpstreamProxyKind : null,
            UpstreamProxyHost = options.UpstreamProxyEnabled ? options.UpstreamProxyHost : null,
            UpstreamProxyPort = options.UpstreamProxyEnabled ? options.UpstreamProxyPort : (int?)null,
            UpstreamProxyUsername = options.UpstreamProxyEnabled ? options.UpstreamProxyUsername : null,
            UpstreamProxyPassword = options.UpstreamProxyEnabled ? options.UpstreamProxyPassword : null,
            DataDirectory = Path.Combine(_baseDir, "tor-data")
        };

        FailedOutsideTor = true;
        await _torService.StartAsync(config, token).ConfigureAwait(false);
        FailedOutsideTor = false;
        if (!string.IsNullOrWhiteSpace(options.ExitNodeFingerprint))
        {
            _ = WatchPinnedExitAsync(options, _bootstrapSource, token);
        }

        await _bootstrapSource.Task.ConfigureAwait(false);
    }

    private static readonly TimeSpan PinnedExitCheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// While Tor connects: is the pinned exit relay in its relay list at all? Tor never finishes
    /// connecting without it, and the attempt used to run into its timeout with a message about a
    /// stalled download. Ends with the attempt.
    /// </summary>
    private async Task WatchPinnedExitAsync(
        OnionHopConnectOptions options,
        TaskCompletionSource<bool> bootstrap,
        CancellationToken token)
    {
        var fingerprint = options.ExitNodeFingerprint!;
        while (!bootstrap.Task.IsCompleted)
        {
            TorService.PinnedExitState? state;
            try
            {
                await Task.Delay(PinnedExitCheckInterval, token).ConfigureAwait(false);
                state = await _torService.TryGetPinnedExitStateAsync(fingerprint, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // The control port is not up yet or did not answer: ask again.
                continue;
            }

            if (state is not { } known)
            {
                continue;
            }

            if (known == TorService.PinnedExitState.Usable)
            {
                return;
            }

            bootstrap.TrySetException(new PinnedExitUnavailableException(
                DescribeUnavailablePinnedExit(fingerprint, known, options.StrictManualExitNodeFingerprint)));
            return;
        }
    }

    private async Task StartArtiAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        var artiPath = ResolveArtiPath();
        if (string.IsNullOrWhiteSpace(artiPath))
        {
            throw new InvalidOperationException("Arti engine selected, but no arti binary was found.");
        }

        _activeTorEngine = OnionHopConnectOptions.TorEngineArti;
        _connectionProgress = Math.Max(_connectionProgress, 0.2);
        _statusMessage = "Starting Arti SOCKS runtime...";
        PublishStatus();

        // Arti supports bridges + pluggable transports natively (since Arti 1.1.0). Resolve the same
        // reachability-filtered bridge set + transport plugins the classic engine uses and feed them to
        // Arti via its TOML config, so the fast Arti engine works in censored networks too.
        IReadOnlyList<string>? artiBridgeLines = null;
        List<string>? artiTransportPlugins = null;
        if (options.UseTorBridges)
        {
            var torDir = Path.Combine(_baseDir, "tor");
            artiBridgeLines = await _bridgeManager.GetBridgeLinesAsync(options, _ptConfig, RaiseLog, token).ConfigureAwait(false);
            if (artiBridgeLines.Count == 0)
            {
                var message = _bridgeManager.BridgeValidationMessage;
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)
                    ? "Bridges enabled but no bridge lines are configured."
                    : message);
            }

            artiBridgeLines = await FilterReachableBridgesAsync(artiBridgeLines, token).ConfigureAwait(false);
            artiBridgeLines = LimitBridgeLinesForLaunch(artiBridgeLines, RaiseLog);
            // dnstt bridges become local vanilla forwarders, which Arti uses like any vanilla bridge.
            artiBridgeLines = await StartDnsttForwardersAsync(artiBridgeLines, token).ConfigureAwait(false);
            if (artiBridgeLines.Count == 0)
            {
                throw new InvalidOperationException("Bridges enabled but no usable bridges remained for Arti.");
            }

            var pluginLines = _bridgeManager.GetClientTransportPlugins(options, artiBridgeLines, torDir, _ptConfig, RaiseLog);
            artiTransportPlugins = pluginLines
                .Select(TorBridgeManager.NormalizeClientTransportPlugin)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();
            RaiseLog($"Arti: connecting through {artiBridgeLines.Count} bridge(s) using native Arti pluggable-transport support.");
        }

        if (!IsAutomaticLocation(options.SelectedLocation) ||
            !IsAutomaticLocation(options.SelectedEntryLocation) ||
            !string.IsNullOrWhiteSpace(options.EntryNodeFingerprint) ||
            !string.IsNullOrWhiteSpace(options.MiddleNodeFingerprint) ||
            !string.IsNullOrWhiteSpace(options.ExitNodeFingerprint))
        {
            RaiseLog("Arti mode ignores entry/middle/exit relay pinning and control-port identity changes; use the Classic engine if you need those.");
        }

        await _artiService.StartAsync(new ArtiLaunchConfig
        {
            ArtiPath = artiPath,
            SocksPort = _activeSocksPort,
            SocksListenAddress = _activeProxyBindAddress,
            DataDirectory = Path.Combine(_baseDir, "arti-data"),
            WorkingDirectory = Path.GetDirectoryName(artiPath),
            BridgeLines = artiBridgeLines,
            TransportPlugins = artiTransportPlugins
        }, token).ConfigureAwait(false);

        _connectionProgress = Math.Max(_connectionProgress, 0.82);
        _statusMessage = "Arti SOCKS runtime is ready.";
        RaiseLog($"Arti SOCKS runtime is listening on {_activeProxyBindAddress}:{_activeSocksPort}.");
        PublishStatus();
    }

    /// <summary>
    /// The location and relay settings ArtiHop has no way to apply, named as in Settings. The exit
    /// country is not among them: ArtiHop 0.3+ applies it.
    /// </summary>
    internal static IReadOnlyList<string> DescribeSettingsArtiHopIgnores(OnionHopConnectOptions options)
    {
        var ignored = new List<string>();
        if (!IsAutomaticLocation(options.SelectedEntryLocation))
        {
            ignored.Add("an entry location");
        }

        if (!string.IsNullOrWhiteSpace(options.EntryNodeFingerprint) ||
            !string.IsNullOrWhiteSpace(options.MiddleNodeFingerprint) ||
            !string.IsNullOrWhiteSpace(options.ExitNodeFingerprint))
        {
            ignored.Add("pinned relays");
        }

        return ignored;
    }

    private async Task StartArtiHopAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        var artiHopPath = ResolveArtiHopPath();
        if (string.IsNullOrWhiteSpace(artiHopPath))
        {
            throw new InvalidOperationException("ArtiHop engine selected, but no artihop binary was found.");
        }

        _activeTorEngine = OnionHopConnectOptions.TorEngineArtiHop;
        _connectionProgress = Math.Max(_connectionProgress, 0.2);
        _statusMessage = options.UseTorBridges
            ? "Starting ArtiHop SOCKS runtime (3-hop via bridge)..."
            : "Starting ArtiHop SOCKS runtime (2-hop circuits)...";
        PublishStatus();

        if (options.UseTorBridges)
        {
            RaiseLog("ArtiHop with bridges uses a standard 3-hop circuit (Bridge -> Middle -> Exit): " +
                "Tor exits reject a 2-hop bridge->exit path, so the 2-hop speedup applies only when bridges are off.");
        }
        else
        {
            RaiseLog("ArtiHop uses shortened 2-hop (Guard -> Exit) circuits for lower latency. This is faster than standard Tor but provides weaker anonymity than full 3-hop circuits.");
        }

        // The exit country goes to ArtiHop 0.3+, which only uses exits in that country, in the 2-hop
        // mode too. Before, every location setting was ignored with ArtiHop and only this log said so.
        var exitCountrySupported = ArtiHopService.SupportsExitCountry(artiHopPath);
        var exitCountry = string.Empty;
        if (!IsAutomaticLocation(options.SelectedLocation))
        {
            exitCountry = TorNodeDatabaseService.NormalizeSelectionToCountryCode(
                options.SelectedLocation,
                _nodeDatabaseService.GetCountryStatsWithoutLookup()) ?? string.Empty;
            if (!exitCountrySupported)
            {
                RaiseLog("This ArtiHop build cannot choose the exit country, so the Exit Location is not used. Update OnionHop's ArtiHop, or use the Classic engine.");
                exitCountry = string.Empty;
            }
            else if (string.IsNullOrWhiteSpace(exitCountry))
            {
                RaiseLog($"Exit Location '{options.SelectedLocation}' is not a country ArtiHop can use; exits are chosen automatically.");
            }
            else
            {
                RaiseLog($"ArtiHop exit country: {exitCountry.ToUpperInvariant()}. Only exit relays in that country are used.");
            }
        }

        var ignored = DescribeSettingsArtiHopIgnores(options);
        if (ignored.Count > 0)
        {
            RaiseLog($"ArtiHop does not support {string.Join(", ", ignored)}, so {(ignored.Count == 1 ? "that setting is" : "those settings are")} not used. Use the Classic engine for {(ignored.Count == 1 ? "it" : "them")}.");
        }

        // ArtiHop (our Arti fork) now supports bridges + pluggable transports via Arti's native config.
        // Resolve the same reachability-filtered bridge set the other engines use, write it as an
        // Arti-format [bridges] TOML, and hand the path to ArtiHop via --bridges-config. With a bridge
        // the circuit is Bridge -> Middle -> Exit (3-hop): a 2-hop Bridge -> Exit path is rejected by
        // Tor exits, so bridges switch ArtiHop to standard 3-hop (see the mode selection below).
        string? bridgesConfigPath = null;
        if (options.UseTorBridges)
        {
            var torDir = Path.Combine(_baseDir, "tor");
            var hopBridgeLines = await _bridgeManager.GetBridgeLinesAsync(options, _ptConfig, RaiseLog, token).ConfigureAwait(false);
            if (hopBridgeLines.Count == 0)
            {
                var message = _bridgeManager.BridgeValidationMessage;
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)
                    ? "Bridges enabled but no bridge lines are configured."
                    : message);
            }

            hopBridgeLines = await FilterReachableBridgesAsync(hopBridgeLines, token).ConfigureAwait(false);
            hopBridgeLines = LimitBridgeLinesForLaunch(hopBridgeLines, RaiseLog);
            hopBridgeLines = await StartDnsttForwardersAsync(hopBridgeLines, token).ConfigureAwait(false);
            if (hopBridgeLines.Count == 0)
            {
                throw new InvalidOperationException("Bridges enabled but no usable bridges remained for ArtiHop.");
            }

            var pluginLines = _bridgeManager.GetClientTransportPlugins(options, hopBridgeLines, torDir, _ptConfig, RaiseLog);
            var hopPlugins = pluginLines
                .Select(TorBridgeManager.NormalizeClientTransportPlugin)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToList();

            var bridgesToml = ArtiService.BuildBridgesSection(new ArtiLaunchConfig
            {
                ArtiPath = artiHopPath,
                SocksPort = _activeSocksPort,
                BridgeLines = hopBridgeLines,
                TransportPlugins = hopPlugins
            }).TrimStart();

            var hopDataDir = Path.Combine(_baseDir, "artihop-data");
            Directory.CreateDirectory(hopDataDir);

            // Arti persists guard state in its state dir. Reusing it across connects with DIFFERENT
            // bridge sets poisons it: old bridges accumulate as "down" guards and arti reports
            // "No usable guards. Rejected N/N as down" instead of trying the bridges we just selected.
            // Give bridged ArtiHop its own arti state dir and wipe it each connect so the guard sample
            // always matches the current bridges. Keep the cache dir (consensus) so bootstrap stays fast.
            var hopStateDir = Path.Combine(hopDataDir, "arti-state");
            var hopCacheDir = Path.Combine(hopDataDir, "arti-cache");

            // Give bridged ArtiHop a dedicated arti state+cache, and wipe BOTH before every connect so
            // each attempt starts from a clean, consistent, fresh slate. This is the only configuration
            // that has worked reliably in testing; keeping either dir across connects has caused
            // "No usable guards. Rejected N/N as down" (stale guards from a prior bridge set) or
            // "...as unsuitable to purpose" (stale consensus / inconsistent state). Re-fetching the
            // consensus through the bridge costs only a few seconds, which is fine for a connect-and-stay
            // tunnel. (Wiping both together is essential - wiping only one leaves an inconsistent pair.)
            foreach (var staleDir in new[] { hopStateDir, hopCacheDir })
            {
                try
                {
                    if (Directory.Exists(staleDir))
                    {
                        Directory.Delete(staleDir, recursive: true);
                    }
                }
                catch
                {
                    // Best effort - a locked file just means arti re-validates that entry, no worse than before.
                }
            }
            Directory.CreateDirectory(hopStateDir);
            Directory.CreateDirectory(hopCacheDir);

            var storageSection =
                "[storage]\n" +
                $"state_dir = \"{ArtiService.EscapeTomlString(hopStateDir)}\"\n" +
                $"cache_dir = \"{ArtiService.EscapeTomlString(hopCacheDir)}\"\n\n";

            bridgesConfigPath = Path.Combine(hopDataDir, "onionhop-artihop-bridges.toml");
            await File.WriteAllTextAsync(bridgesConfigPath, storageSection + bridgesToml + "\n", token).ConfigureAwait(false);
            RaiseLog($"ArtiHop: connecting through {hopBridgeLines.Count} bridge(s) via native Arti pluggable-transport support.");
        }

        // ArtiHop 0.2+ rotates circuits on request through a loopback control listener (New Identity).
        // Older builds reject --control and exit before their SOCKS port opens ("unexpected argument
        // '--control' found"), so it is only passed to builds that report support.
        int? controlPort = ArtiHopService.SupportsControlListener(artiHopPath) ? FindFreeLoopbackPort() : null;

        // Bridges force 3-hop (see ArtiHopNormalMode): a 2-hop "bridge -> exit" circuit is rejected by
        // Tor exits, so when bridges are in use run ArtiHop in standard 3-hop mode (the upfront log
        // above already explained this to the user). Without bridges, keep the signature 2-hop circuit.
        var usingBridges = !string.IsNullOrWhiteSpace(bridgesConfigPath);
        var artiHopMode = usingBridges
            ? OnionHopConnectOptions.ArtiHopNormalMode
            : OnionHopConnectOptions.ArtiHopShortMode;

        await _artiHopService.StartAsync(new ArtiHopLaunchConfig
        {
            ArtiHopPath = artiHopPath,
            SocksPort = _activeSocksPort,
            SocksListenAddress = _activeProxyBindAddress,
            ControlPort = controlPort,
            Mode = artiHopMode,
            WorkingDirectory = Path.GetDirectoryName(artiHopPath),
            BridgesConfigPath = bridgesConfigPath,
            ExitCountry = exitCountry,
            ExitCountrySupported = exitCountrySupported
        }, token).ConfigureAwait(false);

        var hopLabel = usingBridges ? "3-hop" : "2-hop";
        _connectionProgress = Math.Max(_connectionProgress, 0.82);
        _statusMessage = $"ArtiHop SOCKS runtime is ready ({hopLabel}).";
        RaiseLog($"ArtiHop SOCKS runtime is listening on {_activeProxyBindAddress}:{_activeSocksPort} (mode={artiHopMode}).");
        PublishStatus();
    }

    // Sets the interface this connect shares the proxy on; returns why the requested one cannot be used.
    private string? ResolveLanShare(OnionHopConnectOptions options)
    {
        _lanShareAddress = null;
        if (!options.AllowLanProxyAccess || string.IsNullOrWhiteSpace(options.LanBindAddress))
        {
            return null;
        }

        var resolved = LanAddressFinder.ResolveShareAddress(options.LanBindAddress);
        if (resolved == null)
        {
            return $"{options.LanBindAddress.Trim()} is not a network interface or IPv4 address of this computer, so the proxy cannot be shared on it.";
        }

        _lanShareAddress = resolved.Address;
        return null;
    }

    // Shares the proxy on the one chosen interface. Tor listens there itself (a second SocksPort,
    // which keeps its per-device circuit isolation); Arti, ArtiHop and the HTTP proxy listen on
    // loopback only, so a relay forwards that interface's connections to them.
    private void StartLanShareRelays()
    {
        if (_lanShareAddress is not { } lan)
        {
            return;
        }

        if (!string.Equals(_activeTorEngine, OnionHopConnectOptions.TorEngineClassic, StringComparison.Ordinal))
        {
            // Sharing SOCKS is the point of LAN access, so failing here fails the connect.
            StartLanShareRelay(lan, _activeSocksPort, "SOCKS");
        }

        if (_activeHttpPort is { } httpPort)
        {
            try
            {
                StartLanShareRelay(lan, httpPort, "HTTP");
            }
            catch (Exception ex)
            {
                RaiseLog(ex.Message);
            }
        }
    }

    private void StartLanShareRelay(IPAddress lan, int port, string label)
    {
        try
        {
            var relay = TcpRelay.Start(new IPEndPoint(lan, port), new IPEndPoint(IPAddress.Loopback, port));
            lock (_lanShareRelays)
            {
                _lanShareRelays.Add(relay);
            }

            RaiseLog($"{label} proxy shared on {lan}:{port}.");
        }
        catch (SocketException ex)
        {
            throw new InvalidOperationException($"Could not share the {label} proxy on {lan}:{port}: {ex.Message}", ex);
        }
    }

    private void StopLanShareRelays()
    {
        List<TcpRelay> relays;
        lock (_lanShareRelays)
        {
            relays = [.. _lanShareRelays];
            _lanShareRelays.Clear();
        }

        foreach (var relay in relays)
        {
            relay.Dispose();
        }
    }

    private async Task StartHttpProxyBridgeAsync(CancellationToken token)
    {
        if (!_activeHttpPort.HasValue)
        {
            return;
        }

        try
        {
            await _httpProxyBridgeService.StartAsync(new HttpProxyBridgeConfig
            {
                ListenAddress = _activeProxyBindAddress,
                ListenPort = _activeHttpPort.Value,
                SocksProxyHost = "127.0.0.1",
                SocksProxyPort = _activeSocksPort
            }, token).ConfigureAwait(false);

            RaiseLog($"HTTP proxy bridge enabled on {_activeProxyBindAddress}:{_activeHttpPort.Value} (upstream SOCKS 127.0.0.1:{_activeSocksPort}).");
            RaiseLog("HTTP proxy note: HTTP/HTTPS traffic is proxied through SOCKS; ICMP ping is not supported.");
        }
        catch (Exception ex)
        {
            RaiseLog($"HTTP proxy bridge failed to start: {ex.Message}. Falling back to SOCKS-only.");
            _activeHttpPort = null;
        }
    }

    private async Task StartSingBoxVpnAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        StartupLogger.Write($"StartSingBoxVpnAsync: VPN mode, isAdmin={PlatformHelper.IsAdministrator()}");
        RaiseLog("StartSingBoxVpnAsync: Starting VPN setup...");
        if (!ShouldPrepareMacPrivilegedTunnel(options))
        {
            _ = StopSingBoxProcess();
        }

        var tunCoreMode = NormalizeTunCoreMode(options.TunCoreMode);
        _activeVpnCoreMode = tunCoreMode;
        _singBoxLogProcessor.SetSourceLabel(tunCoreMode);
        if (string.Equals(tunCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal) &&
            (!string.Equals(options.TunStackMode, OnionHopConnectOptions.DefaultTunStackMode, StringComparison.OrdinalIgnoreCase) || !options.TunStrictRoute))
        {
            RaiseLog("xray currently ignores TUN stack and strict-route tuning; using xray defaults.");
        }

        VpnLaunchConfig config;
        if (ShouldPrepareMacPrivilegedTunnel(options) && _preparedMacVpnLaunchConfig != null)
        {
            RaiseLog("StartSingBoxVpnAsync: Reusing prepared macOS VPN launch config.");
            config = _preparedMacVpnLaunchConfig;
        }
        else
        {
            config = await BuildVpnLaunchConfigAsync(options, token).ConfigureAwait(false);
        }

        // Verify Tor's SOCKS port is actually accepting connections before starting the VPN engine.
        // With bridges, Tor may report 100% bootstrap but need a moment for the SOCKS listener.
        if (!await WaitForSocksPortReadyAsync(_activeSocksPort, token).ConfigureAwait(false))
        {
            RaiseLog($"Warning: Tor SOCKS port {_activeSocksPort} not responding after bootstrap. Proceeding anyway.");
        }

        var selectedCorePath = string.Equals(tunCoreMode, OnionHopConnectOptions.TunCoreXray, StringComparison.Ordinal)
            ? config.XrayPath
            : config.SingBoxPath;
        var isAdmin = PlatformHelper.IsAdministrator();
        RaiseLog($"StartSingBoxVpnAsync: IsAdmin={isAdmin}, Core={tunCoreMode}, CorePath={selectedCorePath}");

        // From here on a direct lookup can come out of the tunnel (see LookUpDirectIpAsync).
        _tunnelMayBeUp = true;
        Interlocked.Increment(ref _tunnelSerial);

        if (OperatingSystem.IsWindows() && !isAdmin)
        {
            RaiseLog("StartSingBoxVpnAsync: Calling TryStartVpnAsync via admin helper...");
            var result = await _adminHelper.TryStartVpnAsync(config).ConfigureAwait(false);
            RaiseLog($"StartSingBoxVpnAsync: TryStartVpnAsync returned Success={result.Success}, Error={result.Error ?? "none"}");
            if (!result.Success)
            {
                var drained = await _adminHelper.DrainLogsAsync().ConfigureAwait(false);
                foreach (var logLine in drained)
                {
                    ProcessSingBoxLogLine(logLine);
                }

                var details = string.IsNullOrWhiteSpace(result.Error) ? "Unknown error." : result.Error;

                throw new InvalidOperationException($"Unable to start elevated VPN helper: {details}");
            }

            StartAdminVpnMonitor(options);
            return;
        }

        if (OperatingSystem.IsMacOS() && !isAdmin)
        {
            if (MacNetworkExtensionService.IsConfigured(RaiseLog))
            {
                RaiseLog($"StartSingBoxVpnAsync: Starting macOS Network Extension tunnel '{MacNetworkExtensionService.ServiceName}'...");
                if (!MacNetworkExtensionService.TryStart(RaiseLog))
                {
                    throw new InvalidOperationException(
                        $"Unable to start macOS Network Extension tunnel '{MacNetworkExtensionService.ServiceName}'.");
                }

                _macNetworkExtensionActive = true;
                return;
            }

            RaiseLog(_preparedMacVpnLaunchConfig != null
                ? "StartSingBoxVpnAsync: Reusing prepared macOS administrator tunnel session."
                : "StartSingBoxVpnAsync: macOS will request administrator privileges for tunnel setup.");
        }

        if (!isAdmin && !OperatingSystem.IsMacOS())
        {
            if (!OperatingSystem.IsLinux())
            {
                throw new InvalidOperationException("TUN/VPN mode requires elevated privileges (run as Administrator/root).");
            }

            if (!VpnService.CanElevateWithPkexec)
            {
                throw new InvalidOperationException(BuildLinuxTunElevationHelp());
            }

            RaiseLog("TUN/VPN mode: asking for your password through polkit (pkexec) to start the tunnel. Only the tunnel runs as root; OnionHop keeps running as you.");
            if (options.KillSwitchEnabled)
            {
                RaiseLog("The kill switch needs OnionHop itself to run as root on Linux, so it cannot block traffic while only the tunnel runs as root.");
            }
        }

        await _vpnService.StartAsync(config, token).ConfigureAwait(false);
    }

    // TUN/VPN mode on Linux creates a system TUN device, which needs root. Without root, the tunnel
    // core is started through polkit's pkexec, like the macOS administrator prompt (#90). This help is
    // for systems without pkexec. Running a packaged AppImage under plain `sudo` usually fails
    // silently (the GUI can't reach the user's X/Wayland display), so give the user the exact,
    // env-preserving command for their actual launch target instead of a generic "run as root" error.
    private static string BuildLinuxTunElevationHelp()
    {
        var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
        var launchTarget = !string.IsNullOrWhiteSpace(appImage)
            ? appImage
            : (Environment.ProcessPath ?? "OnionHop");

        return
            "TUN/VPN mode needs root on Linux (it creates a system TUN device). OnionHop asks for it through polkit, " +
            "but pkexec is not installed (install the pkexec or policykit-1 package). Proxy Mode works without root. " +
            "Or quit OnionHop and relaunch it elevated while keeping your graphical session, e.g.:\n" +
            $"    sudo -E \"{launchTarget}\"\n" +
            "If the window does not appear (common on Wayland), first run:  xhost +SI:localuser:root  then the sudo command above.";
    }

    private async Task PrepareMacPrivilegedTunnelAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        if (!ShouldPrepareMacPrivilegedTunnel(options))
        {
            return;
        }

        var config = await BuildVpnLaunchConfigAsync(options, token).ConfigureAwait(false);
        await _vpnService.PrepareMacPrivilegedTunnelAsync(config, token).ConfigureAwait(false);
        _preparedMacVpnLaunchConfig = config;
    }

    private void ClearPreparedMacVpnLaunchConfig()
    {
        _preparedMacVpnLaunchConfig = null;
    }

    private async Task<VpnLaunchConfig> BuildVpnLaunchConfigAsync(OnionHopConnectOptions options, CancellationToken token)
    {
        var tunCoreMode = NormalizeTunCoreMode(options.TunCoreMode);
        var vpnDir = Path.Combine(_baseDir, "vpn");
        var singBoxPath = Path.Combine(vpnDir, PlatformHelper.SingBoxBinaryName);
        var xrayPath = Path.Combine(vpnDir, PlatformHelper.XrayBinaryName);
        var wintunPath = PlatformHelper.NeedsWintun
            ? Path.Combine(vpnDir, PlatformHelper.WintunLibraryName)
            : null;
        var doh = DohSettingsResolver.Resolve(options);
        if (options.UseCensoredMode &&
            string.Equals(options.SelectedDnsProvider, OnionHopConnectOptions.DnsProviderAuto, StringComparison.Ordinal))
        {
            var dohResolution = await DohSettingsResolver.ResolveWithHealthFallbackAsync(options, RaiseLog, token).ConfigureAwait(false);
            doh = dohResolution.Settings;
        }

        // Tor-only mode (#94) lets the tunnel core out so it can carry Tor's own connections past the
        // tunnel. Nothing else may leave that way while the mode is on: no split tunneling and no
        // routes around Tor, only the upstream proxy Tor itself connects through.
        var torOnly = TorOnlyFirewall.IsOn;
        if (torOnly && (options.UseHybridRouting
            || !string.IsNullOrWhiteSpace(options.BypassRoutingRules)
            || !string.IsNullOrWhiteSpace(options.BypassCountries)
            || !string.IsNullOrWhiteSpace(options.BypassSiteCategories)))
        {
            RaiseLog("Tor-only mode is on, so split tunneling and the routes set to bypass Tor are not used.");
        }

        return new VpnLaunchConfig
        {
            SingBoxPath = singBoxPath,
            XrayPath = xrayPath,
            WintunPath = wintunPath,
            VpnCoreMode = tunCoreMode,
            HybridRouting = options.UseHybridRouting && !torOnly,
            SecureDns = options.UseCensoredMode,
            SocksPort = _activeSocksPort,
            DohServer = doh.Server,
            DohServerPort = doh.Port,
            DohPath = doh.Path,
            TorAppProcessNames = torOnly ? Array.Empty<string>() : ResolveHybridTorApps(options),
            BypassAppProcessNames = torOnly ? Array.Empty<string>() : TorLogHelper.ParseProcessNames(options.HybridBypassApps, OperatingSystem.IsWindows(), ResolveHybridTorApps(options)),
            BypassRoutingEntries = WithUpstreamProxyBypass(torOnly ? Array.Empty<string>() : ParseRoutingRules(options.BypassRoutingRules), options),
            BlockRoutingEntries = ParseRoutingRules(options.BlockRoutingRules),
            BypassCountryCodes = torOnly ? Array.Empty<string>() : ParseRoutingRules(options.BypassCountries),
            BlockCountryCodes = ParseRoutingRules(options.BlockCountries),
            BypassSiteCategories = torOnly ? Array.Empty<string>() : ParseRoutingRules(options.BypassSiteCategories),
            BlockSiteCategories = ParseRoutingRules(options.BlockSiteCategories),
            RouteAllWebTrafficThroughTor = options.HybridRouteAllWebTraffic,
            BlockQuicForTorApps = options.HybridBlockQuicForTorApps,
            BlockUdpTraffic = options.BlockUdpTraffic,
            TunStack = NormalizeTunStackModeForSingBox(options.TunStackMode),
            TunMtu = options.TunMtu,
            TunStrictRoute = options.TunStrictRoute,
            // Either the user asked for an IPv4-only tunnel, or a previous attempt was refused the
            // IPv6 address and we already fell back (#81).
            TunDisableIpv6 = options.TunDisableIpv6 || _tunIpv6FallbackApplied,
            ManageOnionResolver = ShouldManageOnionDnsInsideMacTun(options),
            OnionDnsNameServer = _activeDnsBindAddress,
            // With the kill switch on, which does not exist with split tunneling, a tunnel without Tor keeps
            // blocking after a crash. EndTunnelLeftByCrash then puts the real block in its place.
            EndsWithOnionHop = OperatingSystem.IsWindows() && PlatformHelper.IsAdministrator() && (!options.KillSwitchEnabled || options.UseHybridRouting)
        };
    }

    /// <summary>
    /// Keep the upstream proxy's own endpoint outside the tunnel. Tor dials that proxy to reach the
    /// network, so if the tunnel captured traffic to it, the proxy's connection would be sent back
    /// through Tor - which is itself trying to reach the network through that proxy - and the two
    /// deadlock instead of connecting (#80). A loopback proxy is already covered by the private-IP
    /// rule; this matters for a proxy on a LAN or public address. The entry is classified downstream,
    /// so an IP becomes an ip_cidr rule and a hostname becomes a domain rule.
    /// </summary>
    internal static IReadOnlyList<string> WithUpstreamProxyBypass(
        IReadOnlyList<string> entries, OnionHopConnectOptions options)
    {
        if (!options.UpstreamProxyEnabled || string.IsNullOrWhiteSpace(options.UpstreamProxyHost))
        {
            return entries;
        }

        var host = options.UpstreamProxyHost!.Trim();
        if (entries.Any(entry => string.Equals(entry?.Trim(), host, StringComparison.OrdinalIgnoreCase)))
        {
            return entries;
        }

        var combined = new List<string>(entries) { host };
        return combined;
    }

    /// <summary>
    /// True when a full-tunnel (non-hybrid) TUN connection is paired with an upstream proxy running on
    /// this machine. The tunnel routes every process except Tor's own, so the local proxy application's
    /// outbound traffic is captured and sent through Tor, which then tries to leave through that same
    /// proxy. Nothing in the config can exempt it (app bypass is a hybrid/split-tunnelling feature by
    /// design, so full-tunnel mode stays leak-resistant), so the user needs to know to switch modes.
    /// </summary>
    internal static bool IsLoopbackUpstreamProxyInFullTunnel(OnionHopConnectOptions options)
    {
        if (!options.UpstreamProxyEnabled
            || string.IsNullOrWhiteSpace(options.UpstreamProxyHost)
            || !IsTunMode(options)
            || options.UseHybridRouting)
        {
            return false;
        }

        var host = options.UpstreamProxyHost!.Trim();
        return IPAddress.TryParse(host, out var address)
            ? IPAddress.IsLoopback(address)
            : host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    // Fire-and-forget refresh of the configured geo rule-sets through the live Tor SOCKS proxy
    // (issue #68 follow-up). Runs in every connection mode: proxy-mode connects warm the cache for a
    // later TUN connect too. No-op when no geo routing is configured.
    // Tor's per-country circumvention settings (what Smart Connect follows in censored countries) are
    // refreshed through Tor once connected, at most daily: bridges.torproject.org is blocked in exactly
    // the countries that need them, and this way the request never shows on the local network either.
    // The first exit-IP lookup runs right after bootstrap, when the first circuits through a slow
    // bridge can take longer than its budget, and the IP then showed "--.--.--.--" for the whole
    // session (#89). Look again a few times while this connection lasts.
    private static readonly TimeSpan[] ExitIpRetryDelays = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];
    private int _exitIpRetrySerial;

    private void StartExitIpRetryIfUnknown()
    {
        if (IPAddress.TryParse(_currentIp?.Trim(), out _))
        {
            return;
        }

        // A newer connection's retries replace these.
        var serial = Interlocked.Increment(ref _exitIpRetrySerial);
        _ = Task.Run(async () =>
        {
            foreach (var delay in ExitIpRetryDelays)
            {
                await Task.Delay(delay).ConfigureAwait(false);
                if (serial != Volatile.Read(ref _exitIpRetrySerial) || !_isConnected || _isDisconnecting
                    || IPAddress.TryParse(_currentIp?.Trim(), out _))
                {
                    return;
                }

                try
                {
                    await RefreshIpAsync(updateStatusMessage: false, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            }
        });
    }

    /// <summary>
    /// An HTTP client whose requests go through the connected Tor SOCKS port, for the app's own lookups:
    /// sites that are blocked locally (Onionoo for the country and relay lists), and the update check,
    /// which must never go direct. Null while not connected. The caller disposes it.
    /// </summary>
    public HttpClient? CreateTorHttpClient(TimeSpan timeout, bool followRedirects = true)
    {
        var socksPort = _activeSocksPort;
        if (!_isConnected || _isDisconnecting || socksPort <= 0)
        {
            return null;
        }

        return Socks5HttpClient.Create("127.0.0.1", socksPort, timeout, followRedirects);
    }

    /// <summary>
    /// Checks that the connected Tor really carries traffic (#98): Tor can report itself ready on a
    /// network that lets almost none of its circuits through. Null while not connected.
    /// </summary>
    internal async Task<TorTrafficCheck.Result?> CheckTorCarriesTrafficAsync(CancellationToken token)
    {
        var socksPort = _activeSocksPort;
        if (!_isConnected || _isDisconnecting || socksPort <= 0)
        {
            return null;
        }

        return await TorTrafficCheck.RunThroughSocksAsync(socksPort, token).ConfigureAwait(false);
    }

    private void StartCircumventionSettingsBackgroundRefresh()
    {
        var socksPort = _activeSocksPort;
        if (socksPort <= 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var client = Socks5HttpClient.Create("127.0.0.1", socksPort, TimeSpan.FromSeconds(60));
                using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await CircumventionSettings.TryRefreshAsync(client, RaiseLog, budget.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        });
    }

    private void StartGeoRuleSetBackgroundRefresh(OnionHopConnectOptions options)
    {
        var tags = new List<string>();
        foreach (var code in VpnConfigBuilder.NormalizeCountryCodes(ParseRoutingRules(options.BypassCountries)))
        {
            tags.Add("geoip-" + code);
        }

        foreach (var code in VpnConfigBuilder.NormalizeCountryCodes(ParseRoutingRules(options.BlockCountries)))
        {
            tags.Add("geoip-" + code);
        }

        foreach (var cat in VpnConfigBuilder.NormalizeGeositeCategories(ParseRoutingRules(options.BypassSiteCategories)))
        {
            tags.Add("geosite-" + cat);
        }

        foreach (var cat in VpnConfigBuilder.NormalizeGeositeCategories(ParseRoutingRules(options.BlockSiteCategories)))
        {
            tags.Add("geosite-" + cat);
        }

        if (tags.Count == 0)
        {
            return;
        }

        var socksPort = _activeSocksPort;
        _ = Task.Run(async () =>
        {
            try
            {
                await GeoRuleSetCache.RefreshAsync(
                    tags,
                    socksPort > 0 ? socksPort : null,
                    RaiseLog,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort background job; the remote rule-set path still works as before.
            }
        });
    }

    private static bool ShouldManageOnionDnsInsideMacTun(OnionHopConnectOptions options)
    {
        return options.OnionDnsProxyEnabled &&
               OperatingSystem.IsMacOS() &&
               IsTunMode(options) &&
               !MacNetworkExtensionService.IsConfigured();
    }

    private static bool ShouldPrepareMacPrivilegedTunnel(OnionHopConnectOptions options)
    {
        return OperatingSystem.IsMacOS() &&
               IsTunMode(options) &&
               !PlatformHelper.IsAdministrator() &&
               !MacNetworkExtensionService.IsConfigured();
    }

    private static IReadOnlyList<string> ResolveHybridTorApps(OnionHopConnectOptions options)
    {
        var apps = new List<string>(PlatformHelper.DefaultBrowserProcessNames);
        apps.AddRange(ParseProcessNames(options.HybridTorApps));

        return apps
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<string> ParseProcessNames(string? text) => TorLogHelper.ParseProcessNames(text);

    // Split a routing-rules text box (domains / IP ranges) into individual entries by line or comma.
    private static IReadOnlyList<string> ParseRoutingRules(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        return text.Split(new[] { '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool? ParseToggleMode(string? mode) => TorLogHelper.ParseToggleMode(mode);
    private static string? ParseConnectionPaddingMode(string? mode) => TorLogHelper.ParseConnectionPaddingMode(mode);
    private static string NormalizeTunCoreMode(string? mode) => string.Equals(mode, OnionHopConnectOptions.TunCoreXray, StringComparison.OrdinalIgnoreCase)
        ? OnionHopConnectOptions.TunCoreXray
        : OnionHopConnectOptions.TunCoreSingBox;
    private static string NormalizeTunStackModeForSingBox(string? mode) => TorLogHelper.NormalizeTunStackModeForSingBox(mode);

    private static async Task<bool> WaitForSocksPortReadyAsync(int port, CancellationToken token, int maxWaitMs = 5000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < maxWaitMs)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                await client.ConnectAsync(System.Net.IPAddress.Loopback, port, token).ConfigureAwait(false);
                return true;
            }
            catch (System.Net.Sockets.SocketException)
            {
                await Task.Delay(250, token).ConfigureAwait(false);
            }
        }

        return false;
    }

    private void StartAdminVpnMonitor(OnionHopConnectOptions options)
    {
        _adminVpnMonitorCts?.Cancel();
        _adminVpnMonitorCts = new CancellationTokenSource();
        var token = _adminVpnMonitorCts.Token;

        _ = Task.Run(async () =>
        {
            var missedAnswers = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(AdminVpnMonitorInterval, token).ConfigureAwait(false);
                    if (_isConnecting)
                    {
                        // Nothing can be torn down yet. The connect is through in a moment, or fails
                        // and stops this monitor.
                        continue;
                    }

                    if (_activeOptions is { } active && !ReferenceEquals(active, options))
                    {
                        // Left over from an earlier session, which ended while its tunnel was restarted.
                        return;
                    }

                    var status = await _adminHelper.GetStatusAsync().ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                    {
                        // The tunnel was stopped on purpose meanwhile.
                        return;
                    }

                    if (status == null)
                    {
                        if (_adminHelper.IsConnected && ++missedAnswers < MaxMissedHelperAnswers)
                        {
                            RaiseLog("The administrator helper is slow to answer. Waiting for it.");
                            continue;
                        }

                        RaiseLog("VPN helper unavailable. Disconnecting...");
                        _connectionStatus = "VPN stopped";
                        _statusMessage = "VPN helper unavailable. Disconnecting...";
                        PublishStatus();

                        // The tunnel ends with its helper, or runs on with nobody watching it. Only a new
                        // helper can raise the block, which brings up another permission prompt.
                        _adminHelper.DropConnection();
                        await TripKillSwitchIfEnabledAsync("the administrator helper stopped").ConfigureAwait(false);
                        await DisconnectAsync(force: true).ConfigureAwait(false);
                        return;
                    }

                    missedAnswers = 0;
                    var logLines = await _adminHelper.DrainLogsAsync().ConfigureAwait(false);
                    foreach (var logLine in logLines)
                    {
                        ProcessSingBoxLogLine(logLine);
                    }

                    if (status.VpnRunning)
                    {
                        continue;
                    }

                    if (_isDisconnecting || !_isConnected || !IsTunMode(options))
                    {
                        return;
                    }

                    await TripKillSwitchIfEnabledAsync("the tunnel stopped unexpectedly").ConfigureAwait(false);

                    // The tunnel only died because Windows refused the IPv6 address on the adapter.
                    // Rebuild it IPv4-only and carry on instead of tearing the connection down (#81):
                    // Tor is already up at this point, so this recovers the session rather than
                    // making the user reconnect.
                    if (await TryRestartTunnelWithoutIpv6Async(options).ConfigureAwait(false))
                    {
                        await LiftKillSwitchAfterRecoveryAsync().ConfigureAwait(false);
                        continue;
                    }

                    RaiseLog($"VPN helper reports tunnel stopped (exit code {status.VpnExitCode?.ToString() ?? "unknown"}). Disconnecting...");
                    _connectionStatus = "VPN stopped";
                    _statusMessage = "VPN tunnel stopped unexpectedly. Disconnecting...";
                    PublishStatus();
                    await DisconnectAsync(force: true).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    RaiseLog($"VPN helper monitor failed: {ex.Message}");
                }
            }
        }, token);
    }

    /// <summary>
    /// Brings the tunnel back up without an IPv6 address after it died because Windows would not
    /// assign one to the adapter (#81). Some machines refuse this for a freshly created tunnel
    /// adapter even though IPv6 works fine on their normal adapters, so keying off "is IPv6 enabled"
    /// is not enough: what matters is that the assignment actually failed. Only ever retried once,
    /// and an IPv4-only tunnel loses nothing that was working, since the IPv6 half never came up.
    /// Returns true when the tunnel was restarted. The helper's tunnel then has a new monitor, too.
    /// </summary>
    private async Task<bool> TryRestartTunnelWithoutIpv6Async(OnionHopConnectOptions options)
    {
        if (!_sawTunIpv6AddressFailure || _tunIpv6FallbackApplied || _isDisconnecting || !_isConnected)
        {
            return false;
        }

        _tunIpv6FallbackApplied = true;
        _sawTunIpv6AddressFailure = false;
        RaiseLog("The tunnel could not be given an IPv6 address on this system, which stopped it. " +
                 "Rebuilding the tunnel without IPv6 and retrying.");

        // A token of its own: starting a tunnel first stops the old one, which cancels the monitor
        // that waits here for the restart. With the monitor's token the restart canceled itself.
        var restart = new CancellationTokenSource();
        _tunnelRestartCts = restart;
        try
        {
            await StartSingBoxVpnAsync(options, restart.Token).ConfigureAwait(false);
            restart.Token.ThrowIfCancellationRequested();
            RaiseLog("Tunnel restarted without IPv6.");
            return true;
        }
        catch (OperationCanceledException) when (restart.IsCancellationRequested)
        {
            // The session ended meanwhile. A tunnel that still came up has no Tor behind it and would
            // block everything. A new session has its own options and replaces the tunnel itself.
            if (_activeOptions == null || ReferenceEquals(_activeOptions, options))
            {
                _ = StopSingBoxProcess();
            }

            throw;
        }
        catch (Exception ex)
        {
            RaiseLog($"Retrying the tunnel without IPv6 failed: {ex.Message}");
            return false;
        }
    }

    private void OnTorExited(object? sender, EventArgs e)
    {
        if (_isDisconnecting)
        {
            return;
        }

        var exitCode = _torService.ExitCode ?? 0;
        var recentOutput = _torService.RecentOutput;
        RaiseLog($"Tor exited with code {exitCode}.");
        if (!string.IsNullOrWhiteSpace(recentOutput))
        {
            RaiseLog($"Tor recent output:\n{recentOutput}");
        }

        // If Tor dies while we're connecting, fail fast instead of waiting for the connect timeout.
        if (_isConnecting)
        {
            var message = $"Tor exited with code {exitCode}.";
            if (!string.IsNullOrWhiteSpace(recentOutput))
            {
                message += $"\n\nTor output:\n{recentOutput}";
            }
            _bootstrapSource?.TrySetException(new InvalidOperationException(message));
            return;
        }

        if (_isConnected)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await TripKillSwitchIfEnabledAsync("Tor stopped unexpectedly").ConfigureAwait(false);
                    _connectionStatus = "Tor stopped";
                    _statusMessage = $"Tor stopped unexpectedly (exit code {exitCode}). Disconnecting...";
                    _connectionProgress = 0;
                    PublishStatus();
                    await DisconnectAsync(force: true).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }
    }

    private void OnTorDataReceived(object? sender, string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        if (line.Contains("Bootstrapped", StringComparison.OrdinalIgnoreCase))
        {
            var percent = ExtractProgress(line);
            _bootstrapPercent = percent;
            _connectionProgress = percent / 100d;
            var summary = ExtractBootstrapSummary(line);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                _bootstrapSummary = summary;
                if (_isConnecting)
                {
                    _statusMessage = summary;
                }
            }

            PublishStatus();
            if (percent >= 100)
            {
                _bootstrapSource?.TrySetResult(true);
            }

            return;
        }

        if (IsFatalTorBootstrapLine(line))
        {
            _bootstrapSource?.TrySetException(new InvalidOperationException(line));
            return;
        }

        if (IsTorProxyHandshakeFailureLine(line))
        {
            RecordRecentTorProxyFailure();
        }

        if (ShouldLogTorLine(line))
        {
            if (_isConnecting
                && !_snowflakeAmpHintShown
                && _activeOptions is { UseTorBridges: true, UseSnowflakeAmp: false } options
                && string.Equals(options.SelectedBridgeType, "snowflake", StringComparison.OrdinalIgnoreCase)
                && (line.Contains(PlatformHelper.SnowflakeClientBinaryName, StringComparison.OrdinalIgnoreCase)
                    || line.Contains(PlatformHelper.LyrebirdBinaryName, StringComparison.OrdinalIgnoreCase))
                && line.Contains("broker failure", StringComparison.OrdinalIgnoreCase))
            {
                _snowflakeAmpHintShown = true;
                _statusMessage = "Snowflake broker unreachable. Try enabling AMP cache in Settings → Network.";
                PublishStatus();
            }

            RaiseLog($"Tor log: {line}");
        }
    }

    private static readonly Regex AnsiEscapeRegex = new("\\[[0-9;]*m", RegexOptions.Compiled);

    private static string StripAnsi(string line) =>
        AnsiEscapeRegex.Replace(line.Replace(((char)27).ToString(), string.Empty, StringComparison.Ordinal), string.Empty);

    private void OnArtiOutputReceived(object? sender, string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        line = StripAnsi(line);
        if (ShouldLogTorLine(line) || line.Contains("arti", StringComparison.OrdinalIgnoreCase))
        {
            RaiseLog($"Arti log: {line}");
        }
    }

    private void OnArtiExited(object? sender, EventArgs e)
    {
        if (_isDisconnecting)
        {
            return;
        }

        var exitCode = _artiService.ExitCode ?? 0;
        var recentOutput = _artiService.RecentOutput;
        RaiseLog($"Arti exited with code {exitCode}.");
        if (!string.IsNullOrWhiteSpace(recentOutput))
        {
            RaiseLog($"Arti recent output:\n{recentOutput}");
        }

        if (_isConnecting)
        {
            var message = $"Arti exited with code {exitCode}.";
            if (!string.IsNullOrWhiteSpace(recentOutput))
            {
                message += $"\n\nArti output:\n{recentOutput}";
            }

            _bootstrapSource?.TrySetException(new InvalidOperationException(message));
            return;
        }

        if (_isConnected)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await TripKillSwitchIfEnabledAsync("Arti stopped unexpectedly").ConfigureAwait(false);
                    _connectionStatus = "Tor stopped";
                    _statusMessage = $"Arti stopped unexpectedly (exit code {exitCode}). Disconnecting...";
                    _connectionProgress = 0;
                    PublishStatus();
                    await DisconnectAsync(force: true).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }
    }

    private void OnArtiHopOutputReceived(object? sender, string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        line = StripAnsi(line);

        // ArtiHop 0.2+ reports its bootstrap the way Tor's "Bootstrapped N%" lines do: show it on the
        // connect bar (between "started" at 20% and "SOCKS ready" at 82%) instead of the log.
        if (TorLogHelper.TryParseArtiHopBootstrap(line, out var percent, out var stage))
        {
            _bootstrapPercent = percent;
            if (stage is not null)
            {
                _bootstrapSummary = stage;
            }

            if (_isConnecting)
            {
                _connectionProgress = Math.Max(_connectionProgress, 0.2 + (0.6 * percent / 100d));
                _statusMessage = stage is null ? $"ArtiHop bootstrapping ({percent}%)" : $"ArtiHop: {stage} ({percent}%)";
                PublishStatus();
            }

            return;
        }

        if (ShouldLogTorLine(line) || line.Contains("artihop", StringComparison.OrdinalIgnoreCase) || line.Contains("arti", StringComparison.OrdinalIgnoreCase))
        {
            RaiseLog($"ArtiHop log: {line}");
        }
    }

    private void OnArtiHopExited(object? sender, EventArgs e)
    {
        if (_isDisconnecting)
        {
            return;
        }

        var exitCode = _artiHopService.ExitCode ?? 0;
        var recentOutput = _artiHopService.RecentOutput;
        RaiseLog($"ArtiHop exited with code {exitCode}.");
        if (!string.IsNullOrWhiteSpace(recentOutput))
        {
            RaiseLog($"ArtiHop recent output:\n{recentOutput}");
        }

        if (_isConnecting)
        {
            // recentOutput was already written to the log above; keep the exception one line so the
            // Home status shows a concise reason instead of a wall of engine output.
            _bootstrapSource?.TrySetException(new InvalidOperationException(
                $"ArtiHop exited with code {exitCode} before the connection was ready. See the Logs tab for details."));
            return;
        }

        if (_isConnected)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await TripKillSwitchIfEnabledAsync("ArtiHop stopped unexpectedly").ConfigureAwait(false);
                    _connectionStatus = "Tor stopped";
                    _statusMessage = $"ArtiHop stopped unexpectedly (exit code {exitCode}). Disconnecting...";
                    _connectionProgress = 0;
                    PublishStatus();
                    await DisconnectAsync(force: true).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }
    }

    private void OnVpnOutputLine(string line)
    {
        ProcessSingBoxLogLine(line);
    }

    private void ProcessSingBoxLogLine(string? data)
    {
        // Windows can refuse to attach an IPv6 address to a freshly created tunnel adapter even when
        // IPv6 is enabled on the machine's normal adapters, and the tunnel treats that as fatal (#81).
        // Remember it so the tunnel can be brought back up IPv4-only instead of just dying.
        if (!string.IsNullOrEmpty(data) && IsTunIpv6AddressFailure(data))
        {
            _sawTunIpv6AddressFailure = true;
        }

        var line = _singBoxLogProcessor.ProcessLine(data);
        if (line != null)
        {
            _singBoxLogProcessor.TrackWebTunnelBridgeHealth(line, GetActiveBridgeTypeForRuntimeHealth, _bridgeManager, RaiseLog);
        }
    }

    /// <summary>
    /// True for the tunnel's "could not put an IPv6 address on the TUN adapter" startup failure, e.g.
    /// "configure tun interface: set ipv6 address: Element not found". Matched on the distinctive
    /// phrase rather than the trailing OS error, which differs between machines and locales.
    /// </summary>
    internal static bool IsTunIpv6AddressFailure(string line) =>
        line.Contains("set ipv6 address", StringComparison.OrdinalIgnoreCase);

    private void OnSingBoxExited(object? sender, EventArgs e)
    {
        int exitCode;
        try
        {
            exitCode = _vpnService.ExitCode ?? 0;
        }
        catch
        {
            exitCode = -1;
        }

        RaiseLog($"{_activeVpnCoreMode} exited with code {exitCode}.");

        if (_isConnected && !_isDisconnecting)
        {
            // Started here rather than inside the task below: with administrator rights the block
            // goes up synchronously, before this handler returns, which keeps the gap in which
            // traffic can leave unprotected as short as possible.
            var killSwitch = TripKillSwitchIfEnabledAsync("the tunnel stopped unexpectedly");

            var lastLines = string.Join("\n", _singBoxLogProcessor.GetRecentLines());
            if (!string.IsNullOrWhiteSpace(lastLines))
            {
                RaiseLog($"VPN last logs before exit:\n{lastLines}");
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    // Let the block finish going up (or fail) first, so the teardown below knows
                    // whether there is a block to keep.
                    await killSwitch.ConfigureAwait(false);

                    // Same IPv6 recovery as the helper-managed path: if the tunnel only died because
                    // Windows would not assign it an IPv6 address, rebuild it IPv4-only rather than
                    // dropping a connection whose Tor side is already up (#81).
                    if (_activeOptions is { } activeOptions
                        && await TryRestartTunnelWithoutIpv6Async(activeOptions).ConfigureAwait(false))
                    {
                        await LiftKillSwitchAfterRecoveryAsync().ConfigureAwait(false);
                        return;
                    }

                    _connectionStatus = "VPN stopped";
                    _statusMessage = $"VPN tunnel stopped unexpectedly (exit code {exitCode}). Disconnecting...";
                    PublishStatus();
                    await DisconnectAsync(force: true).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }
    }

    private Task StopSingBoxProcess()
    {
        _adminVpnMonitorCts?.Cancel();
        _adminVpnMonitorCts = null;
        _singBoxLogProcessor.ClearConnectionTracking();

        if (OperatingSystem.IsMacOS() && _macNetworkExtensionActive)
        {
            if (!MacNetworkExtensionService.TryStop(RaiseLog))
            {
                RaiseLog("Failed to stop macOS Network Extension tunnel cleanly.");
            }

            _macNetworkExtensionActive = false;
            _singBoxLogProcessor.ClearRecentLines();
            return Task.CompletedTask;
        }

        if (OperatingSystem.IsWindows() && !WindowsAdmin.IsAdministrator())
        {
            var hadTunnel = _tunnelMayBeUp;
            _singBoxLogProcessor.ClearRecentLines();
            return Task.Run(async () =>
            {
                var stopped = await _adminHelper.StopVpnIfAvailableAsync(alsoLeftover: hadTunnel).ConfigureAwait(false);
                if (hadTunnel)
                {
                    _tunnelLeft = !stopped;
                }
            });
        }

        _vpnService.Stop();
        _singBoxLogProcessor.ClearRecentLines();
        return Task.CompletedTask;
    }

    private void StopTorProcess()
    {
        _torService.Stop();
        _artiService.Stop();
        _artiHopService.Stop();
        _dnsttForwarder.StopAll();
        _lastNewnymUtc = DateTime.MinValue;
    }

    private static bool IsFatalTorBootstrapLine(string line) => TorLogHelper.IsFatalTorBootstrapLine(line);
    private static bool IsTorProxyHandshakeFailureLine(string line) => TorLogHelper.IsTorProxyHandshakeFailureLine(line);
    private static bool ShouldLogTorLine(string line) => TorLogHelper.ShouldLogTorLine(line);

    private void ResetBridgeFailureTracking()
    {
        lock (_bridgeFailureLock)
        {
            _recentTorProxyFailures.Clear();
        }
    }

    private void RecordRecentTorProxyFailure()
    {
        lock (_bridgeFailureLock)
        {
            var now = DateTimeOffset.UtcNow;
            _totalTorProxyFailures++;
            _recentTorProxyFailures.Enqueue(now);
            while (_recentTorProxyFailures.Count > 0 &&
                   now - _recentTorProxyFailures.Peek() > AutomaticBridgeProxyFailureWindow)
            {
                _recentTorProxyFailures.Dequeue();
            }
        }
    }

    // On a bridged connect that fails, hint if the transport could not reach ANY bridge the pre-connect
    // scan found reachable. Same machine, bridges reachable by a plain TCP probe, yet the transport
    // (lyrebird / webtunnel-client) fails them all - which usually means a firewall or security tool is
    // blocking the transport helper process, or the bridges are dead at the protocol layer (#74).
    /// <summary>
    /// Where an attempt was when its time ran out says which part is blocked, where "timed out" alone
    /// did not (#89): before 5% the transport program never got going, below 10% nothing got through
    /// to a bridge or relay (a blocked address, or for Snowflake no proxy from the broker), below 20%
    /// a connection stood but the handshake through it never finished, and past that the route works
    /// and only Tor's directory download stalled. Arti and ArtiHop count their own percentages, so
    /// for them only the step is named.
    /// </summary>
    internal static string DescribeAttemptTimeout(int percent, string? summary, int transportFailures, bool torPhases)
    {
        var stage = percent switch
        {
            <= 0 => "nothing answered",
            < 5 => "the transport program did not get going",
            < 10 => "no connection to a bridge or relay got through",
            < 20 => "a connection was made, but the handshake through it did not finish",
            _ => "the route works, but the download through it stalled"
        };

        var step = string.IsNullOrWhiteSpace(summary) ? string.Empty : $" ({summary.Trim().TrimEnd('.')})";
        var failures = transportFailures > 0
            ? $" The transport reported {transportFailures} failed connection{(transportFailures == 1 ? "" : "s")}."
            : string.Empty;
        return torPhases
            ? $"Timed out at {percent}%{step}: {stage}.{failures}"
            : $"Timed out at {percent}%{step}.{failures}";
    }

    private void MaybeLogTransportBlockedHint()
    {
        const int minProxyFailures = 5;
        int failures;
        lock (_bridgeFailureLock)
        {
            failures = _totalTorProxyFailures;
        }

        if (_activeOptions is { UseTorBridges: true }
            && _lastReachableBridgeCount > 0
            && failures >= minProxyFailures)
        {
            RaiseLog(
                $"Note: the reachability scan found {_lastReachableBridgeCount} bridge(s) reachable, but the transport " +
                $"could not connect to any of them ({failures} \"general SOCKS server failure\" errors). That usually means " +
                "a firewall or security tool is blocking OnionHop's transport helper (lyrebird / webtunnel-client), or the " +
                "bridges are unusable at the protocol layer. If you run a firewall or security app, allow those helpers (or " +
                "quit it) and retry, or try a different transport.");
        }
    }

    private int CountRecentTorProxyFailures()
    {
        lock (_bridgeFailureLock)
        {
            var now = DateTimeOffset.UtcNow;
            while (_recentTorProxyFailures.Count > 0 &&
                   now - _recentTorProxyFailures.Peek() > AutomaticBridgeProxyFailureWindow)
            {
                _recentTorProxyFailures.Dequeue();
            }

            return _recentTorProxyFailures.Count;
        }
    }

    private string? GetActiveBridgeTypeForRuntimeHealth()
    {
        var options = _activeOptions;
        if (options is null || !options.UseTorBridges)
        {
            return null;
        }

        return options.SelectedBridgeType?.Trim();
    }

    private static int ExtractProgress(string line) => TorLogHelper.ExtractProgress(line);
    private static string? ExtractBootstrapSummary(string line) => TorLogHelper.ExtractBootstrapSummary(line);
    private static IReadOnlyList<int> ParseAllowedPorts(string? raw) => TorLogHelper.ParseAllowedPorts(raw);
    private static int NormalizePreferredProxyPort(int preferredPort, int fallbackPort) => TorLogHelper.NormalizePreferredProxyPort(preferredPort, fallbackPort);
    private static TimeSpan? ResolveConnectTimeout(int? configuredSeconds, TimeSpan automaticTimeout) => TorLogHelper.ResolveConnectTimeout(configuredSeconds, automaticTimeout);
    private static string BuildManualProxyHint(string bindAddress, int socksPort, int? httpPort) => TorLogHelper.BuildManualProxyHint(bindAddress, socksPort, httpPort);

    private static bool UsesSystemProxyScope(OnionHopConnectOptions options)
    {
        return !string.Equals(
            options.ProxyScopeMode,
            OnionHopConnectOptions.ProxyScopeLocalOnly,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the system's *entire* DNS should be pinned to Tor's resolver (Proxy Mode "full DNS
    /// leak protection"). This is fail-closed and only valid when system traffic is actually flowing
    /// through Tor: i.e. a system-proxy scope AND the proxy is applied. In "Local proxy only" scope
    /// (or with the system proxy pre-set OFF) system traffic goes direct, so forcing all DNS through
    /// Tor would strand every app's name resolution at a resolver its direct traffic can't reach —
    /// the "network stops working for all programs" regression. TUN mode handles DNS in the tunnel
    /// core, so the system-wide rule never applies there either. The narrower ".onion" rule is added
    /// separately by the caller and is unaffected by this decision.
    /// </summary>
    internal static bool ShouldRouteAllSystemDnsOverTor(OnionHopConnectOptions options, bool isTunMode)
    {
        return options.FullDnsOverTor
            && !isTunMode
            && UsesSystemProxyScope(options)
            && options.ApplySystemProxyOnConnect;
    }

    /// <summary>
    /// <see cref="ShouldRouteAllSystemDnsOverTor"/> for the running session. A bridge that is found by its
    /// name must not depend on it: once it has to connect again, the lookup would go to the Tor that waits
    /// for this bridge, and no program would find a name any more. The lines Tor got decide, not the
    /// chosen type: a list of the user's own can have anything in it.
    /// </summary>
    private bool ShouldRouteAllDnsNow(OnionHopConnectOptions options)
    {
        if (!ShouldRouteAllSystemDnsOverTor(options, IsTunMode(options)))
        {
            return false;
        }

        if (_bridgesNeedLookups)
        {
            RaiseLog("DNS leak protection: the bridges of this connection are found by their names, so only .onion lookups go to Tor and all others to your network's DNS. " +
                     DescribeLookupsOfBrowsers(options, OperatingSystem.IsWindows()));
        }

        return !_bridgesNeedLookups;
    }

    /// <summary>
    /// What is left of DNS leak protection in a session without the rule for all lookups. Chrome and Edge take
    /// a SOCKS proxy in the Windows settings for SOCKS4, which is given addresses and no names. The HTTP proxy
    /// of the other proxy behavior gets the names, and so do the SOCKS settings of macOS and Linux.
    /// </summary>
    internal static string DescribeLookupsOfBrowsers(OnionHopConnectOptions options, bool isWindows) =>
        isWindows && UsesSocksOnlySystemProxyScope(options) && options.ApplySystemProxyOnConnect
            ? "WARNING: with the proxy behavior \"System proxy (SOCKS browser/.onion)\", Chrome and Edge look up names themselves, so your provider sees which websites you open. " +
              "Choose \"System proxy (all apps)\" in Settings to prevent that."
            : "Apps that send host names through OnionHop's proxy still have them resolved by Tor.";

    /// <summary>
    /// Arti and ArtiHop answer no DNS queries, only classic Tor opens a port for them. A rule that sends
    /// the system's lookups to that port would leave every program outside the proxy without DNS, so a
    /// session with these engines sets none, and needs no administrator rights for it.
    /// </summary>
    public static OnionHopConnectOptions WithoutUnansweredDns(OnionHopConnectOptions options, Action<string> log)
    {
        var isArtiHop = string.Equals(options.TorEngineMode, OnionHopConnectOptions.TorEngineArtiHop, StringComparison.OrdinalIgnoreCase);
        var isArti = string.Equals(options.TorEngineMode, OnionHopConnectOptions.TorEngineArti, StringComparison.OrdinalIgnoreCase);
        if (!options.OnionDnsProxyEnabled || !(isArti || isArtiHop) || RequiresClassicTorEngine(options))
        {
            return options;
        }

        log(IsTunMode(options)
            ? "The tunnel sends DNS through Tor itself, so this session leaves the system's DNS settings alone."
            : $"DNS leak protection needs the Classic engine: {(isArtiHop ? "ArtiHop" : "Arti")} answers no DNS queries. This session leaves the system's DNS alone. " +
              DescribeLookupsOfBrowsers(options, OperatingSystem.IsWindows()));
        return options with { OnionDnsProxyEnabled = false, FullDnsOverTor = false };
    }

    private static bool UsesSocksOnlySystemProxyScope(OnionHopConnectOptions options)
    {
        return string.Equals(
            options.ProxyScopeMode,
            OnionHopConnectOptions.ProxyScopeSystemSocks,
            StringComparison.OrdinalIgnoreCase);
    }

    private static (string Address, int Port)? SelectOnionDnsEndpoint(out IReadOnlyList<string> attemptedCandidates)
    {
        var attempted = new List<string>();
        var candidates = BuildOnionDnsLoopbackCandidates();
        foreach (var candidate in candidates)
        {
            if (!IPAddress.TryParse(candidate, out var address))
            {
                continue;
            }

            attempted.Add(candidate);
            if (PortSelector.IsTcpAndUdpEndpointAvailable(address, DefaultDnsPort))
            {
                attemptedCandidates = attempted;
                return (candidate, DefaultDnsPort);
            }
        }

        attemptedCandidates = attempted;
        return null;
    }

    private static IReadOnlyList<string> BuildOnionDnsLoopbackCandidates()
    {
        var candidates = new List<string>
        {
            "127.0.0.1",
            "127.0.0.2",
            "127.0.0.53",
            "127.0.0.54",
            "127.0.0.100",
            "127.0.1.1",
            "::1"
        };

        for (var suffix = 3; suffix <= 32; suffix++)
        {
            candidates.Add($"127.0.0.{suffix}");
        }

        return candidates
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static IReadOnlyList<string> LimitBridgeLinesForLaunch(IReadOnlyList<string> bridgeLines, Action<string> log)
        => TorLogHelper.LimitBridgeLinesForLaunch(bridgeLines, MaxBridgeLinesForLaunch, MaxBridgeArgumentCharsForLaunch, log);

    /// <summary>
    /// From a set of bridge probe results, keep only the working ones, ordered fastest first. Pure
    /// selection logic, factored out for testing.
    /// </summary>
    internal static IReadOnlyList<string> SelectReachableBridges(IReadOnlyList<BridgeScanResult> results)
    {
        return results
            .Where(r => r.IsWorking)
            .OrderBy(r => r.PingMs ?? int.MaxValue)
            .Select(r => r.RawLine)
            .ToList();
    }

    // How long the whole reachability pre-scan is allowed to take. It runs many probes in parallel,
    // so the wall-clock is roughly one probe timeout, not the sum.
    private static readonly TimeSpan BridgeReachabilityScanBudget = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan BridgeReachabilityProbeTimeout = TimeSpan.FromSeconds(3);
    private const int BridgeReachabilityWorkers = 24;
    // Below this many candidates, scanning isn't worth the latency - just try them all.
    private const int BridgeReachabilityMinCandidates = 4;
    // Roughly how many bridges the scan can fully probe inside its time budget (workers running probes
    // back to back: workers * budget/probeTimeout). A pasted list larger than this can't all be probed
    // in time, so we shuffle it first and probe a random representative slice rather than always testing
    // whatever the user happened to paste at the top (which on a 400+ line list left the scan timing out
    // and falling back to the whole unfiltered, mostly-dead pile).
    private const int BridgeReachabilityProbeCapacity =
        BridgeReachabilityWorkers * 2; // 6s budget / 3s probe = 2 rounds

    /// <summary>
    /// TCP-probe the fetched bridge lines and return only the reachable ones, fastest first. Fronted
    /// transports (snowflake/meek/conjure/dnstt) have no fixed endpoint to ping, so they pass through
    /// unfiltered (the scanner reports them as "Fronted"/working when their broker answers). If the
    /// scan can't confirm anything (all blocked, or nothing probeable), the original list is returned
    /// so we never strip ourselves down to zero bridges on a flaky scan.
    /// </summary>
    private async Task<IReadOnlyList<string>> FilterReachableBridgesAsync(IReadOnlyList<string> bridgeLines, CancellationToken token)
    {
        if (bridgeLines.Count < BridgeReachabilityMinCandidates)
        {
            await ReportSmallBridgeListAsync(bridgeLines, token).ConfigureAwait(false);
            return bridgeLines;
        }

        // A very large pasted bridge list (hundreds) can't be probed in full inside the time budget, so
        // shuffle it first and let the budget sample a representative slice instead of always probing
        // whatever the user pasted at the top. (Auto/cached lists are already ranked and small, so they
        // pass straight through and keep their order.)
        var candidates = bridgeLines.Count > BridgeReachabilityProbeCapacity
            ? ShuffleBridgeLines(bridgeLines)
            : bridgeLines;

        // Collect results as they arrive so that if the scan is cancelled at its budget we still keep
        // every bridge that responded, instead of throwing the work away and handing Tor the whole
        // unfiltered (mostly dead) list.
        var collected = new ConcurrentBag<BridgeScanResult>();

        try
        {
            using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            scanCts.CancelAfter(BridgeReachabilityScanBudget);

            IReadOnlyList<BridgeScanResult> results;
            try
            {
                results = await BridgeScanService.ScanAsync(
                    candidates,
                    BridgeReachabilityWorkers,
                    BridgeReachabilityProbeTimeout,
                    new CollectingProgress(collected),
                    scanCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Budget elapsed before every bridge was probed (a big list). Use the ones that DID
                // respond so far rather than falling back to the unfiltered pile.
                results = collected.ToArray();
                RaiseLog($"Bridge reachability scan hit its {(int)BridgeReachabilityScanBudget.TotalSeconds}s budget after probing {results.Count} of {bridgeLines.Count}; using the ones that responded.");
            }

            // Keep working bridges ordered fastest-first; fronted/unparsed (no pingable endpoint) are
            // treated as usable and ordered after the timed ones.
            var working = SelectReachableBridges(results);

            if (working.Count == 0)
            {
                var probed = results.Count > 0 ? results.Count : candidates.Count;
                RaiseLog($"Bridge reachability scan: none of {probed} probed bridges responded; trying them anyway.");
                // Hand back only what we actually probed, not the full list - on a huge list the
                // unprobed remainder is the part most likely to be dead.
                return candidates;
            }

            var unreachableCount = results.Count - working.Count;
            _lastReachableBridgeCount = working.Count;
            RaiseLog($"Bridge reachability scan: {working.Count} reachable of {results.Count} probed (dropped {unreachableCount} blocked/dead), fastest first.");
            return await VerifyObfs4HandshakesAsync(working, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            RaiseLog($"Bridge reachability scan failed ({ex.Message}); using bridges without pre-filtering.");
            return bridgeLines;
        }
    }

    /// <summary>
    /// A relay pinned under Settings (often by the button on the Relays page) quietly overrides the exit
    /// location on Home: a reporter had "Automatic" there while every circuit had to end at one relay,
    /// and the log only showed it inside the long Tor arguments line.
    /// </summary>
    internal static string DescribePinnedExitRelay(string fingerprint, bool strict)
    {
        var shown = fingerprint.Trim();
        var message = $"Exit selection: all traffic leaves through the pinned exit relay {shown} " +
                      "(Settings, Advanced, Manual Exit Node Fingerprint), so the exit location on Home does not apply.";
        return strict
            ? message + " \"Strict manual exit fingerprint\" is on: if that relay is offline or blocked, nothing connects. Clear the field to let Tor choose."
            : message + " If that relay is unavailable, Tor uses another one.";
    }

    /// <summary>
    /// Why a pinned exit relay stops the connect, and what to do. Together with "Connect failed: " it
    /// has to fit the 140 characters of the Latest activity line on Home.
    /// </summary>
    internal static string DescribeUnavailablePinnedExit(string fingerprint, TorService.PinnedExitState state, bool strict)
    {
        var name = fingerprint.Trim().TrimStart('$');
        var shown = name.Length > 8 ? name[..8] + "..." : name;
        var what = state == TorService.PinnedExitState.NotAnExit ? "is not an exit relay" : "is offline or gone";
        return strict
            ? $"The exit relay you pinned ({shown}) {what}. Clear or change it under Settings, Advanced, to connect again."
            : $"The exit relay you pinned ({shown}) {what}, so Tor uses another one.";
    }

    /// <summary>
    /// A list this short goes to Tor as it is: leaving out one of three bridges on a flaky probe costs
    /// more than it saves. But when none of them answers, Tor only retries them until the attempt times
    /// out, and nothing in the log said why (a reporter's three webtunnel bridges, all blocked from
    /// their network). So probe them anyway, without filtering, and say what came out.
    /// </summary>
    private async Task ReportSmallBridgeListAsync(IReadOnlyList<string> bridgeLines, CancellationToken token)
    {
        if (bridgeLines.Count == 0 || bridgeLines.All(BridgeScanService.IsBrokerTransportLine))
        {
            // Nothing of their own to probe: Snowflake and the like only have a broker or front.
            return;
        }

        var collected = new ConcurrentBag<BridgeScanResult>();
        try
        {
            using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            scanCts.CancelAfter(BridgeReachabilityScanBudget);

            IReadOnlyList<BridgeScanResult> results;
            try
            {
                results = await BridgeScanService.ScanAsync(
                    bridgeLines,
                    BridgeReachabilityWorkers,
                    BridgeReachabilityProbeTimeout,
                    new CollectingProgress(collected),
                    scanCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                results = collected.ToArray();
            }

            RaiseLog(DescribeSmallBridgeListCheck(bridgeLines.Count, SelectReachableBridges(results).Count));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RaiseLog($"Bridge check skipped: {ex.Message}");
        }
    }

    internal static string DescribeSmallBridgeListCheck(int total, int responded)
    {
        var bridges = total == 1 ? "bridge" : "bridges";
        if (responded > 0)
        {
            return $"Bridge check: {responded} of {total} {bridges} responded.";
        }

        return total == 1
            ? "Bridge check: your bridge did not respond from this network; trying it anyway. " +
              "It may be blocked here or offline. If Tor does not connect, try Smart Connect or fresh bridges, " +
              "for example from the Telegram bot @GetBridgesBot."
            : $"Bridge check: none of your {total} {bridges} responded from this network; trying them anyway. " +
              "They may be blocked here or offline. If Tor does not connect, try Smart Connect or fresh bridges, " +
              "for example from the Telegram bot @GetBridgesBot.";
    }

    // The TCP reachability scan cannot tell that an obfs4 bridge is dead or blocked at the obfs4 layer
    // (a TCP connect still succeeds), so it hands Tor bridges that then fail with "general SOCKS server
    // failure" - noisy log, long pause. Drive the bundled obfs4 client to complete a real handshake and
    // drop the ones that do not. Falls back to the TCP-reachable set if the client cannot run or the
    // check looks degraded, so this never starves Tor of bridges.
    private async Task<IReadOnlyList<string>> VerifyObfs4HandshakesAsync(IReadOnlyList<string> working, CancellationToken token)
    {
        var obfs4Count = working.Count(Obfs4HandshakeVerifier.IsObfs4Line);
        if (obfs4Count == 0)
        {
            return working;
        }

        var name = PlatformHelper.LyrebirdBinaryName;
        var lyrebird = new[]
        {
            Path.Combine(_baseDir, "tor", "pluggable_transports", name),
            Path.Combine(AppContext.BaseDirectory, "tor", "pluggable_transports", name)
        }.FirstOrDefault(File.Exists);
        if (string.IsNullOrWhiteSpace(lyrebird))
        {
            return working;
        }

        try
        {
            var (kept, ran) = await Obfs4HandshakeVerifier.VerifyAsync(
                working, lyrebird!, workers: 24, maxToVerify: 80,
                perProbeTimeout: TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            if (!ran)
            {
                return working;
            }

            var keptObfs4 = kept.Count(Obfs4HandshakeVerifier.IsObfs4Line);
            if (keptObfs4 < Math.Max(1, obfs4Count / 5))
            {
                // Almost everything failed: likely the whole set is blocked from this network or the
                // client glitched. Keep the TCP-reachable set rather than handing Tor next to nothing.
                RaiseLog($"obfs4 handshake check kept only {keptObfs4}/{obfs4Count}; keeping the TCP-reachable set.");
                return working;
            }

            var dropped = obfs4Count - keptObfs4;
            if (dropped > 0)
            {
                RaiseLog($"obfs4 handshake check: {keptObfs4}/{obfs4Count} bridges completed the obfs4 handshake; dropped {dropped} reachable-but-dead/blocked at the obfs4 layer.");
            }

            return kept;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            RaiseLog($"obfs4 handshake check skipped ({ex.Message}); using the TCP-reachable set.");
            return working;
        }
    }

    // Synchronous IProgress collector so partial results survive a scan that gets cancelled at its
    // budget. Progress<T> would post callbacks to a captured sync context asynchronously and could race
    // the cancellation, losing results we already have.
    private sealed class CollectingProgress : IProgress<BridgeScanResult>
    {
        private readonly ConcurrentBag<BridgeScanResult> _items;
        public CollectingProgress(ConcurrentBag<BridgeScanResult> items) => _items = items;
        public void Report(BridgeScanResult value) => _items.Add(value);
    }

    // Fisher-Yates shuffle so a huge pasted bridge list is sampled randomly within the probe budget
    // instead of always probing whatever was pasted first. Returns a new list; the input is untouched.
    internal static IReadOnlyList<string> ShuffleBridgeLines(IReadOnlyList<string> lines)
    {
        var copy = lines.ToArray();
        for (var i = copy.Length - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy;
    }
}
