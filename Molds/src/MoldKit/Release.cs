namespace MoldKit;

/// <summary>How the pieces come out of the clay, looking straight down on the mold.</summary>
/// <param name="KeySlide">How far each key moves toward the center before it lifts, in mm.</param>
/// <param name="SideIn">How far the first side piece moves in.</param>
/// <param name="SideAcross">How far it moves sideways at the same time.</param>
/// <param name="Room">Room left between the tightest piece and the clay opening.</param>
public sealed record ReleasePlan(double KeySlide, double SideIn, double SideAcross, double Room);

/// <summary>
/// Works out whether every piece can leave through the opening. Each piece, seen from above, is a flat-sided
/// slice of a circle, so every outline is convex and the tests stay simple and exact.
/// Order: core straight up, then keys, then sides. The first key and first side are the hard ones, because all
/// the others are still in the way.
/// </summary>
internal static class Release
{
    private readonly record struct P(double X, double Y);

    public static ReleasePlan? Plan(Profile shape, double core, double margin, MoldSettings s)
    {
        var widest = shape.Points.MaxBy(p => p.R);
        var opening = shape.TightestAbove(widest.Z);
        double face = core + s.CoreFaceGap, seam = s.SeamGap / 2;
        var levels = shape.Points.Where(p => p.R > face).ToArray();

        P[] Key(double r) => Slice(r, face, seam, core);
        P[] Side(double r) => Slice(r, face, -r, -seam);
        static P[] Rot(P[] q, int k) { for (var i = 0; i < k; i++) q = q.Select(p => new P(p.Y, -p.X)).ToArray(); return q; }

        P[] key = Key(widest.R), side = Side(widest.R);
        if (key.Length < 3 || side.Length < 3) return null;
        var otherKeys = Enumerable.Range(1, 3).Select(k => Rot(key, k)).ToArray();
        var allSides = Enumerable.Range(0, 4).Select(k => Rot(side, k)).ToArray();

        // room between a moved piece and the clay, at the opening and at every height lower down
        double Room(Func<double, P[]> piece, P[] top, double dx, double dy)
        {
            var room = opening - Reach(top, dx, dy);
            if (room < margin) return room;
            foreach (var (_, r) in levels)
                if (r < opening && r - Reach(piece(r), dx, dy) < 0) return -1;
            return room;
        }

        double? slide = null, keyRoom = null;
        for (var d = 0.0; d < 2 * core; d += 0.25)
        {
            var room = Room(Key, key, 0, -d);
            if (room < margin) continue;
            var sweep = key.Concat(key.Select(p => new P(p.X, p.Y - d))).ToArray();
            if (otherKeys.Concat(allSides).All(o => Apart(sweep, o))) { slide = d; keyRoom = room; }
            break;
        }
        if (slide is null) return null;

        (double Cost, double In, double Across, double Room)? best = null;
        for (var across = 0.0; across < widest.R; across += 1)
            for (var inward = 0.0; inward < widest.R; inward += 1)
            {
                var cost = across * across + inward * inward;
                if (best is { } b && b.Cost <= cost) continue;
                var room = Room(Side, side, across, -inward);
                if (room < margin) continue;
                var sweep = side.Concat(side.Select(p => new P(p.X + across, p.Y - inward))).ToArray();
                if (allSides.Skip(1).All(o => Apart(sweep, o))) best = (cost, inward, across, room);
            }
        return best is { } w ? new ReleasePlan(slide.Value, w.In, w.Across, Math.Min(w.Room, keyRoom!.Value)) : null;
    }

    /// <summary>The part of a circle above y = face and between two upright lines.</summary>
    private static P[] Slice(double r, double face, double x0, double x1)
    {
        var half = r > face ? Math.Sqrt(r * r - face * face) : 0;
        double a = Math.Max(x0, -half), b = Math.Min(x1, half);
        if (b - a < 1e-6) return [];
        var pts = new List<P> { new(a, face), new(b, face) };
        const int n = 48;
        for (var i = 0; i <= n; i++) { var x = b + (a - b) * i / n; pts.Add(new P(x, Math.Sqrt(Math.Max(0, r * r - x * x)))); }
        return [.. pts];
    }

    private static double Reach(P[] q, double dx, double dy)
    {
        double m = 0;
        foreach (var p in q) m = Math.Max(m, (p.X + dx) * (p.X + dx) + (p.Y + dy) * (p.Y + dy));
        return Math.Sqrt(m);
    }

    /// <summary>True if a straight line can be drawn between two groups of points.</summary>
    private static bool Apart(P[] a, P[] b) => Divides(Hull(a), b) || Divides(Hull(b), a);

    private static bool Divides(List<P> hull, P[] other)
    {
        for (var i = 0; i < hull.Count; i++)
        {
            P p = hull[i], q = hull[(i + 1) % hull.Count];
            double nx = q.Y - p.Y, ny = p.X - q.X, l = Math.Sqrt(nx * nx + ny * ny);
            if (l < 1e-9) continue;
            if (other.All(o => ((o.X - p.X) * nx + (o.Y - p.Y) * ny) / l > -1e-6)) return true;
        }
        return false;
    }

    private static List<P> Hull(P[] pts)
    {
        var s = pts.OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        static double Turn(P o, P a, P b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        List<P> Half(IEnumerable<P> q)
        {
            var h = new List<P>();
            foreach (var p in q) { while (h.Count > 1 && Turn(h[^2], h[^1], p) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
            h.RemoveAt(h.Count - 1);
            return h;
        }
        return [.. Half(s), .. Half(s.Reverse())];
    }
}
