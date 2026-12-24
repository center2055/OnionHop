using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using OnionHopV3.Core.Platform.Windows;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>
/// The Windows rule that sends name lookups to Tor. While it is there and no Tor answers, no program on
/// the computer can find a website, so it has to work, to be recognized after a crash, and to go away.
/// </summary>
[Collection(LabComputer.OneAfterTheOther)]
[SupportedOSPlatform("windows")]
public sealed class WindowsDnsRuleTests : IDisposable
{
    private const string TorAddress = "127.0.0.77";
    private const string OwnComment = "OnionHopV3-OnionDnsProxy";
    private const string ForeignComment = "Lab rule of another program";

    private readonly WindowsOnionDnsProxyService _service = new();
    private readonly List<string> _log = [];

    public WindowsDnsRuleTests()
    {
        PowerShell($"Add-DnsClientNrptRule -Namespace '.lab-foreign.test' -NameServers '192.0.2.53' -Comment '{ForeignComment}'");
        Assert.True(Namespaces(ForeignComment) == ".lab-foreign.test", "The lab itself is broken: it could not set a DNS rule of its own.");
    }

    public void Dispose()
    {
        PowerShell($"Get-DnsClientNrptRule | Where-Object {{ $_.Comment -in '{OwnComment}', '{ForeignComment}' }} | Remove-DnsClientNrptRule -Force");
        PowerShell("Get-ScheduledTask -TaskName 'OnionHop*' -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false");
    }

    [LabTheory("windows")]
    [InlineData(false)]
    [InlineData(true)]
    public void Names_are_looked_up_at_the_address_of_the_rule_until_it_is_removed(bool allNames)
    {
        using var tor = new NameServer();

        Enable(allNames);

        Assert.True(Namespaces(OwnComment) == (allNames ? ". .onion" : ".onion"),
            $"Windows lists other rules of OnionHop than expected: '{Namespaces(OwnComment)}'.");
        if (allNames)
        {
            Assert.True(LabComputer.WaitFor(() => IsAnsweredByTor(".example.org"), 30), "Windows did not ask the address of the rule for a normal name.");
        }
        else
        {
            Assert.False(IsAnsweredByTor(".example.org"), "The rule for .onion names also caught a normal name.");
        }

        _service.Disable(_log.Add);

        AssertRemovedAndNamesWork("Switching the rule off");
        Assert.True(LabComputer.WaitFor(() => !IsAnsweredByTor(".example.org"), 30), "Windows still asks the address of the removed rule for a normal name.");
        Assert.True(StartupTasks().Length == 0, "The rule was switched off, but a task of OnionHop still waits for the next start of Windows.");
    }

    // Since about Windows 11 24H2, Windows knows .onion as a name that is not in the DNS and answers "does
    // not exist" itself: the rule for these names does nothing there. Programs that use the proxy or the
    // tunnel are not affected. Should Windows ask again one day, this test says so.
    [LabFact("windows")]
    public void Newer_Windows_does_not_look_up_onion_names_at_the_address_of_the_rule()
    {
        if (Environment.OSVersion.Version.Build < 26100)
        {
            return;
        }

        using var tor = new NameServer();
        Enable(allNames: false);

        Assert.False(LabComputer.WaitFor(() => IsAnsweredByTor(".onion"), 10),
            "Windows asks the address of the rule for .onion names again, so the rule for them is of use on new versions, too.");
    }

    [LabFact("windows")]
    public void A_rule_left_by_a_crash_is_recognized_and_the_next_start_removes_it()
    {
        using (new NameServer())
        {
            Enable(allNames: true);
        }

        // Nothing was switched off: the crash. A new start knows nothing of that session.
        var nextStart = new WindowsOnionDnsProxyService();
        Assert.True(nextStart.IsRuleLeftOver(), "Nobody answers at the address of the rule any more, but it does not count as left over.");
        using (new NameServer())
        {
            Assert.False(nextStart.IsRuleLeftOver(), "A Tor answers at the address of the rule, but the rule counts as left over.");
        }

        nextStart.Disable(_log.Add);

        Assert.False(nextStart.IsRuleLeftOver(), "The rule was removed and still counts as left over.");
        AssertRemovedAndNamesWork("The next start");
    }

    [LabFact("windows")]
    public void After_a_power_cut_a_task_at_the_start_of_Windows_removes_the_rule()
    {
        using (new NameServer())
        {
            Enable(allNames: true);

            var tasks = StartupTasks();
            Assert.True(tasks.Length == 1,
                $"The rule for all names is set, but {tasks.Length} tasks whose name starts with OnionHop run at the start of Windows instead of one. " +
                "Without it no program finds a website after a power cut until somebody opens OnionHop.");

            // Another user may be connected already when the task runs.
            RunStartupTask(tasks[0]);
            Assert.True(LabComputer.WaitFor(() => PowerShell("(Get-ScheduledTask -TaskName 'OnionHop*' | Get-ScheduledTaskInfo).LastTaskResult") == "0", 60),
                "The task at the start of Windows did not end well while a Tor answered at the address of the rule.");
            Assert.True(Namespaces(OwnComment).Length > 0, "The task at the start of Windows removed the rule of a session that is connected.");
        }

        RunStartupTask(StartupTasks().Single());
        Assert.True(LabComputer.WaitFor(() => Namespaces(OwnComment).Length == 0, 60), "The task at the start of Windows ran, but the rule is still there.");
        AssertRemovedAndNamesWork("The task at the start of Windows");
    }

