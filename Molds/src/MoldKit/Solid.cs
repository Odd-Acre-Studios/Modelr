using System.Runtime.InteropServices;

namespace MoldKit;

/// <summary>Raised when the geometry library fails. It means a bug or a bad input, not a design problem.</summary>
public sealed class GeometryException(string message) : Exception(message);

/// <summary>Triangles, ready to save or show. Positions are x,y,z in millimeters.</summary>
public sealed record TriMesh(float[] Positions, int[] Indices)
{
    public int TriangleCount => Indices.Length / 3;
}

/// <summary>A closed 3D solid. Thin wrapper over Manifold 4.0's C functions. Every operation returns a new solid.</summary>
public sealed class Solid : IDisposable
{
    private readonly Handle _h;

    private Solid(IntPtr p)
    {
        _h = new Handle(p);
        var status = Native.manifold_status(_h);
        if (status != 0) { _h.Dispose(); throw new GeometryException($"Manifold reported error {status}."); }
    }

    public void Dispose() => _h.Dispose();
    public double Volume => Native.manifold_volume(_h);
    public bool IsEmpty => Native.manifold_is_empty(_h) != 0;

    public static Solid operator +(Solid a, Solid b) => new(Native.manifold_union(a._h, b._h));
    public static Solid operator -(Solid a, Solid b) => new(Native.manifold_difference(a._h, b._h));
    public static Solid operator &(Solid a, Solid b) => new(Native.manifold_intersection(a._h, b._h));

    public Solid Move(double x, double y, double z) => new(Native.manifold_translate(_h, x, y, z));
    /// <summary>Turns about X, then Y, then Z, in degrees.</summary>
    public Solid Turn(double x, double y, double z) => new(Native.manifold_rotate(_h, x, y, z));
    public Solid TurnZ(double degrees) => Turn(0, 0, degrees);

    /// <summary>Smallest distance between two solids, or <paramref name="search"/> if they are further apart.</summary>
    public double GapTo(Solid other, double search) => Native.manifold_min_gap(_h, other._h, search);

    public static Solid Box(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        using var c = new Solid(Native.manifold_cube(x1 - x0, y1 - y0, z1 - z0, 0));
        return c.Move(x0, y0, z0);
    }

    /// <summary>Upright cylinder or cone standing on z0.</summary>
    public static Solid Cylinder(double x, double y, double z0, double height, double radius, double? topRadius = null, int segments = 64)
    {
        var q = new Native.Quality { Segments = segments };
        using var c = new Solid(Native.manifold_cylinder(height, radius, topRadius ?? radius, in q, 0));
        return c.Move(x, y, z0);
    }

    /// <summary>Pulls an outline (counter-clockwise, no holes) up from z = 0, twisting it on the way if asked.</summary>
    public static Solid Extrude(IReadOnlyList<(double X, double Y)> outline, double height, int slices = 0, double twistDegrees = 0) =>
        WithPolygons(outline, p => Native.manifold_extrude(p, height, slices, twistDegrees, 1, 1));

    /// <summary>Spins an outline of (radius, height) points about the Z axis. Counter-clockwise, radius never negative.</summary>
    public static Solid Revolve(IReadOnlyList<(double R, double Z)> outline, int segments)
    {
        return WithPolygons(outline, p =>
        {
            var q = new Native.Quality { Segments = segments };
            return Native.manifold_revolve(p, in q, 360);
        });
    }

    /// <summary>The smallest convex solid around some points.</summary>
    public static Solid Hull(params (double X, double Y, double Z)[] points)
    {
        var v = points.Select(p => new Native.Vec3 { X = p.X, Y = p.Y, Z = p.Z }).ToArray();
        return new Solid(Native.manifold_hull_pts(v, (nuint)v.Length));
    }

    /// <summary>Makes a solid from closed triangles. Throws if the mesh has holes.</summary>
    public static Solid FromMesh(TriMesh m)
    {
        var g = Native.manifold_meshgl(m.Positions, (nuint)(m.Positions.Length / 3), 3, m.Indices, (nuint)m.TriangleCount);
        try { return new Solid(Native.manifold_of_meshgl(g)); }
        finally { Native.manifold_delete_meshgl(g); }
    }

    /// <summary>Joins solids together and disposes them.</summary>
    public static Solid Union(IEnumerable<Solid> parts)
    {
        Solid? all = null;
        foreach (var p in parts)
        {
            if (all is null) { all = p; continue; }
            var next = all + p;
            all.Dispose(); p.Dispose();
            all = next;
        }
        return all ?? throw new ArgumentException("Nothing to join.");
    }

