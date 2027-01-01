using System.ComponentModel;
using System.Diagnostics;

namespace Modelr.Platform;

/// <summary>
/// Opens a file in Bambu Studio by starting it, as Windows often has another program for these files, such as 3D Viewer.
/// </summary>
public static class BambuStudio
{
    /// <summary>False if it isn't where its installer puts it.</summary>
    public static bool Open(string path)
    {
        string program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Bambu Studio", "bambu-studio.exe");
        if (!File.Exists(program))
            return false;
        try
        {
            using Process? opened = Process.Start(new ProcessStartInfo(program) { ArgumentList = { path }, WorkingDirectory = Path.GetDirectoryName(program)! });
            return opened is not null;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
