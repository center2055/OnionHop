using System.Runtime.Versioning;
using Microsoft.Win32;
using OnionHop.Core;

namespace OnionHop.Platform.Start;

/// <summary>Where the system looks for what it starts at the logon.</summary>
internal interface IAutoStartPlace
{
    /// <summary>Null: there is no entry.</summary>
    string? Read();

    void Write(string entry);

    void Remove();
}

[SupportedOSPlatform("windows")]
internal sealed class RegistryPlace(string name) : IAutoStartPlace
{
    public string? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Contracts.AutoStart.WindowsRunKey);
        return key?.GetValue(name) as string;
    }

    public void Write(string entry)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Contracts.AutoStart.WindowsRunKey);
        key.SetValue(name, entry);
    }

    public void Remove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Contracts.AutoStart.WindowsRunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <param name="path">The file for the system.</param>
/// <param name="old">A file of 3.x with another name. It would start a second OnionHop.</param>
internal sealed class FilePlace(string path, string? old = null) : IAutoStartPlace
{
    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    public void Write(string entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, entry);
        RemoveOld();
    }

    public void Remove()
    {
        if (File.Exists(path)) File.Delete(path);
        RemoveOld();
    }

    private void RemoveOld()
    {
        if (old is not null && File.Exists(old)) File.Delete(old);
    }
}
