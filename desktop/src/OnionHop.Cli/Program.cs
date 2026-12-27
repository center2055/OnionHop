using System.Reflection;
using System.Text;
using OnionHop.Cli;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Platform;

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

return await new CommandLine(new CommandLineParts(
    terminal,
    () => UserData.OpenAsync(SettingsFolder.Of(isPreview), Systems.Current, new SecretProtection(), TimeProvider.System, _ => { }),
    (log, cancel) => RealConnection.OpenAsync(isPreview, log, cancel),
    RealConnection.CleanUpAsync,
    () => LanAddressFinder.ReadCards(),
    new Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
    TimeProvider.System,
    assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion)).RunAsync(args, signals.Token);
