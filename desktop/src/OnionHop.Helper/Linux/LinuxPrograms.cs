using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The block of Linux knows no programs, so there is little to find. The tunnel program is only looked for because a block
/// without one would let nobody out.
/// </summary>
internal sealed class LinuxPrograms : IPrograms
{
    public string NameService => "";

    public IEnumerable<string> Running() => [];

    public IEnumerable<string> Inside(AppMatcher folder) => [];

    public IReadOnlyList<string> FilterNames(string path) => File.Exists(path) ? [path] : [];
}
