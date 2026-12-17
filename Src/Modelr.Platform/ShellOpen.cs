using System.ComponentModel;
using System.Diagnostics;

namespace Modelr.Platform;

/// <summary>Opens a file in its usual Windows program, or shows it in Explorer.</summary>
public static class ShellOpen
{
    public static void File(string path) => Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void InFolder(string path) =>
        Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { System.IO.File.Exists(path) ? "/select," + path : path } });

    private static void Start(ProcessStartInfo start)
    {
        try
        {
            using Process? opened = Process.Start(start);
        }
        catch (Win32Exception)
        {
            // Nothing is set up to open it. Windows has already said so.
        }
    }
}
