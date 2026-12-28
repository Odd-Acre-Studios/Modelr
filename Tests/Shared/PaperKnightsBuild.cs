using System.IO.Compression;
using System.Runtime.InteropServices;
using Modelr.Client.Lab;

namespace Modelr.TestSupport;

/// <summary>A playtest build of a small invented game, with what the Fight lab needs. Its rules and fights are in Modelr.FakeTool.</summary>
internal static class PaperKnightsBuild
{
    private const string Knight = """
        { "name": "Sir Fold", "level": 10,
          "gear": [
            { "slot": "Hand", "type": "Sword", "rarity": "Fine", "level": 8, "roll": 1, "power": "", "bonuses": [ { "stat": "Power", "value": 10 } ] },
            { "slot": "Head", "type": "Hat", "rarity": "Plain", "level": 5, "roll": 1, "power": "", "bonuses": [ { "stat": "Health", "value": 150 } ] } ],
          "talents": [ { "name": "Crease", "points": 2 } ],
          "skills": [ { "name": "Slash", "rank": 3 } ] }
        """;

    private const string Squire = """
        { "name": "The squire", "level": 10,
          "gear": [
            { "slot": "Hand", "type": "Sword", "rarity": "Fine", "level": 6, "roll": 1, "power": "Inky", "bonuses": [ { "stat": "Power", "value": 30 }, { "stat": "Haste", "value": 5 } ] },
            { "slot": "Head", "type": "Hat", "rarity": "Fine", "level": 6, "roll": 1, "power": "", "bonuses": [ { "stat": "Health", "value": 120 }, { "stat": "Haste", "value": 9.5 } ] } ],
          "talents": [ { "name": "Crease", "points": 2 }, { "name": "Origami", "points": 1 } ],
          "skills": [ { "name": "Slash", "rank": 1 }, { "name": "Glide", "rank": 1 } ] }
        """;

    public static string Guide { get; } = $$"""
        { "contract": 1, "game": "Paper Knights", "version": "2.1", "program": "rules/{{Program}}",
          "mostLevel": 20, "mostUpgrades": 5, "skillKeys": 2, "mostRank": 4, "clockMinutes": 4,
          "won": "victory", "late": "too long", "minutes": "Minutes fought",
          "slots": [ "Hand", "Head" ],
          "bonuses": [
            { "id": "Power", "name": "Power", "flat": false, "most": 0 },
            { "id": "Haste", "name": "Haste", "flat": false, "most": 50 },
            { "id": "Health", "name": "Health", "flat": true, "most": 0 } ],
          "items": [
            { "id": "Sword", "slots": [ "Hand" ], "bonuses": [ "Power", "Haste" ], "powers": [ "Inky" ] },
            { "id": "Hat", "slots": [ "Head" ], "bonuses": [ "Health", "Haste" ], "powers": [] } ],
          "rarities": [
            { "id": "Plain", "color": "#cccccc", "bonuses": 1, "power": false },
            { "id": "Fine", "color": "#66ccff", "bonuses": 2, "power": true } ],
          "powers": [ { "id": "Inky", "name": "Inky Edge", "text": "Leaves a stain." } ],
          "talents": [
            { "name": "Crease", "text": "Folds are sharper.", "price": "", "color": "#ff8a6b", "most": 2, "x": 0, "y": -1, "major": false, "first": true, "links": [ "Origami" ], "needs": [], "rival": "" },
            { "name": "Origami", "text": "Become a crane.", "price": "", "color": "#ff8a6b", "most": 1, "x": 1, "y": -2, "major": true, "first": false, "links": [ "Crease" ], "needs": [], "rival": "Confetti" },
            { "name": "Confetti", "text": "Become many.", "price": "Paper", "color": "#4fd1c5", "most": 1, "x": -1, "y": -2, "major": true, "first": false, "links": [ "Crease" ], "needs": [], "rival": "Origami" } ],
          "skills": [
            { "id": "Slash", "name": "Slash", "text": "A cut.", "unlock": 1 },
            { "id": "Glide", "name": "Paper Glide", "text": "A leap.", "unlock": 1 },
            { "id": "Storm", "name": "Paper Storm", "text": "All of it.", "unlock": 15 } ],
          "fight": [
            { "word": "height", "name": "Tower floor", "about": "", "least": 1, "most": 200, "usual": 50, "without": "", "options": [], "favorites": [ 50, 80 ] },
            { "word": "player", "name": "Who plays", "about": "", "least": 1, "most": 2, "usual": 2, "without": "", "options": [ { "value": 1, "name": "A beginner" }, { "value": 2, "name": "An expert" } ], "favorites": [] },
            { "word": "dragon", "name": "Dragon", "about": "", "least": 1, "most": 2, "usual": 1, "without": "Any, by luck", "options": [ { "value": 1, "name": "Red" }, { "value": 2, "name": "Blue" } ], "favorites": [] } ],
          "rules": [
            { "word": "sharp", "name": "Sharpness", "about": "In percent of the game's own.", "least": 10, "most": 300, "usual": 100, "without": "", "options": [], "favorites": [] },
            { "word": "wind", "name": "Wind", "about": "", "least": 0, "most": 10, "usual": 0, "without": "", "options": [], "favorites": [] } ],
          "heroes": [ {{Knight}}, {{Squire}} ] }
        """;

    /// <summary>A save of the game, with a second hat in the bag.</summary>
    public static string Save { get; } = $$"""
        { "knight": {{Squire}}, "bag": [ { "slot": "Head", "type": "Hat", "rarity": "Plain", "level": 9, "roll": 1, "power": "", "bonuses": [ { "stat": "Health", "value": 199 } ] } ] }
        """;

    private static string Program => "Modelr.FakeTool" + (OperatingSystem.IsWindows() ? ".exe" : "");

    public static LabGuide Read() => LabGuide.Read(Guide).Guide!;

    /// <summary>Zips the fake game as a game's own build would be.</summary>
    /// <param name="guide">Its lab.json, or none if empty.</param>
    public static string Make(string folder, string? guide = null, string name = "paper-knights.zip")
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "Modelr.FakeTool*"))
        {
            zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Fastest);
            zip.CreateEntryFromFile(file, "rules/" + Path.GetFileName(file), CompressionLevel.Fastest);
        }
        string system = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        string platform = $"{system}-{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64")}";
        Write(zip, "playtest.json", $$"""{ "contract": 1, "name": "Paper Knights", "version": "2.1", "platform": "{{platform}}", "program": "{{Program}}" }""");
        if ((guide ?? Guide).Length > 0)
            Write(zip, LabGuide.FileName, guide ?? Guide);
        return path;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }
}
