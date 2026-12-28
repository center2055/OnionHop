namespace OnionHop.Helper;

/// <summary>Everything that is different on each system.</summary>
internal sealed record SystemParts(IComputer Computer, IBlock Block, IPrograms Programs, TimeProvider Time);
