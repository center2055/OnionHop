using System.Runtime.InteropServices;

namespace OnionHop.Helper.Windows;

internal static class WindowsError
{
    private const uint AccessDenied = 5;

    /// <summary>As one of the two kinds of errors that the rest of the helper expects.</summary>
    public static Exception Of(uint error, string what)
    {
        var text = $"Windows does not {what}: 0x{error:x} {Marshal.GetPInvokeErrorMessage((int)error)}";
        return error == AccessDenied ? new UnauthorizedAccessException(text) : new IOException(text);
    }
}
