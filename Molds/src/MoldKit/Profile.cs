using System.Globalization;

namespace MoldKit;

/// <summary>The side outline of a round shape: a radius at each height. z = 0 is the foot of the pot, the top is the rim.</summary>
public sealed class Profile
{
    private readonly double[] _z, _r;

    public Profile(IEnumerable<(double Z, double R)> points)
    {
        var p = points.OrderBy(q => q.Z).ToList();
        if (p.Count < 2) throw new MoldDesignException("The outline needs at least two points.");
        if (p.Any(q => !double.IsFinite(q.Z) || !double.IsFinite(q.R) || q.R < 0)) throw new MoldDesignException("The outline has a bad number in it.");
        for (var i = 1; i < p.Count; i++)
            if (p[i].Z - p[i - 1].Z < 1e-6) throw new MoldDesignException("The outline has two points at the same height. Each height needs one radius.");
        _z = p.Select(q => q.Z - p[0].Z).ToArray();
        _r = p.Select(q => q.R).ToArray();
    }

    /// <summary>Reads lines of "height,radius" in millimeters. Lines that start with a letter are headings.</summary>
    public static Profile ReadCsv(string path) => new(File.ReadLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !char.IsLetter(l[0])).Select(l =>
        l.Split(',') is [var z, var r] && Number(z) is { } height && Number(r) is { } radius ? (height, radius)
            : throw new MoldDesignException($"Each line of the outline needs a height and a radius, such as 12.5,40. This one doesn't: {l}")));

    private static double? Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    public double Height => _z[^1];
    public double MaxRadius => _r.Max();
    public IEnumerable<(double Z, double R)> Points => _z.Zip(_r);

    public double RadiusAt(double z)
    {
        if (z <= 0) return _r[0];
        if (z >= Height) return _r[^1];
        var i = Array.BinarySearch(_z, z);
        if (i >= 0) return _r[i];
        i = ~i;
        var t = (z - _z[i - 1]) / (_z[i] - _z[i - 1]);
        return _r[i - 1] + t * (_r[i] - _r[i - 1]);
    }

    /// <summary>The tightest place a piece passes on its way up from this height to the rim.</summary>
    public double TightestAbove(double z) => _z.Zip(_r).Where(p => p.First >= z).Select(p => p.Second).Append(RadiusAt(z)).Min();

    public double VolumeMm3
    {
        get
        {
            double v = 0;
            for (var i = 1; i < _z.Length; i++) v += Math.PI / 3 * (_z[i] - _z[i - 1]) * (_r[i] * _r[i] + _r[i] * _r[i - 1] + _r[i - 1] * _r[i - 1]);
            return v;
        }
    }

    public Profile Scale(double k) => new(Points.Select(p => (p.Z * k, p.R * k)));

    /// <summary>A ball with the top and bottom cut off level.</summary>
    public static Profile CutSphere(double diameter, double height, int steps = 240)
    {
        var r = diameter / 2;
        if (!(diameter > 0 && height > 0 && height < diameter)) throw new MoldDesignException("The height has to be less than the ball's width.");
        return new Profile(Enumerable.Range(0, steps + 1).Select(i =>
        {
            var z = height * i / steps;
            return (z, Math.Sqrt(r * r - (z - height / 2) * (z - height / 2)));
        }));
    }

    /// <summary>Carries the side straight on through the last few tenths, replacing rounded-over ends.</summary>
    public Profile WithSquareEnds(double depth)
    {
        if (depth <= 0 || Height < depth * 6) return this;
        var h = Height;
        double Low(double z) => RadiusAt(depth) + (RadiusAt(depth) - RadiusAt(2 * depth)) * (depth - z) / depth;
        double High(double z) => RadiusAt(h - depth) + (RadiusAt(h - depth) - RadiusAt(h - 2 * depth)) * (z - (h - depth)) / depth;
        var mid = Points.Where(p => p.Z > depth && p.Z < h - depth);
        return new Profile([(0, Low(0)), (depth, RadiusAt(depth)), .. mid, (h - depth, RadiusAt(h - depth)), (h, High(h))]);
    }

    /// <summary>
    /// Reads the outline from a round 3D model standing upright (Z up). Throws if the model isn't round, because
    /// the mold turns on a center line.
    /// </summary>
    public static Profile FromMesh(TriMesh mesh, double unitScale = 1, int levels = 240)
    {
        var p = mesh.Positions;
        double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
        for (var i = 0; i < p.Length; i++) { lo[i % 3] = Math.Min(lo[i % 3], p[i]); hi[i % 3] = Math.Max(hi[i % 3], p[i]); }
        if (p.Length == 0 || hi[2] - lo[2] <= 0) throw new MoldDesignException("The model is empty or flat.");
        double cx = (lo[0] + hi[0]) / 2, cy = (lo[1] + hi[1]) / 2, height = hi[2] - lo[2];

        double[] near = Enumerable.Repeat(double.MaxValue, levels + 1).ToArray(), far = new double[levels + 1];
        // stay a hair inside both ends, where a slice would run along the flat face
        double LevelZ(int k) => lo[2] + height * Math.Clamp((double)k / levels, 1e-4, 1 - 1e-4);
        var tri = new double[3, 3];
        Span<(double X, double Y)> cut = stackalloc (double, double)[3];
        for (var t = 0; t < mesh.Indices.Length; t += 3)
        {
            double zl = double.MaxValue, zh = double.MinValue;
            for (var c = 0; c < 3; c++)
            {
                var v = mesh.Indices[t + c] * 3;
                tri[c, 0] = p[v] - cx; tri[c, 1] = p[v + 1] - cy; tri[c, 2] = p[v + 2];
                zl = Math.Min(zl, tri[c, 2]); zh = Math.Max(zh, tri[c, 2]);
            }
            var k0 = Math.Max(0, (int)Math.Floor((zl - lo[2]) / height * levels) - 1);
            var k1 = Math.Min(levels, (int)Math.Ceiling((zh - lo[2]) / height * levels) + 1);
            for (var k = k0; k <= k1; k++)
            {
                var z = LevelZ(k);
                var n = 0;
                for (var c = 0; c < 3; c++)
                {
                    var d = (c + 1) % 3;
                    double za = tri[c, 2], zb = tri[d, 2];
                    if (za < z == zb < z) continue;
                    var s = (z - za) / (zb - za);
                    cut[n++] = (tri[c, 0] + s * (tri[d, 0] - tri[c, 0]), tri[c, 1] + s * (tri[d, 1] - tri[c, 1]));
                }
                if (n != 2) continue;
                far[k] = Math.Max(far[k], Math.Max(Len(cut[0]), Len(cut[1])));
                near[k] = Math.Min(near[k], DistanceToSegment(cut[0], cut[1]));
            }
        }
        for (var k = 1; k < levels; k++)
        {
            if (far[k] <= 0) throw new MoldDesignException("The model has a gap in it.");
            if (far[k] - near[k] > Math.Max(0.02 * far[k], 0.3 / unitScale))
                throw new MoldDesignException($"The model isn't round {100.0 * k / levels:0}% of the way up (between {near[k] * unitScale:0.0} and {far[k] * unitScale:0.0} mm from the center). It needs to be a solid, round shape standing upright, with Z up.");
        }
        return new Profile(Enumerable.Range(0, levels + 1).Select(k => (height * k / levels * unitScale, far[k] * unitScale)));

        static double Len((double X, double Y) q) => Math.Sqrt(q.X * q.X + q.Y * q.Y);
        static double DistanceToSegment((double X, double Y) a, (double X, double Y) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy;
            var s = l < 1e-18 ? 0 : Math.Clamp(-(a.X * dx + a.Y * dy) / l, 0, 1);
            return Len((a.X + s * dx, a.Y + s * dy));
        }
    }

    /// <summary>Blender often saves meters. Nobody makes a mug under 2 mm wide, so treat anything that small as meters.</summary>
    public static double GuessUnitScale(TriMesh mesh)
    {
        var max = mesh.Positions.Max();
        var min = mesh.Positions.Min();
        return max - min < 2 ? 1000 : 1;
    }
}
