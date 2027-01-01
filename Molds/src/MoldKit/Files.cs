using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace MoldKit;

/// <summary>Reads and writes STL, and writes 3MF. Nothing here overwrites a file unless told to.</summary>
public static class MeshFiles
{
    public static TriMesh ReadStl(string path)
    {
        var b = File.ReadAllBytes(path);
        var verts = new List<float>();
        if (b.Length >= 84 && BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(80)) is var n && b.Length == 84 + 50L * n)
        {
            verts.Capacity = (int)n * 9;
            for (var t = 0; t < n; t++)
                for (var i = 0; i < 9; i++) verts.Add(BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(84 + t * 50 + 12 + i * 4)));
        }
        else if (Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 512)).TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var line in Encoding.ASCII.GetString(b).Split('\n'))
            {
                var w = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 4 && w[0].Equals("vertex", StringComparison.OrdinalIgnoreCase))
                    for (var i = 1; i < 4; i++) verts.Add(float.TryParse(w[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN);
            }
        }
        if (verts.Count == 0 || verts.Count % 9 != 0 || verts.Any(v => !float.IsFinite(v))) throw new MoldDesignException("That file isn't an STL I can read.");
        return new TriMesh([.. verts], [.. Enumerable.Range(0, verts.Count / 3)]);
    }

    public static void WriteStl(string path, TriMesh m, bool overwrite = false)
    {
        using var f = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew);
        using var w = new BinaryWriter(f);
        w.Write(new byte[80]);
        w.Write(m.TriangleCount);
        var p = m.Positions;
        for (var t = 0; t < m.Indices.Length; t += 3)
        {
            int a = m.Indices[t] * 3, b = m.Indices[t + 1] * 3, c = m.Indices[t + 2] * 3;
            float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, l = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l > 0) { nx /= l; ny /= l; nz /= l; }
            w.Write(nx); w.Write(ny); w.Write(nz);
            foreach (var v in new[] { a, b, c }) { w.Write(p[v]); w.Write(p[v + 1]); w.Write(p[v + 2]); }
            w.Write((ushort)0);
        }
    }

    /// <summary>All parts in one file, each copy separate and laid out in rows so the slicer can arrange them.</summary>
    public static void Write3mf(string path, IReadOnlyList<MoldPart> parts, bool overwrite = false)
    {
        using var f = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew);
        using var zip = new ZipArchive(f, ZipArchiveMode.Create);
        void Entry(string name, Action<StreamWriter> write)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            write(w);
        }
        Entry("[Content_Types].xml", w => w.Write("""<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/></Types>"""));
        Entry("_rels/.rels", w => w.Write("""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/></Relationships>"""));
        Entry("3D/3dmodel.model", w =>
        {
            string N(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
            w.Write("""<?xml version="1.0" encoding="UTF-8"?><model unit="millimeter" xml:lang="en-US" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02"><resources>""");
            var items = new StringBuilder();
            double x = 0, y = 0, row = 0;
            var id = 0;
            foreach (var part in parts)
            {
                var p = part.Mesh.Positions;
                double[] lo = [1e9, 1e9], hi = [-1e9, -1e9];
                for (var i = 0; i < p.Length; i += 3) for (var c = 0; c < 2; c++) { lo[c] = Math.Min(lo[c], p[i + c]); hi[c] = Math.Max(hi[c], p[i + c]); }
                for (var copy = 1; copy <= part.Quantity; copy++)
                {
                    id++;
                    w.Write($"<object id=\"{id}\" type=\"model\" name=\"{part.Name}{(part.Quantity > 1 ? $" {copy}" : "")}\"><mesh><vertices>");
                    for (var i = 0; i < p.Length; i += 3) w.Write($"<vertex x=\"{N(p[i])}\" y=\"{N(p[i + 1])}\" z=\"{N(p[i + 2])}\"/>");
                    w.Write("</vertices><triangles>");
                    var t = part.Mesh.Indices;
                    for (var i = 0; i < t.Length; i += 3) w.Write($"<triangle v1=\"{t[i]}\" v2=\"{t[i + 1]}\" v3=\"{t[i + 2]}\"/>");
                    w.Write("</triangles></mesh></object>");
                    if (x > 0 && x + hi[0] - lo[0] > 500) { x = 0; y += row + 10; row = 0; }
                    items.Append($"<item objectid=\"{id}\" transform=\"1 0 0 0 1 0 0 0 1 {N(x - lo[0])} {N(y - lo[1])} 0\"/>");
                    x += hi[0] - lo[0] + 10; row = Math.Max(row, hi[1] - lo[1]);
                }
            }
            w.Write($"</resources><build>{items}</build></model>");
        });
    }

    /// <summary>Writes the whole set into a new folder. Fails if the folder already has anything in it.</summary>
    public static void SaveAll(string folder, MoldResult mold, IReadOnlyList<CheckResult> checks)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException($"{folder} already has files in it. Pick a new folder.");
        Directory.CreateDirectory(folder);
        foreach (var p in mold.Parts) WriteStl(Path.Combine(folder, p.Id + ".stl"), p.Mesh);
        foreach (var p in MoldBuilder.BuildFitTest(mold.Settings)) WriteStl(Path.Combine(folder, p.Id + ".stl"), p.Mesh);
        Write3mf(Path.Combine(folder, "all-parts.3mf"), mold.Parts);
        var report = new
        {
            mold.Dimensions,
            mold.Release,
            mold.Settings,
            Parts = mold.Parts.Select(p => new { p.Id, p.Name, p.Quantity, VolumeCm3 = Math.Round(p.VolumeCm3, 1), Triangles = p.Mesh.TriangleCount }),
            Passed = checks.All(c => c.Passed),
            Checks = checks,
        };
        File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}
