using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Services;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// Stands in for OnionHop's elevated helper process at the other end of the pipe: it notes the commands
/// and changes nothing on the computer.
/// </summary>
internal sealed class FakeAdminHelper : IDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly List<string> _commands = [];

    public FakeAdminHelper(string pipeName)
    {
        _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        _ = Task.Run(AnswerAsync);
    }

    /// <summary>The app talks to its helper only on Windows, and only without administrator rights.</summary>
    public static bool IsUsed => OperatingSystem.IsWindows() && !PlatformHelper.IsAdministrator();

    public volatile bool TunnelRunning = true;

    /// <summary>While set, commands are taken but not answered, like a helper on a stalled computer.</summary>
    public readonly ManualResetEventSlim MayAnswer = new(initialState: true);

    public VpnLaunchConfig? LastTunnel { get; private set; }

    /// <summary>Whether it was told to end a tunnel that ran on without its helper.</summary>
    public volatile bool EndedLeftoverTunnel;

    /// <summary>Whether the last DNS rule was for all lookups; null as long as there was none.</summary>
    public bool? LastDnsRuleIsForAll { get; private set; }

    public string[] Commands
    {
        get { lock (_commands) { return [.. _commands]; } }
    }

    public int Count(string command) => Commands.Count(name => name == command);

    /// <summary>Ends the helper without a goodbye, as a crash does.</summary>
    public void Dispose()
    {
        MayAnswer.Set();
        _pipe.Dispose();
    }

    /// <summary>
    /// A client in the middle of a TUN session, without Tor or a tunnel behind it. Every helper it
    /// starts is a fake one, added to <paramref name="helpers"/>.
    /// </summary>
    public static OnionHopClient CreateConnectedClient(OnionHopConnectOptions options, List<FakeAdminHelper> helpers)
    {
        var client = new OnionHopClient(Path.Combine(SandboxedUserFolders.Root, Guid.NewGuid().ToString("N")))
        {
            AdminVpnMonitorInterval = TimeSpan.FromMilliseconds(50)
        };
        HelperOf(client).StartHelperForTests = pipeName =>
        {
            lock (helpers)
            {
                helpers.Add(new FakeAdminHelper(pipeName));
            }

            return true;
        };
        Set(client, "_activeOptions", options);
        Set(client, "_isConnected", true);
        return client;
    }

    public static AdminHelperClient HelperOf(OnionHopClient client) =>
        (AdminHelperClient)Field("_adminHelper").GetValue(client)!;

    public static void Set(OnionHopClient client, string field, object value) => Field(field).SetValue(client, value);

    /// <summary>A firewall that blocks as soon as one of the helpers was told to.</summary>
    public static void UseFakeFirewall(OnionHopClient client, List<FakeAdminHelper> helpers) =>
        Set(client, "_killSwitchService", new FakeKillSwitch(helpers));

    private sealed class FakeKillSwitch(List<FakeAdminHelper> helpers) : IKillSwitchService
    {
        public void EnableEmergencyBlock(Action<string> log) { }
        public void DisableEmergencyBlock(Action<string> log) { }

        public bool IsEmergencyBlockActive()
        {
            lock (helpers)
            {
                return helpers.Any(helper => helper.Count("EnableKillSwitch") > 0);
            }
        }
    }

    public static void StartMonitor(OnionHopClient client, OnionHopConnectOptions options) =>
        typeof(OnionHopClient).GetMethod("StartAdminVpnMonitor", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(client, [options]);

    public static Task TripKillSwitchAsync(OnionHopClient client) =>
        CallAsync(client, "TripKillSwitchIfEnabledAsync", "Tor stopped unexpectedly");

    public static Task CallAsync(OnionHopClient client, string method, params object[] args) =>
        (Task)typeof(OnionHopClient).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(client, args)!;

    public static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        return condition();
    }

    private static FieldInfo Field(string name) =>
        typeof(OnionHopClient).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private async Task AnswerAsync()
    {
        try
        {
            await _pipe.ConnectAsync(10_000);
            using var reader = new StreamReader(_pipe, AdminHelperProtocol.PipeTextEncoding, false, 4096, leaveOpen: true);
            await using var writer = new StreamWriter(_pipe, AdminHelperProtocol.PipeTextEncoding, 4096, leaveOpen: true);
            while (await reader.ReadLineAsync() is { } line)
            {
                var request = JsonSerializer.Deserialize<HelperRequest>(line, AdminHelperProtocol.JsonOptions)!;
                lock (_commands)
                {
                    _commands.Add(request.Command!);
                }

                MayAnswer.Wait();
                var response = new HelperResponse { RequestId = request.RequestId, Success = true, Payload = Handle(request) };
                await writer.WriteLineAsync(JsonSerializer.Serialize(response, AdminHelperProtocol.JsonOptions));
                await writer.FlushAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private object? Handle(HelperRequest request)
    {
        switch (request.Command)
        {
            case "GetStatus":
                return new AdminHelperStatus { VpnRunning = TunnelRunning, IsAdministrator = true };
            case "DrainLogs":
                return Array.Empty<string>();
            case "StartVpn":
                LastTunnel = ((JsonElement)request.Payload!).Deserialize<VpnLaunchConfig>(AdminHelperProtocol.JsonOptions);
                TunnelRunning = true;
                return null;
            case "StopVpn":
                TunnelRunning = false;
                EndedLeftoverTunnel |= request.Payload is JsonElement { ValueKind: JsonValueKind.True };
                return null;
            case "EnableOnionDnsProxy":
                LastDnsRuleIsForAll = ((JsonElement)request.Payload!).Deserialize<AdminHelperDnsProxyRequest>(AdminHelperProtocol.JsonOptions)!.RouteAllDns;
                return null;
            default:
                return null;
        }
    }
}
