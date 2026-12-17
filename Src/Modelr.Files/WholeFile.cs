namespace Modelr.Files;

/// <summary>Writes a file so that a crash leaves the old one or the new one, never half of either.</summary>
public static class WholeFile
{
    public static void Write(string path, byte[] contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, contents);
        File.Move(temporary, path, overwrite: true);
    }

    public static void Write(string path, string contents) => Write(path, System.Text.Encoding.UTF8.GetBytes(contents));
}
