using System.Text.Json.Serialization;

namespace FakeTor.Scripts;

/// <summary>One thing that happens after the start of FakeTor. In a JSON file "do" names it: { "do": "pause", "time": "00:00:05" }.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "do")]
[JsonDerivedType(typeof(Pause), "pause")]
[JsonDerivedType(typeof(Phase), "phase")]
[JsonDerivedType(typeof(Problem), "problem")]
[JsonDerivedType(typeof(ClockSkew), "clockSkew")]
[JsonDerivedType(typeof(NetworkLiveness), "networkLiveness")]
[JsonDerivedType(typeof(LogLine), "log")]
[JsonDerivedType(typeof(ControlEvent), "event")]
[JsonDerivedType(typeof(Crash), "crash")]
public abstract record ScriptStep;

public sealed record Pause(TimeSpan Time) : ScriptStep;

/// <summary>A step of the start by Tor's tag, such as "conn_done". Percent is only needed between 50 and 75, where one tag has many.</summary>
public sealed record Phase(string Tag, int? Percent = null) : ScriptStep;

/// <summary>
/// "Problem bootstrapping": a relay or bridge could not be reached. Warning and Reason are in Tor's words, such as
/// "Connection refused" and "CONNECTREFUSED". Tor raises Serious ("recommendation warn") after ten problems, or at once with bridges.
/// </summary>
public sealed record Problem(string Warning, string Reason, int Count = 1, bool Serious = true) : ScriptStep;

/// <summary>The clock is wrong. Below zero it is behind.</summary>
public sealed record ClockSkew(int Seconds) : ScriptStep;

public sealed record NetworkLiveness(bool Up) : ScriptStep;

/// <summary>A line in the log.</summary>
public sealed record LogLine(LogLevel Level, string Text) : ScriptStep;

/// <summary>Any other event, for example ("STATUS_CLIENT", "NOTICE NOT_ENOUGH_DIR_INFO").</summary>
public sealed record ControlEvent(string Type, string Text) : ScriptStep;

/// <summary>Tor is gone at once, without a word and without tidying up its files.</summary>
public sealed record Crash(int ExitCode) : ScriptStep;

/// <summary>The levels that Tor shows without being asked for more.</summary>
public enum LogLevel { Notice, Warn, Err }