    public TriMesh ToMesh()
    {
        var g = Native.manifold_get_meshgl(_h);
        try
        {
            int props = (int)Native.manifold_meshgl_num_prop(g), verts = (int)Native.manifold_meshgl_num_vert(g), tris = (int)Native.manifold_meshgl_num_tri(g);
            var raw = new float[verts * props];
            var idx = new int[tris * 3];
            if (tris > 0)
            {
                Marshal.Copy(Native.manifold_meshgl_vert_properties(g), raw, 0, raw.Length);
                Marshal.Copy(Native.manifold_meshgl_tri_verts(g), idx, 0, idx.Length);
            }
            if (props == 3) return new TriMesh(raw, idx);
            var pos = new float[verts * 3];
            for (var i = 0; i < verts; i++) Array.Copy(raw, i * props, pos, i * 3, 3);
            return new TriMesh(pos, idx);
        }
        finally { Native.manifold_delete_meshgl(g); }
    }

    private static Solid WithPolygons(IReadOnlyList<(double X, double Y)> outline, Func<IntPtr, IntPtr> make)
    {
        var v = outline.Select(p => new Native.Vec2 { X = p.X, Y = p.Y }).ToArray();
        var simple = Native.manifold_simple_polygon(v, (nuint)v.Length);
        var polys = Native.manifold_polygons([simple], 1);
        try { return new Solid(make(polys)); }
        finally { Native.manifold_delete_polygons(polys); Native.manifold_delete_simple_polygon(simple); }
    }

    private sealed class Handle : SafeHandle
    {
        public Handle(IntPtr p) : base(IntPtr.Zero, true) => SetHandle(p);
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle() { Native.manifold_delete_manifold(handle); return true; }
    }

    private static class Native
    {
        private const string Lib = "manifoldc";     // manifoldc.dll, libmanifoldc.dylib or libmanifoldc.so

        [StructLayout(LayoutKind.Sequential)] public struct Vec2 { public double X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct Vec3 { public double X, Y, Z; }
        [StructLayout(LayoutKind.Sequential)] public struct Quality { public int Segments; public double MinAngle, MinEdge; }

        [DllImport(Lib)] public static extern IntPtr manifold_simple_polygon([In] Vec2[] ps, nuint n);
        [DllImport(Lib)] public static extern IntPtr manifold_polygons([In] IntPtr[] ps, nuint n);
        [DllImport(Lib)] public static extern void manifold_delete_simple_polygon(IntPtr p);
        [DllImport(Lib)] public static extern void manifold_delete_polygons(IntPtr p);
        [DllImport(Lib)] public static extern void manifold_delete_manifold(IntPtr m);
        [DllImport(Lib)] public static extern void manifold_delete_meshgl(IntPtr m);
        [DllImport(Lib)] public static extern int manifold_status(Handle m);
        [DllImport(Lib)] public static extern int manifold_is_empty(Handle m);
        [DllImport(Lib)] public static extern double manifold_volume(Handle m);
        [DllImport(Lib)] public static extern double manifold_min_gap(Handle a, Handle b, double search);
        [DllImport(Lib)] public static extern IntPtr manifold_union(Handle a, Handle b);
        [DllImport(Lib)] public static extern IntPtr manifold_difference(Handle a, Handle b);
        [DllImport(Lib)] public static extern IntPtr manifold_intersection(Handle a, Handle b);
        [DllImport(Lib)] public static extern IntPtr manifold_translate(Handle m, double x, double y, double z);
        [DllImport(Lib)] public static extern IntPtr manifold_rotate(Handle m, double x, double y, double z);
        [DllImport(Lib)] public static extern IntPtr manifold_cube(double x, double y, double z, int center);
        [DllImport(Lib)] public static extern IntPtr manifold_cylinder(double h, double r0, double r1, in Quality q, int center);
        [DllImport(Lib)] public static extern IntPtr manifold_extrude(IntPtr polys, double h, int slices, double twist, double sx, double sy);
        [DllImport(Lib)] public static extern IntPtr manifold_revolve(IntPtr polys, in Quality q, double degrees);
        [DllImport(Lib)] public static extern IntPtr manifold_hull_pts([In] Vec3[] ps, nuint n);
        [DllImport(Lib)] public static extern IntPtr manifold_meshgl([In] float[] v, nuint nv, nuint props, [In] int[] t, nuint nt);
        [DllImport(Lib)] public static extern IntPtr manifold_of_meshgl(IntPtr g);
        [DllImport(Lib)] public static extern IntPtr manifold_get_meshgl(Handle m);
        [DllImport(Lib)] public static extern nuint manifold_meshgl_num_prop(IntPtr g);
        [DllImport(Lib)] public static extern nuint manifold_meshgl_num_vert(IntPtr g);
        [DllImport(Lib)] public static extern nuint manifold_meshgl_num_tri(IntPtr g);
        [DllImport(Lib)] public static extern IntPtr manifold_meshgl_vert_properties(IntPtr g);
        [DllImport(Lib)] public static extern IntPtr manifold_meshgl_tri_verts(IntPtr g);
    }
}