    [LabFact("windows")]
    public void The_rule_of_another_user_who_is_connected_stays_when_a_session_ends()
    {
        Assert.True(_service.Enable("127.0.0.78", routeAllDns: true, _log.Add), "OnionHop could not set the rule: " + string.Join(" ", _log));
        using var torOfTheOther = new NameServer();
        Assert.True(new WindowsOnionDnsProxyService().Enable(TorAddress, routeAllDns: true, _log.Add), "The second OnionHop could not set the rule: " + string.Join(" ", _log));

        _service.Disable(_log.Add);

        Assert.True(Namespaces(OwnComment) == ". .onion", "The session that ended removed the rule of the one that is still connected.");
        Assert.True(StartupTasks().Length == 1, "The session that ended removed the task that clears the rule of the other one after a power cut.");
    }

    private static void RunStartupTask(string task) =>
        Assert.True(LabComputer.Run("schtasks", "/Run", "/TN", task).ExitCode == 0, $"Windows could not run the task '{task}'.");

    private void Enable(bool allNames) =>
        Assert.True(_service.Enable(TorAddress, allNames, _log.Add), "OnionHop could not set the rule: " + string.Join(" ", _log));

    // Every lookup is for a new name, so that no answer comes from the memory of Windows. Any name under
    // github.io exists.
    private static void AssertRemovedAndNamesWork(string who)
    {
        Assert.True(Namespaces(OwnComment).Length == 0, $"{who} left a rule of OnionHop behind.");
        Assert.True(Namespaces(ForeignComment).Length > 0, $"{who} also removed the rule of another program.");
        Assert.True(LabComputer.WaitFor(() => Resolve($"{Guid.NewGuid():N}.github.io").Length > 0, 60), $"{who} removed the rule, but names cannot be looked up again.");
    }

    private static bool IsAnsweredByTor(string domain) =>
        Resolve($"lab-{Guid.NewGuid():N}{domain}").Contains(NameServer.Answer);

    private static IPAddress[] Resolve(string name)
    {
        try
        {
            return Dns.GetHostAddresses(name);
        }
        catch (SocketException)
        {
            return [];
        }
    }

    private static string Namespaces(string comment) =>
        PowerShell($"(Get-DnsClientNrptRule | Where-Object {{ $_.Comment -eq '{comment}' }} | ForEach-Object {{ $_.Namespace }} | Sort-Object) -join ' '");

    private static string[] StartupTasks() =>
        PowerShell("Get-ScheduledTask -TaskName 'OnionHop*' -ErrorAction SilentlyContinue | " +
                   "Where-Object { $_.Triggers.CimClass.CimClassName -contains 'MSFT_TaskBootTrigger' } | ForEach-Object { $_.TaskPath + $_.TaskName }")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string PowerShell(string script) => LabComputer.Run("powershell", "-NoProfile", "-Command", script).Output;

    /// <summary>Stands in for Tor. It knows the names of this test only, so nothing else on the computer gets a wrong answer.</summary>
    private sealed class NameServer : IDisposable
    {
        public static readonly IPAddress Answer = IPAddress.Parse("203.0.113.7");

        private readonly UdpClient _socket = new(new IPEndPoint(IPAddress.Parse(TorAddress), 53));

        public NameServer() => _ = AnswerAsync();

        private async Task AnswerAsync()
        {
            while (true)
            {
                try
                {
                    var query = await _socket.ReceiveAsync();
                    await _socket.SendAsync(Reply(query.Buffer), query.RemoteEndPoint);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    // Windows reports here that an earlier asker no longer listens.
                }
            }
        }

        /// <summary>The header, the question again and, for the IPv4 address of a name of this test, the answer.</summary>
        internal static byte[] Reply(byte[] query)
        {
            var end = 12;
            while (query[end] != 0)
            {
                end += query[end] + 1;
            }

            end += 5;
            var known = query.AsSpan(13).StartsWith("lab-"u8);
            var answered = known && query[end - 3] == 1;
            byte[] header = [query[0], query[1], 0x81, (byte)(known ? 0x80 : 0x82), 0, 1, 0, (byte)(answered ? 1 : 0), 0, 0, 0, 0];
            byte[] answer = answered ? [0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 0, 0, 4, .. Answer.GetAddressBytes()] : [];
            return [.. header, .. query[12..end], .. answer];
        }

        public void Dispose() => _socket.Dispose();
    }
}
