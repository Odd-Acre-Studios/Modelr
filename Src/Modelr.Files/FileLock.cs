namespace Modelr.Files;

/// <summary>
/// Lets one program at a time change a file that two share, such as the app and the command line open at once. Held as an open
/// file, so it goes by itself if the program that has it ends.
/// </summary>
public static class FileLock
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(5);

    /// <summary>For a quick read and write: whoever has it keeps it for a few milliseconds.</summary>
    /// <exception cref="IOException">It couldn't be had in time, or its folder can't be written to.</exception>
    public static IDisposable Take(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        long until = Environment.TickCount64 + (long)Longest.TotalMilliseconds;
        while (true)
        {
            if (Try(path, last: Environment.TickCount64 >= until) is { } held)
                return held;
            Thread.Sleep(Between);
        }
    }

    /// <summary>For something slow, such as a download: waits as long as the other one takes. Its file goes with it.</summary>
    public static async Task<IDisposable> TakeAsync(string path, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        long until = Environment.TickCount64 + (long)Longest.TotalMilliseconds;
        while (true)
        {
            // While the other one's file is there, it is worth waiting. Without one, something else is wrong.
            if (Try(path, last: Environment.TickCount64 >= until && !File.Exists(path), FileOptions.DeleteOnClose) is { } held)
                return held;
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
        }
    }

    private static FileStream? Try(string path, bool last, FileOptions options = FileOptions.None)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, options);
        }
        catch (Exception exception) when (!last && exception is (IOException or UnauthorizedAccessException))
        {
            return null; // the other one has it, or is just letting it go
        }
    }
}
