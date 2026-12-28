namespace Modelr.Client.Lab;

public sealed record LabBonus(string Stat, float Value);

public sealed record LabPoints(string Name, int Points);

public sealed record LabRank(string Name, int Rank);

/// <summary>A piece of gear as it rolled, before upgrades.</summary>
public sealed record LabPiece
{
    public string Slot { get; init; } = "";

    public string Type { get; init; } = "";

    public string Rarity { get; init; } = "";

    public int Level { get; init; } = 1;

    public int Upgrade { get; init; }

    public float Roll { get; init; } = 1;

    public string Power { get; init; } = "";

    public IReadOnlyList<LabBonus> Bonuses { get; init; } = [];

    /// <summary>Whether they are the same piece, by what is in them.</summary>
    public bool IsSame(LabPiece other) => this with { Bonuses = other.Bonuses } == other && Bonuses.SequenceEqual(other.Bonuses);
}

/// <summary>A hero as the game takes one in a scenario. Always whole, and changed by making another.</summary>
public sealed record LabHero
{
    public string Name { get; init; } = "";

    public int Level { get; init; } = 1;

    public IReadOnlyList<LabPiece> Gear { get; init; } = [];

    public IReadOnlyList<LabPoints> Talents { get; init; } = [];

    /// <summary>In the order of the keys.</summary>
    public IReadOnlyList<LabRank> Skills { get; init; } = [];

    /// <summary>Bonuses no piece has, to see what one more is worth.</summary>
    public IReadOnlyList<LabBonus> Extra { get; init; } = [];

    public LabPiece? Wears(string slot) => Gear.FirstOrDefault(g => g.Slot == slot);

    /// <summary>The same hero with this piece on, instead of what was there.</summary>
    public LabHero Wearing(LabPiece piece) => this with
    {
        Gear = Wears(piece.Slot) is null ? [.. Gear, piece] : [.. Gear.Select(g => g.Slot == piece.Slot ? piece : g)],
    };

    public int PointsIn(string talent) => Talents.FirstOrDefault(t => t.Name == talent)?.Points ?? 0;
}
