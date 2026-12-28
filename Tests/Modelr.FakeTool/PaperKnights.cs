using System.Text.Json.Nodes;

namespace Modelr.FakeTool;

/// <summary>
/// The rules of a small invented game, as a program that answers questions about a hero, and as its fights. The Fight lab must
/// work with any game, so this one has nothing to do with a real one.
/// </summary>
internal static class PaperKnights
{
    /// <summary>One question a line in, one answer a line out, until the input ends.</summary>
    public static async Task AnswerAsync(TextReader questions, TextWriter answers)
    {
        while (await questions.ReadLineAsync() is { } line)
        {
            JsonNode question = JsonNode.Parse(line)!;
            // Told to by a test, through a hero's name.
            string name = question["hero"]?["name"]?.GetValue<string>() ?? "";
            if (name == "Crash")
            {
                await Console.Error.WriteLineAsync("the paper is torn");
                return;
            }
            await answers.WriteLineAsync(name == "Garble" ? "???" : Reply(question).ToJsonString());
            await answers.FlushAsync();
        }
    }

    /// <summary>Whether this seed wins, dies or takes too long. A stronger hero wins more of them.</summary>
    public static (string Outcome, double Minutes) Fight(string scenario, int seed)
    {
        JsonNode recipe = JsonNode.Parse(scenario)!;
        string play = recipe["play"]!.GetValue<string>();
        double chance = Total(recipe["hero"]!, "Power") + Word(play, "sharp", 100) - Word(play, "height", 1);
        return seed % 10 == 3 ? ("too long", 5) : seed * 37 % 100 < chance ? ("victory", 2.5) : ("defeat", 1.5);
    }

    private static JsonObject Reply(JsonNode question) => question["ask"]!.GetValue<string>() switch
    {
        "rolls" => new JsonObject
        {
            ["rolls"] = new JsonArray([.. (question["type"]!.GetValue<string>() == "Sword" ? new[] { "Power", "Haste" } : ["Health", "Haste"])
                .Select(id => new JsonObject { ["id"] = id, ["worst"] = id == "Health" ? 100 : 5, ["best"] = id == "Health" ? 200 : 15 })]),
        },
        "import" => Import(question),
        "fit" => Fit(question),
        _ => Sheet(question["hero"]!, question["play"]!.GetValue<string>()),
    };

    private static JsonObject Sheet(JsonNode hero, string play)
    {
        int level = hero["level"]!.GetValue<int>();
        int spent = hero["talents"]!.AsArray().Sum(t => t!["points"]!.GetValue<int>());
        if (spent > level)
            return new JsonObject { ["error"] = $"The hero has {level} points, not {spent}." };
        double power = Total(hero, "Power");
        return new JsonObject
        {
            ["error"] = "",
            ["hero"] = hero.DeepClone(),
            ["talentPoints"] = level - spent,
            ["skillPoints"] = 3,
            ["numbers"] = new JsonArray(
                Number("Attack", "Attack", (100 + power) * 1000 * Word(play, "sharp", 100) / 100, false, true),
                Number("Health", "Health", 1000 + Total(hero, "Health"), false, true),
                Number("Power", "Power", power, true, false),
                Number("Haste", "Haste", Total(hero, "Haste"), true, true)),
        };
    }

    private static JsonObject Import(JsonNode question)
    {
        if (question["save"]?["knight"] is not { } knight)
            return new JsonObject { ["error"] = "There is no knight in this save." };
        JsonObject answer = Sheet(knight, "");
        answer["spares"] = question["save"]!["bag"]!.DeepClone();
        return answer;
    }

    /// <summary>Puts all it needs into the first bonus of the sword, as far as that goes.</summary>
    private static JsonObject Fit(JsonNode question)
    {
        JsonNode hero = question["hero"]!.DeepClone();
        double least = question["goals"]![0]!["least"]!.GetValue<double>();
        hero["gear"]![0]!["bonuses"]![0]!["value"] = Math.Min(least, 15);
        JsonObject answer = Sheet(hero, question["play"]!.GetValue<string>());
        answer["changed"] = 1;
        answer["met"] = least <= 15;
        return answer;
    }

    private static JsonObject Number(string id, string name, double value, bool percent, bool main) =>
        new() { ["id"] = id, ["name"] = name, ["value"] = value, ["percent"] = percent, ["main"] = main };

    private static double Total(JsonNode hero, string bonus) => hero["gear"]!.AsArray().SelectMany(g => g!["bonuses"]!.AsArray())
        .Concat(hero["extra"]?.AsArray() ?? []).Where(b => b!["stat"]!.GetValue<string>() == bonus).Sum(b => b!["value"]!.GetValue<double>());

    private static int Word(string play, string word, int without) => play.Split(' ').FirstOrDefault(w => w.StartsWith(word + "=", StringComparison.Ordinal))
        is { } said ? int.Parse(said[(word.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture) : without;
}
