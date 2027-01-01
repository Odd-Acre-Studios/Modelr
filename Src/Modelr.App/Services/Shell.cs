using Modelr.Platform;

namespace Modelr.App.Services;

/// <summary>Opening files and folders in Windows. Tests record what would have opened.</summary>
public interface IShell
{
    void Open(string path);

    void ShowInFolder(string path);

    /// <summary>False if it couldn't be started.</summary>
    bool OpenInBambuStudio(string path);
}

public sealed class WindowsShell : IShell
{
    public void Open(string path) => ShellOpen.File(path);

    public void ShowInFolder(string path) => ShellOpen.InFolder(path);

    public bool OpenInBambuStudio(string path) => BambuStudio.Open(path);
}
