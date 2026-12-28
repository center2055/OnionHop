using System.Text.Json.Serialization;

namespace OnionHop.Helper;

/// <summary>What the block lets out. It is stored beside the block, so that every later helper can compare, mend and take it away.</summary>
/// <param name="TunnelProgram">By the name under which the system's filters know it, like all programs here.</param>
/// <param name="Adapter">The number of the tunnel's adapter. 0: there is none yet.</param>
/// <param name="AllowLocalNetwork">Devices at home, but never their ports for names.</param>
/// <param name="Only">Null: the whole computer.</param>
internal sealed record BlockRequest(string TunnelProgram, ulong Adapter, bool AllowLocalNetwork, ChosenPrograms? Only);

/// <summary>For only some apps: these may use nothing but the tunnel, and all others go on.</summary>
/// <param name="Programs">Each once and in a fixed order.</param>
/// <param name="NameService">
/// The program that looks up names for all others. Nobody can tell for whom, so without the tunnel it asks for nobody.
/// </param>
internal sealed record ChosenPrograms(string[] Programs, string NameService)
{
    /// <summary>By what is in the list, or no block would ever be the same as the one that was asked for.</summary>
    public bool Equals(ChosenPrograms? other) => other is not null && NameService == other.NameService && Programs.SequenceEqual(other.Programs);

    public override int GetHashCode() => HashCode.Combine(NameService, Programs.Length);
}

[JsonSerializable(typeof(BlockRequest))]
internal sealed partial class BlockJson : JsonSerializerContext;
