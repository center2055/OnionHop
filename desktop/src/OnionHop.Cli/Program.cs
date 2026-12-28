using System.Reflection;
using System.Text;
using OnionHop.Cli;
using OnionHop.Core.Covering;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Platform;
using OnionHop.Platform.Linux;
using OnionHop.Tunnel;

try
{
    Console.OutputEncoding = Encoding.UTF8;
}
catch (IOException)
{
    // There is no console, for example in a service on Windows.
}

var assembly = typeof(CommandLine).Assembly;
var isPreview = assembly.GetName().Version!.Major < 4;
var terminal = Terminal.OfThisProcess();
using var signals = new StopSignals(terminal.Warn, Environment.Exit);
signals.Listen();

// At every end but a kill, also when somebody presses Ctrl+C twice.
AppDomain.CurrentDomain.ProcessExit += (_, _) => RunAsRoot.GiveBack(SettingsFolder.Of(isPreview));

return await new CommandLine(new CommandLineParts(
    terminal,
    () => UserData.OpenAsync(SettingsFolder.Of(isPreview), Systems.Current, new SecretProtection(), TimeProvider.System, _ => { }),
    (data, log) => OpenConnection.OfThisComputer(isPreview, data, log),
    async () =>
    {
        using var computer = new ThisComputer(AppContext.BaseDirectory, isPreview, TimeProvider.System, _ => { });
        await using var helper = TunnelHost.OfThisComputer(TimeProvider.System);
        return await EarlierSession.UndoAsync(computer.Parts.SystemProxy, helper, TimeProvider.System, sparesOthers: true, sparesOldVersion: isPreview, CancellationToken.None);
    },
    () => OperatingSystem.IsWindows() ? TorOnlyMode.Read() : null,
    () => LanAddressFinder.ReadCards(),
    new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
    TimeProvider.System,
    assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion)).RunAsync(args, signals.Token);
