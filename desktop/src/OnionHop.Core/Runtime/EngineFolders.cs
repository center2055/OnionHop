namespace OnionHop.Core.Runtime;

/// <summary>
/// Where the engines run and where they keep their data. All of it lies in one folder, so on Windows the data is always on
/// the same drive as Tor and can name Tor's files by a relative path.
/// </summary>
public sealed record EngineFolders(string Root, string DataName = Contracts.Folders.TorData)
{
    /// <summary>
    /// Not "artihop": 3.13 prefers a program there to its own and never replaces it, so after going back it would run the
    /// one of V4.
    /// </summary>
    public const string ArtiHopName = "artihop-4";

    public string Tor => Path.Combine(Root, Contracts.Folders.Tor);

    public string ArtiHop => Path.Combine(Root, ArtiHopName);

    public string Data => Path.Combine(Root, DataName);
}
