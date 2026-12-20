using System.Globalization;
using System.Text;

namespace Modelr.Core.Modules;

/// <summary>
/// A file name to start from, so one rarely has to be typed: the input file's own name with the module's suffix
/// (beaver-pelt.png to beaver-pelt-game), or the first words of the prompt (a mossy stone lantern to mossy-stone-lantern).
/// Always one a <see cref="InputType.Name"/> takes.
/// </summary>
public static class Names
{
    private const int Longest = 80;
    private const int WordsFromAPrompt = 5;

    // Little words that say nothing in a file name.
    private static readonly HashSet<string> Small = ["a", "an", "the", "of", "with", "and", "in", "on", "for", "to"];

    /// <summary>The name for a result made from this file.</summary>
    public static string FromFile(string fileName, string? suffix)
    {
        string stem = Clean(Path.GetFileNameWithoutExtension(fileName.Replace('\\', '/').Split('/')[^1]));
        string end = Clean(suffix ?? "") is { Length: > 0 } word ? "-" + word : "";
        stem = stem.Length == 0 ? "result" : stem;
        // Not "beaver-game-game" when a game-ready model is made game-ready again.
        if (end.Length > 0 && stem.EndsWith(end, StringComparison.OrdinalIgnoreCase))
            end = "";
        return Fit(stem, end);
    }

    /// <summary>The name for a result made from this prompt, or null if it has no words to use.</summary>
    public static string? FromPrompt(string prompt)
    {
        // Tags such as "TrackType: SFX," are for the tool, not the name.
        string[] words = [.. Clean(string.Join(' ', prompt.Split(',').Where(part => !part.Contains(':', StringComparison.Ordinal))))
            .Split('-', StringSplitOptions.RemoveEmptyEntries)];
        string[] useful = [.. words.Where(w => !Small.Contains(w))];
        string[] chosen = [.. (useful.Length > 0 ? useful : words).Take(WordsFromAPrompt)];
        return chosen.Length == 0 ? null : Fit(string.Join('-', chosen), "");
    }

    /// <summary>Letters and digits, lowercase and without accents, with a dash wherever anything else was.</summary>
    private static string Clean(string text)
    {
        var name = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue; // the accent of an accented letter
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
                name.Append(char.ToLowerInvariant(c));
            else if (name.Length > 0 && name[^1] != '-')
                name.Append('-');
        }
        return name.ToString().Trim('-');
    }

    private static string Fit(string stem, string end)
    {
        if (stem.Length + end.Length > Longest)
            stem = stem[..(Longest - end.Length)].TrimEnd('-');
        return stem + end;
    }
}
