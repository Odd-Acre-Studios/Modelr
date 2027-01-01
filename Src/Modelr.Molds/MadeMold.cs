using System.Globalization;
using Modelr.Client.Prints;
using Modelr.Core.Settings;
using MoldKit;

namespace Modelr.Molds;

/// <summary>A mold that was made and checked. One that failed a check is shown, but never saved.</summary>
public sealed record MadeMold(string Name, MoldResult Mold, IReadOnlyList<CheckResult> Checks)
{
    public bool Passed => Checks.All(c => c.Passed);

    public string Sizes
    {
        get
        {
            MoldDimensions d = Mold.Dimensions;
            return string.Create(CultureInfo.InvariantCulture,
                $"{d.Width:0.#} mm wide, {d.Height:0.#} mm tall, {d.OpeningDiameter:0.#} mm opening\nCore {d.CoreWidth:0.#} mm wide, lid {d.LidDiameter:0.#} mm\n{d.MoldVolumeCm3:0} cm3 of plastic if printed solid");
        }
    }

    /// <summary>How to get it out of the clay, in order.</summary>
    public string Steps
    {
        get
        {
            ReleasePlan r = Mold.Release;
            return string.Create(CultureInfo.InvariantCulture, $"""
                1. Unscrew the nut. Turn the lid against its arrows, and lift it off.
                2. Pull the core straight up.
                3. Slide each of the 4 keys {r.KeySlide:0} mm to the middle, and lift it out.
                4. Move each of the 4 sides {r.SideIn:0} mm in and {r.SideAcross:0} mm across, toward where its key was, and lift it out.
                The tightest piece clears the clay by {r.Room:0.#} mm.
                """).ReplaceLineEndings("\n");
        }
    }

    /// <summary>The parts too big for the printer, or null. They can lie either way round.</summary>
    public string? TooBig(PrinterBed bed)
    {
        List<string> big = [];
        foreach (MoldPart part in Mold.Parts)
        {
            double[] size = [.. Enumerable.Range(0, 3).Select(axis => (double)Extent(part.Mesh.Positions, axis))];
            bool fits = size[2] <= bed.Height && (size[0] <= bed.Width && size[1] <= bed.Depth || size[1] <= bed.Width && size[0] <= bed.Depth);
            if (!fits)
                big.Add(string.Create(CultureInfo.InvariantCulture, $"{part.Name} ({size[0]:0} x {size[1]:0} x {size[2]:0} mm)"));
        }
        return big.Count == 0 ? null
            : string.Create(CultureInfo.InvariantCulture, $"Too big for your printer's {bed.Width:0} x {bed.Depth:0} x {bed.Height:0} mm: {string.Join(", ", big)}.");
    }

    /// <summary>Saves every file into a new folder in this one, and returns it. Nothing there is ever replaced.</summary>
    public string Save(string parent)
    {
        if (!Passed)
            throw new InvalidOperationException("A mold that failed a check isn't saved.");
        string folder = Path.Combine(parent, Name + " mold");
        for (int n = 2; Path.Exists(folder); n++)
            folder = Path.Combine(parent, $"{Name} mold {n}");
        MeshFiles.SaveAll(folder, Mold, Checks);
        return folder;
    }

    /// <summary>Puts the two fit test pieces on the list of prints, then the mold with how to take it out as its notes.</summary>
    public async Task<(IReadOnlyList<PrintItem> Added, string? Problem)> AddToAsync(PrintList prints, CancellationToken cancellationToken = default)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "Modelr", "mold-" + Guid.NewGuid().ToString("N"));
        try
        {
            string folder = Save(scratch);
            List<string> files = [];
            foreach ((string file, string name) in new[]
            {
                ("fit-test-rail.stl", "fit test, rail.stl"), ("fit-test-slot.stl", "fit test, slot.stl"), ("all-parts.3mf", "all parts.3mf"),
            })
            {
                string named = Path.Combine(folder, $"{Name} mold, {name}");
                File.Move(Path.Combine(folder, file), named);
                files.Add(named);
            }
            (IReadOnlyList<PrintItem> added, string? problem) = await prints.AddAsync(files, cancellationToken).ConfigureAwait(false);
            foreach (PrintItem item in added)
            {
                string notes = item.File.EndsWith(".3mf", StringComparison.Ordinal)
                    ? "Print the fit test first. All 11 pieces are in here: let Bambu Studio arrange them, over more than one plate if it must.\n\n" + Steps
                    : "Print both fit test pieces. One should slide into the other by hand. If it doesn't, change the rail gap under Advanced and make the mold again.";
                problem ??= prints.Edit(item.Id, i => i with { Notes = notes });
            }
            return (added, problem);
        }
        finally
        {
            try
            {
                if (Directory.Exists(scratch))
                    Directory.Delete(scratch, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Only a spare copy in the temporary folder, which Windows clears.
            }
        }
    }

    private static float Extent(float[] positions, int axis)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = axis; i < positions.Length; i += 3)
            (low, high) = (Math.Min(low, positions[i]), Math.Max(high, positions[i]));
        return high - low;
    }
}
