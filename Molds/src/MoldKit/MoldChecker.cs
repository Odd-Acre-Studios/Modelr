namespace MoldKit;

public sealed record CheckResult(string Name, bool Passed, string Detail);

/// <summary>
/// Puts the finished mold together and tests it, working from the finished parts and not from the numbers that
/// made them. Run it after every build. A failed check means the files shouldn't be printed.
/// </summary>
public static class MoldChecker
{
    public static IReadOnlyList<CheckResult> Check(MoldResult mold, CancellationToken cancel = default)
    {
        var results = new List<CheckResult>();
        void Add(string name, bool ok, string detail) { cancel.ThrowIfCancellationRequested(); results.Add(new(name, ok, detail)); }

        foreach (var p in mold.Parts)
        {
            var (open, pieces) = Topology(p.Mesh);
            Add($"{p.Name} is one closed solid", open == 0 && pieces == 1, $"{open} open edges, {pieces} piece(s)");
            var z = p.Mesh.Positions.Where((_, i) => i % 3 == 2).Min();
            Add($"{p.Name} sits flat on the bed", Math.Abs(z) < 0.01, $"lowest point at {z:0.000} mm");
        }

        var solids = mold.Parts.ToDictionary(p => p.Id, p => Solid.FromMesh(p.Assembled));
        var placed = mold.Parts.SelectMany(p => p.Placements.Select((at, i) =>
        {
            using var t = solids[p.Id].TurnZ(at.TurnDegrees);
            return (p.Id, Name: p.Quantity > 1 ? $"{p.Name} {i + 1}" : p.Name, Solid: t.Move(0, 0, at.Lift));
        })).ToList();
        try
        {
            double worst = 0; var which = "none";
            double seam = 9, face = 9;
            for (var i = 0; i < placed.Count; i++)
                for (var j = i + 1; j < placed.Count; j++)
                {
                    cancel.ThrowIfCancellationRequested();
                    using var both = placed[i].Solid & placed[j].Solid;
                    if (both.Volume > worst) { worst = both.Volume; which = $"{placed[i].Name} and {placed[j].Name}"; }
                    bool a = IsSegment(placed[i].Id), b = IsSegment(placed[j].Id);
                    if (a && b) seam = Math.Min(seam, placed[i].Solid.GapTo(placed[j].Solid, 2));
                    else if (placed[i].Id == "core" && b) face = Math.Min(face, placed[i].Solid.GapTo(placed[j].Solid, 2));
                }
            Add("No parts overlap", worst < 0.01, $"largest overlap {worst:0.0000} mm3 ({which})");
            Add("Core gap is as set", Math.Abs(face - mold.Settings.CoreFaceGap) < 0.01, $"{face:0.000} mm");
            Add("Segment gap is as set", seam > Math.Min(mold.Settings.SeamGap, mold.Settings.CoreFaceGap) - 0.01, $"{seam:0.000} mm");

            using (var shape = Solid.Revolve([(0, 0), .. mold.Shape.Points.Select(p => (p.R, p.Z)), (0, mold.Shape.Height)], mold.Settings.RoundSegments))
            using (var slab = Solid.Box(-500, -500, -1, 500, 500, mold.Shape.Height))
            {
                double outside = 0, filled = 0;
                foreach (var p in placed.Where(p => p.Id == "core" || IsSegment(p.Id)))
                {
                    using var low = p.Solid & slab;
                    using var over = low - shape;
                    outside += over.Volume; filled += low.Volume;
                }
                Add("Nothing sticks out of the shape", outside < 1, $"{outside:0.000} mm3 outside");
                Add("The shape is filled", filled / shape.Volume > 0.95, $"{100 * filled / shape.Volume:0.0}% solid, the rest is gaps");
            }

            // the lid: drops on when open, turns without catching, and can't lift off when locked
            var lid = placed.Single(p => p.Id == "lid").Solid;
            var pins = placed.Where(p => IsSegment(p.Id) || p.Id == "core").Select(p => p.Solid).ToArray();
            double Hits(double turn, double lift)
            {
                using var t = lid.TurnZ(turn);
                using var l = t.Move(0, 0, lift);
                return pins.Sum(p => { using var x = l & p; return x.Volume; });
            }
            double turning = 0, dropping = 0;
            for (var d = 0; d <= Mechanism.LidTurn; d += 3) turning = Math.Max(turning, Hits(d, 0.02));
            for (var z = 0.02; z < 20; z += 1) dropping = Math.Max(dropping, Hits(Mechanism.LidTurn, z));
            Add("The lid drops on when open", dropping < 0.01, $"{dropping:0.000} mm3 in the way");
            Add("The lid turns freely", turning < 0.01, $"{turning:0.000} mm3 in the way over {Mechanism.LidTurn} degrees");
            var held = Hits(0, 2);
            Add("The lid holds when locked", held > 5, $"{held:0.0} mm3 of pin above it");

            // the nut: follows the thread all the way, and can't be pulled straight off
            var nut = placed.Single(p => p.Id == "nut").Solid;
            var core = placed.Single(p => p.Id == "core").Solid;
            double NutHits(double up, bool turn)
            {
                using var m = nut.Move(0, 0, up);
                using var t = turn ? m.TurnedForMove(up) : m.TurnZ(0);
                using var x = t & core;
                return x.Volume;
            }
            var screwing = Enumerable.Range(0, 12).Max(i => NutHits(i * 0.9, true));
            var pulling = NutHits(Mechanism.Pitch / 2, false);
            Add("The nut screws on", screwing < 0.05, $"{screwing:0.000} mm3 in the way");
            Add("The nut holds", pulling > 10, $"{pulling:0.0} mm3 of thread in the way of a straight pull");
        }
        finally
        {
            foreach (var p in placed) p.Solid.Dispose();
            foreach (var p in solids.Values) p.Dispose();
        }
        Add("Every piece comes out of the clay", mold.Release.Room >= mold.Settings.LeastReleaseMargin, $"keys slide in {mold.Release.KeySlide:0.0} mm, the first side piece moves {mold.Release.SideIn:0} mm in and {mold.Release.SideAcross:0} mm across, with {mold.Release.Room:0.0} mm to spare");
        return results;
    }

    private static bool IsSegment(string id) => id is "key" or "side";

    /// <summary>Counts edges that don't have exactly one partner, and separate pieces.</summary>
    private static (int Open, int Pieces) Topology(TriMesh m)
    {
        var edges = new Dictionary<(int, int), int>();
        var parent = Enumerable.Range(0, m.Positions.Length / 3).ToArray();
        int Root(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
        for (var t = 0; t < m.Indices.Length; t += 3)
            for (var c = 0; c < 3; c++)
            {
                int a = m.Indices[t + c], b = m.Indices[t + (c + 1) % 3];
                edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
                parent[Root(a)] = Root(b);
            }
        return (edges.Count(e => e.Value != 1 || edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) != 1), m.Indices.Select(Root).Distinct().Count());
    }
}
