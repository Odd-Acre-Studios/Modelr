namespace Modelr.Client.Lab;

/// <summary>
/// Changes to a hero that leave one the build would still take: what no longer fits is dropped. The build's own rules have the
/// last word, and say so when something is wrong after all.
/// </summary>
public static class LabEdits
{
    public static LabPiece OfType(LabGuide guide, LabPiece piece, string type)
    {
        if (guide.Item(type) is not { } item)
            return piece;
        return piece with
        {
            Type = type, Power = item.Powers.Contains(piece.Power) ? piece.Power : "", Bonuses = [.. piece.Bonuses.Where(b => item.Bonuses.Contains(b.Stat))],
        };
    }

    public static LabPiece OfRarity(LabGuide guide, LabPiece piece, string rarity) => guide.Rarity(rarity) is not { } kind ? piece
        : piece with { Rarity = rarity, Power = kind.Power ? piece.Power : "", Bonuses = [.. piece.Bonuses.Take(kind.Bonuses)] };

    /// <summary>Another level, with each bonus as well rolled as before: they grow with it.</summary>
    public static LabPiece OfLevel(LabPiece piece, int level, IReadOnlyList<LabRoll> before, IReadOnlyList<LabRoll> after) => piece with
    {
        Level = level,
        Bonuses = [.. piece.Bonuses.Select(b => before.FirstOrDefault(r => r.Id == b.Stat) is { } old && after.FirstOrDefault(r => r.Id == b.Stat) is { } now
            ? b with { Value = At(now, Quality(old, b.Value)) } : b)],
    };

    /// <summary>The bonuses this piece could still get.</summary>
    public static IReadOnlyList<LabBonusKind> Free(LabGuide guide, LabPiece piece, string? but = null) =>
        [.. guide.Bonuses.Where(b => guide.Item(piece.Type)?.Bonuses.Contains(b.Id) == true && (b.Id == but || piece.Bonuses.All(has => has.Stat != b.Id)))];

    public static bool HasRoom(LabGuide guide, LabPiece piece) =>
        piece.Bonuses.Count < (guide.Rarity(piece.Rarity)?.Bonuses ?? 0) && Free(guide, piece).Count > 0;

    /// <summary>How far a value is from the worst roll (0) to the best (1).</summary>
    public static double Quality(LabRoll roll, float value) => roll.Best <= roll.Worst ? 1 : Math.Clamp((value - roll.Worst) / (double)(roll.Best - roll.Worst), 0, 1);

    /// <summary>The value that far along, never over the best.</summary>
    public static float At(LabRoll roll, double quality)
    {
        double value = roll.Worst + (roll.Best - roll.Worst) * Math.Clamp(quality, 0, 1);
        return Math.Min(roll.Best, (float)Math.Round(value, value >= 1000 ? 0 : 1));
    }

    /// <summary>One point more in a talent, if the tree allows it.</summary>
    public static LabHero Learn(LabGuide guide, LabHero hero, string talent) =>
        CanLearn(guide, hero, talent) ? WithPoints(guide, hero, talent, hero.PointsIn(talent) + 1) : hero;

    /// <summary>One point less, and none in what can't be reached without it.</summary>
    public static LabHero Unlearn(LabGuide guide, LabHero hero, string talent) =>
        hero.PointsIn(talent) == 0 ? hero : Settle(guide, WithPoints(guide, hero, talent, hero.PointsIn(talent) - 1));

    /// <summary>Whether the tree allows another point. Whether the hero has one left, only the build knows.</summary>
    public static bool CanLearn(LabGuide guide, LabHero hero, string talent)
    {
        if (guide.Talents.FirstOrDefault(t => t.Name == talent) is not { } kind || hero.PointsIn(talent) >= kind.Most)
            return false;
        return (kind.Rival.Length == 0 || hero.PointsIn(kind.Rival) == 0) && IsReached(guide, hero, kind);
    }

    private static bool IsReached(LabGuide guide, LabHero hero, LabTalentKind kind)
    {
        bool Full(string name) => guide.Talents.FirstOrDefault(t => t.Name == name) is { } other && hero.PointsIn(name) >= other.Most;
        return kind.Needs.Count > 0 ? kind.Needs.All(Full) : kind.First || kind.Links.Any(Full);
    }

    /// <summary>
    /// Keeps only what can be reached from a first talent. Two that link to each other could otherwise hold each other up.
    /// </summary>
    private static LabHero Settle(LabGuide guide, LabHero hero)
    {
        LabHero settled = hero with { Talents = [] };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (LabTalentKind kind in guide.Talents.Where(t => hero.PointsIn(t.Name) > settled.PointsIn(t.Name)))
            {
                if (!IsReached(guide, settled, kind))
                    continue;
                settled = WithPoints(guide, settled, kind.Name, hero.PointsIn(kind.Name));
                grew = true;
            }
        }
        return settled;
    }

    /// <summary>In the order of the tree, so the same talents always make the same hero.</summary>
    private static LabHero WithPoints(LabGuide guide, LabHero hero, string talent, int points)
    {
        int Of(string name) => name == talent ? points : hero.PointsIn(name);
        return hero with { Talents = [.. guide.Talents.Where(t => Of(t.Name) > 0).Select(t => new LabPoints(t.Name, Of(t.Name)))] };
    }
}
