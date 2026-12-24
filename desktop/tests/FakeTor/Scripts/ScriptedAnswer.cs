namespace FakeTor.Scripts;

/// <summary>Raw text in place of the right answer to a control command, for wrong and cut off replies.</summary>
/// <param name="Command">Start of the command line, for example "GETINFO version".</param>
/// <param name="Reply">Sent as it is, so line ends must be part of it. Empty means that no answer comes.</param>
/// <param name="ThenClose">Closes the control connection after the reply.</param>
/// <param name="Times">So often, then the right answer comes again. Null is forever.</param>
public sealed record ScriptedAnswer(string Command, string Reply, bool ThenClose = false, int? Times = null);
