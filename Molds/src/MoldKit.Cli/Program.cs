using System.Globalization;
using System.Text.Json;
using MoldKit;

const string help = """
    moldkit --out FOLDER  (--stl FILE | --sphere WIDTHxHEIGHT | --profile FILE.csv)  [options]

      --stl FILE          a solid, round shape standing upright (Z up)
      --units mm|m|in     units of the STL. Guessed if you leave it out.
      --sphere 160x120    a ball with the top and bottom cut off, in mm
      --profile FILE      lines of "height,radius" in mm
      --settings FILE     MoldSettings as JSON, for example {"clayShrinkagePercent": 12}
      --core MM           half the core's width. Chosen for you if you leave it out.
      --shrinkage PERCENT

    Exit codes: 0 made and passed every check, 1 something broke, 2 the shape or settings can't work, 3 made but a check failed.
    """;
var a = new Dictionary<string, string>();
for (var i = 0; i < args.Length; i++)
{
    if (!args[i].StartsWith("--") || i + 1 >= args.Length) { Console.Error.WriteLine(help); return 2; }
    a[args[i][2..]] = args[++i];
}
double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new MoldDesignException($"'{s}' isn't a number.");
try
{
    if (!a.TryGetValue("out", out var folder)) { Console.Error.WriteLine(help); return 2; }
    Profile shape;
    if (a.TryGetValue("stl", out var file))
    {
        var mesh = MeshFiles.ReadStl(file);
        var scale = a.GetValueOrDefault("units") switch { null => Profile.GuessUnitScale(mesh), "mm" => 1, "m" => 1000, "in" => 25.4, var u => throw new MoldDesignException($"Unknown units '{u}'.") };
        if (!a.ContainsKey("units")) Console.WriteLine($"Reading the file as {(scale == 1000 ? "meters" : "millimeters")}");
        shape = Profile.FromMesh(mesh, scale);
    }
    else if (a.TryGetValue("sphere", out var size) && size.Split('x') is [var w, var h]) shape = Profile.CutSphere(Num(w), Num(h));
    else if (a.TryGetValue("profile", out var csv)) shape = Profile.ReadCsv(csv);
    else { Console.Error.WriteLine(help); return 2; }

    var s = a.TryGetValue("settings", out var json) ? JsonSerializer.Deserialize<MoldSettings>(File.ReadAllText(json), new JsonSerializerOptions(JsonSerializerDefaults.Web))! : new MoldSettings();
    if (a.TryGetValue("core", out var c0)) s = s with { CoreHalfWidth = Num(c0) };
    if (a.TryGetValue("shrinkage", out var sh)) s = s with { ClayShrinkagePercent = Num(sh) };

    var mold = MoldBuilder.Build(shape, s, new Say());
    Console.WriteLine("Checking it goes together and comes apart");
    var checks = MoldChecker.Check(mold);
    MeshFiles.SaveAll(folder, mold, checks);
    foreach (var c in checks) Console.WriteLine($"  {(c.Passed ? "ok  " : "FAIL")} {c.Name}: {c.Detail}");
    var d = mold.Dimensions;
    Console.WriteLine($"{d.Width:0.0} mm wide, {d.Height:0.0} mm tall, opening {d.OpeningDiameter:0.0} mm, core {d.CoreWidth:0.0} mm, lid {d.LidDiameter:0.0} mm");
    Console.WriteLine($"Saved {folder}");
    return checks.All(c => c.Passed) ? 0 : 3;
}
catch (MoldDesignException e) { Console.Error.WriteLine("Can't make this mold: " + e.Message); return 2; }
catch (Exception e) { Console.Error.WriteLine("Something broke: " + e.Message); return 1; }

sealed class Say : IProgress<string> { public void Report(string what) => Console.WriteLine(what); }
