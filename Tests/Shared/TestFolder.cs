namespace Modelr.TestSupport;

internal static class TestFolder
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Deletes a test's folder. Windows can hold a file for a moment after the program using it has ended, while it is checked for
    /// viruses, say. Something that really still has it open shows as a failure.
    /// </summary>
    public static async Task DeleteAsync(string folder)
    {
        DateTime until = DateTime.UtcNow + Longest;
        while (true)
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && DateTime.UtcNow < until)
            {
                await Task.Delay(50);
            }
        }
    }
}
