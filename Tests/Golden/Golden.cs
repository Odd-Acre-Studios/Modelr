using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Modelr.Golden;

/// <summary>
/// What Modelr did before its logic moved out of the window and the Mac's commands, kept as text to compare with. Temporary:
/// this whole folder goes once that is done. MODELR_GOLDEN=record writes them again; only for a change that was meant.
/// </summary>
internal static partial class Golden
{
    public static async Task CheckAsync(string text, [CallerMemberName] string name = "")
    {
        string file = Path.Combine(Folder(), name + ".txt");
        string now = Plain(text);
        if (Environment.GetEnvironmentVariable("MODELR_GOLDEN") == "record")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, now);
            return;
        }
        File.Exists(file).Should().BeTrue("it was recorded before: " + file);
        now.Should().Be((await File.ReadAllTextAsync(file)).ReplaceLineEndings("\n"), "it does what it did before");
    }

    /// <summary>Without what differs each time: ids, in the order they come, line endings and the end of the file.</summary>
    private static string Plain(string text)
    {
        List<string> ids = [];
        text = Id().Replace(text.ReplaceLineEndings("\n"), match =>
        {
            if (!ids.Contains(match.Value))
                ids.Add(match.Value);
            return $"<id {ids.IndexOf(match.Value) + 1}>";
        });
        return text.TrimEnd() + "\n";
    }

    private static string Folder([CallerFilePath] string here = "")
    {
        // Where it was built from, or on GitHub, where that path is made up, upwards from the program.
        string? at = AppContext.BaseDirectory;
        while (at is not null && !File.Exists(Path.Combine(at, "Modelr.slnx")))
            at = Path.GetDirectoryName(at);
        string root = at is null ? Path.GetDirectoryName(here)! : Path.Combine(at, "Tests", "Golden");
        return Path.Combine(root, Area);
    }

    [GeneratedRegex("[0-9a-f]{32}")]
    private static partial Regex Id();
}

/// <summary>Builds the text, a heading at a time.</summary>
internal sealed class Transcript
{
    private readonly StringBuilder _text = new();

    public void Add(string heading, params IEnumerable<string> lines)
    {
        _text.Append("== ").Append(heading).Append('\n');
        foreach (string line in lines)
            _text.Append(line).Append('\n');
        _text.Append('\n');
    }

    public override string ToString() => _text.ToString();
}
