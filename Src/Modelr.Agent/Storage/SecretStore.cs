using System.Text.RegularExpressions;

namespace Modelr.Agent.Storage;

/// <summary>
/// Secrets the agent needs, such as a Hugging Face token: one file each, readable only by the Mac user the agent runs as.
/// They can be set and removed, but never read back through the API, and never logged.
/// </summary>
public sealed partial class SecretStore(string folder)
{
    private const int Longest = 500;

    public static bool IsName(string name) => Name().IsMatch(name);

    /// <summary>What is wrong with a value, or null.</summary>
    public static string? Problem(string? value) =>
        string.IsNullOrEmpty(value) || value.Length > Longest || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? "That doesn't look like a token: one line, no spaces."
            : null;

    public IReadOnlyList<string> Names() => Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().Where(IsName)] : [];

    public string? Read(string name)
    {
        string path = Path.Combine(folder, name);
        return IsName(name) && File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    public void Save(string name, string value)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name), temporary = path + ".new";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        // Owner only, from the moment it exists: never readable by anyone else, even briefly.
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(temporary, System.Text.Encoding.UTF8, options))
            writer.Write(value);
        File.Move(temporary, path, overwrite: true);
    }

    public void Remove(string name) => File.Delete(Path.Combine(folder, name));

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,39}\z")]
    private static partial Regex Name();
}
