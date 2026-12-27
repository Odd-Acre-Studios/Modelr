using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Modelr.Platform;

/// <summary>
/// Lets <c>modelr</c> be typed in any terminal, by adding its folder to this user's PATH. Everything else in it is left exactly
/// as it is. The folder keeps its place through updates, and terminals opened from then on know it.
/// </summary>
public sealed partial class CommandPath(string keyPath = CommandPath.EnvironmentKey)
{
    public const string EnvironmentKey = "Environment";

    private const string Path = "Path";

    /// <summary>Where the typed program is, in an installed copy: a folder of its own, away from the app's Modelr.exe.</summary>
    public static string FolderIn(string program) => System.IO.Path.Combine(System.IO.Path.TrimEndingDirectorySeparator(program), "cli");

    public void Add(string folder) => Change(before => before.Any(f => Same(f, folder)) ? before
        : before[^1].Length == 0 ? [.. before[..^1], folder, ""] : [.. before, folder]);

    public void Remove(string folder) => Change(before => [.. before.Where(f => !Same(f, folder))]);

    private void Change(Func<List<string>, List<string>> change)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
            // As written, not filled in: an entry such as %USERPROFILE%\bin has to stay that.
            string text = key.GetValue(Path, "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
            List<string> before = [.. text.Split(';')], after = change(before);
            if (after.Count == before.Count)
                return;
            if (text.Length == 0)
                after.RemoveAll(f => f.Length == 0);
            RegistryValueKind kind = text.Length > 0 ? key.GetValueKind(Path) : RegistryValueKind.ExpandString;
            key.SetValue(Path, string.Join(';', after), kind);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return; // Policy can block it. modelr-cli.exe can still be run by its whole path.
        }
        if (keyPath == EnvironmentKey)
            TellWindows();
    }

    private static bool Same(string one, string other) =>
        System.IO.Path.TrimEndingDirectorySeparator(one.Trim().Trim('"')).Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>So terminals opened from now on have it, without signing out first.</summary>
    private static void TellWindows()
    {
        const nint Everyone = 0xFFFF;
        const uint SettingChanged = 0x1A, GiveUpIfHung = 2;
        _ = SendMessageTimeoutW(Everyone, SettingChanged, 0, "Environment", GiveUpIfHung, 1000, out _);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SendMessageTimeoutW(nint window, uint message, nuint wide, string text, uint flags, uint milliseconds, out nuint result);
}
