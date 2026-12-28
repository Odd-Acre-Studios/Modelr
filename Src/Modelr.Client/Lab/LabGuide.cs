using System.Text.Json;
using System.Text.Json.Serialization;

namespace Modelr.Client.Lab;

/// <summary>A bonus a piece of gear can have.</summary>
public sealed record LabBonusKind
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    /// <summary>A plain number, and not a percentage.</summary>
    public bool Flat { get; init; }

    /// <summary>More of it does nothing, or 0 for no limit.</summary>
    public float Most { get; init; }

    public override string ToString() => Name;
}

public sealed record LabItemKind
{
    public string Id { get; init; } = "";

    public IReadOnlyList<string> Slots { get; init; } = [];

    public IReadOnlyList<string> Bonuses { get; init; } = [];

    public IReadOnlyList<string> Powers { get; init; } = [];
}

public sealed record LabRarity
{
    public string Id { get; init; } = "";

    public string Color { get; init; } = "";

    /// <summary>How many bonuses it can have.</summary>
    public int Bonuses { get; init; }

    /// <summary>Whether it can have a power.</summary>
    public bool Power { get; init; }
}

/// <summary>A power of a piece of gear.</summary>
public sealed record LabNamed
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public string Text { get; init; } = "";
}

/// <summary>A talent, and where it is in the tree.</summary>
public sealed record LabTalentKind
{
    public string Name { get; init; } = "";

    public string Text { get; init; } = "";

    /// <summary>What it costs besides points, in words.</summary>
    public string Price { get; init; } = "";

    public string Color { get; init; } = "";

    public int Most { get; init; } = 1;

    public float X { get; init; }

    public float Y { get; init; }

    public bool Major { get; init; }

    /// <summary>One to start with: it needs no other.</summary>
    public bool First { get; init; }

    /// <summary>One of these has to be full, unless it is a first one.</summary>
    public IReadOnlyList<string> Links { get; init; } = [];

    /// <summary>All of these have to be full.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>Can't be had together with this one.</summary>
    public string Rival { get; init; } = "";
}

public sealed record LabSkillKind
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public string Text { get; init; } = "";

    /// <summary>From which level a hero can have it.</summary>
    public int Unlock { get; init; } = 1;
}

public sealed record LabOption
{
    public int Value { get; init; }

    public string Name { get; init; } = "";
}

/// <summary>One word of a scenario and the numbers it takes, such as rush=67.</summary>
public sealed record LabWord
{
    public string Word { get; init; } = "";

    public string Name { get; init; } = "";

    public string About { get; init; } = "";

    public int Least { get; init; }

    public int Most { get; init; }

    public int Usual { get; init; }

    /// <summary>What leaving it out means, or empty if it should always be there.</summary>
    public string Without { get; init; } = "";

    /// <summary>If there are any, only these. Otherwise any number from least to most.</summary>
    public IReadOnlyList<LabOption> Options { get; init; } = [];

    /// <summary>Worth a button of their own.</summary>
    public IReadOnlyList<int> Favorites { get; init; } = [];
}

/// <summary>
/// What a game says about its own heroes and fights, in a file called lab.json in its playtest build. Everything the Fight lab
/// shows comes from here, so Modelr knows no game, and can't fall behind one.
/// </summary>
public sealed record LabGuide
{
    public const string FileName = "lab.json";

    /// <summary>The newest contract this can read.</summary>
    public const int Known = 1;

    public int Contract { get; init; }

    public string Game { get; init; } = "";

    public string Version { get; init; } = "";

    /// <summary>What answers questions about a hero, from the top of the zip.</summary>
    public string Program { get; init; } = "";

    public int MostLevel { get; init; } = 1;

    public int MostUpgrades { get; init; }

    public int SkillKeys { get; init; }

    public int MostRank { get; init; } = 1;

    /// <summary>A win that took longer than this doesn't count in the real game. 0 for no limit.</summary>
    public float ClockMinutes { get; init; }

    /// <summary>What a result calls a win.</summary>
    public string Won { get; init; } = "won";

    /// <summary>What a result calls a run whose minutes were up.</summary>
    public string Late { get; init; } = "late";

    /// <summary>Which of a result's numbers says how many minutes it took.</summary>
    public string Minutes { get; init; } = "Minutes played";

    public IReadOnlyList<string> Slots { get; init; } = [];

    public IReadOnlyList<LabBonusKind> Bonuses { get; init; } = [];

    public IReadOnlyList<LabItemKind> Items { get; init; } = [];

    public IReadOnlyList<LabRarity> Rarities { get; init; } = [];

    public IReadOnlyList<LabNamed> Powers { get; init; } = [];

    public IReadOnlyList<LabTalentKind> Talents { get; init; } = [];

    public IReadOnlyList<LabSkillKind> Skills { get; init; } = [];

    /// <summary>What to fight and who plays. The first is how hard it is: the one with a level to choose.</summary>
    public IReadOnlyList<LabWord> Fight { get; init; } = [];

    /// <summary>Numbers of the game to try out. They never change the game itself.</summary>
    public IReadOnlyList<LabWord> Rules { get; init; } = [];

    /// <summary>Heroes to start from.</summary>
    public IReadOnlyList<LabHero> Heroes { get; init; } = [];

    public LabWord Level => Fight[0];

    public LabItemKind? Item(string id) => Items.FirstOrDefault(i => i.Id == id);

    public LabBonusKind? Bonus(string id) => Bonuses.FirstOrDefault(b => b.Id == id);

    public LabRarity? Rarity(string id) => Rarities.FirstOrDefault(r => r.Id == id);

    /// <summary>Reads it, or says why it can't be used.</summary>
    public static (LabGuide? Guide, string? Problem) Read(string text)
    {
        LabGuide? guide;
        try
        {
            guide = JsonSerializer.Deserialize<LabGuide>(text, LabJson.Options);
        }
        catch (JsonException exception)
        {
            return (null, $"This build's {FileName} can't be read: {exception.Message}");
        }
        if (guide is null || guide.Contract < 1)
            return (null, $"This build's {FileName} isn't one the Fight lab knows.");
        if (guide.Contract > Known)
            return (null, "This build needs a newer Modelr: its Fight lab file is of a later kind.");
        if (guide.Fight.Count == 0 || guide.Heroes.Count == 0 || guide.Slots.Count == 0 || guide.Items.Count == 0 || guide.Program.Length == 0)
            return (null, $"This build's {FileName} is missing its heroes, gear, fights or program.");
        return (guide, null);
    }
}

/// <summary>How the lab's files and questions are written: small first letters, and what a game leaves out is what it usually is.</summary>
public static class LabJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };
}
