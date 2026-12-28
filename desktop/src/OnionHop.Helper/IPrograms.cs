using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>The programs of this computer, for a block that names them.</summary>
internal interface IPrograms
{
    /// <summary>The full paths of all that run now, as far as the system tells them.</summary>
    IEnumerable<string> Running();

    /// <summary>The full paths of all program files in a chosen folder or package.</summary>
    IEnumerable<string> Inside(AppMatcher folder);

    /// <summary>
    /// The names under which the filters of the system know a program: one can be started by several paths. Empty: there is no
    /// such file, or it does not lie on this computer.
    /// </summary>
    IReadOnlyList<string> FilterNames(string path);

    /// <summary>The full path of the program that looks up names for all others.</summary>
    string NameService { get; }
}
