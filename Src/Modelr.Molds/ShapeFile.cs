using MoldKit;

namespace Modelr.Molds;

/// <summary>What the numbers in an STL mean: the file itself doesn't say.</summary>
public sealed record LengthUnit(string Name, double Millimeters)
{
    public static IReadOnlyList<LengthUnit> All { get; } = [new("Millimeters", 1), new("Centimeters", 10), new("Inches", 25.4), new("Meters", 1000)];

    public override string ToString() => Name;
}

/// <summary>A round shape from a file: a 3D model standing upright, or its outline as heights and radii.</summary>
public sealed class ShapeFile
{
    private readonly TriMesh? _mesh;
    private readonly Profile? _outline;

    private ShapeFile(string path, TriMesh? mesh, Profile? outline)
    {
        (Name, _mesh, _outline) = (Path.GetFileNameWithoutExtension(path), mesh, outline);
        double scale = mesh is null ? 1 : Profile.GuessUnitScale(mesh);
        Guess = LengthUnit.All.First(u => u.Millimeters == scale);
    }

    public static IReadOnlyList<string> Types { get; } = ["stl", "csv"];

    public string Name { get; }

    public LengthUnit Guess { get; }

    /// <summary>An outline is always in millimeters.</summary>
    public bool HasUnit => _mesh is not null;

    /// <exception cref="MoldDesignException">It isn't a file this can read.</exception>
    public static ShapeFile Open(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".stl" => new ShapeFile(path, MeshFiles.ReadStl(path), null),
        ".csv" => new ShapeFile(path, null, Profile.ReadCsv(path)),
        _ => throw new MoldDesignException("Choose an STL, or a CSV with lines of height,radius."),
    };

    public Profile Outline(LengthUnit unit) => _outline ?? Profile.FromMesh(_mesh!, unit.Millimeters);
}
