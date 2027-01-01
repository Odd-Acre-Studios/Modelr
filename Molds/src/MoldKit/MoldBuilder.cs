namespace MoldKit;

/// <summary>Where one copy of a part sits in the assembled mold: turned about Z, then lifted.</summary>
public sealed record Placement(double TurnDegrees, double Lift);

/// <summary>One printable part. The mesh is in printing position, flat on z = 0.</summary>
/// <param name="Assembled">The same part in assembled coordinates, for a preview. Apply a <see cref="Placement"/> for each copy.</param>
public sealed record MoldPart(string Id, string Name, int Quantity, TriMesh Mesh, TriMesh Assembled, IReadOnlyList<Placement> Placements, double VolumeCm3);

public sealed record MoldDimensions(double Width, double Height, double FootDiameter, double OpeningDiameter, double CoreWidth, double PinCircleDiameter, double LidDiameter, double MoldVolumeCm3, double ShapeVolumeCm3);

public sealed record MoldResult(IReadOnlyList<MoldPart> Parts, MoldDimensions Dimensions, ReleasePlan Release, Profile Shape, MoldSettings Settings);

/// <summary>Turns a round outline into an eleven-piece collapsible mold. No files, no UI, safe to run on a background thread.</summary>
public static class MoldBuilder
{
    public static MoldResult Build(Profile outline, MoldSettings? settings = null, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var s = settings ?? new MoldSettings();
        s.Validate();
        void Step(string what) { cancel.ThrowIfCancellationRequested(); progress?.Report(what); }

        Step("Checking the shape");
        var shape = outline.Scale(1 / (1 - s.ClayShrinkagePercent / 100)).WithSquareEnds(s.SquareEnds);
        double h = shape.Height, opening = shape.TightestAbove(shape.Points.MaxBy(p => p.R).Z), rim = shape.RadiusAt(h);
        if (h < 25) throw new MoldDesignException($"The shape is only {h:0} mm tall. It needs at least 25 mm.");
        if (shape.MaxRadius > 400) throw new MoldDesignException($"The shape is {2 * shape.MaxRadius:0} mm wide, which is too big. If that's wrong, the file's units probably are.");
        var (core, plan) = PickCore(shape, s);

        double face = core + s.CoreFaceGap, seam = s.SeamGap / 2;
        double pins = rim - Mechanism.PinFromRim, lidRadius = rim + Mechanism.LidPastRim;
        double keyRail = (seam + core) / 2, sideRail = Mechanism.SideRailAt * core;

        using var body = Solid.Revolve([(0, 0), .. shape.Points.Select(p => (p.R, p.Z)), (0, h)], s.RoundSegments);

        Step("Making the core");
        var coreSolid = Solid.Box(-core, -core, 0.4, core, core, h);
        void Add(ref Solid a, Solid b) { var n = a + b; a.Dispose(); b.Dispose(); a = n; }
        void Cut(ref Solid a, Solid b) { var n = a - b; a.Dispose(); b.Dispose(); a = n; }
        var inset = s.FirstLayerRelief;
        Add(ref coreSolid, Solid.Box(-core + inset, -core + inset, 0, core - inset, core - inset, 0.5));
        using (var rail = Mechanism.Rail(h))
            for (var k = 0; k < 4; k++)
                foreach (var x in new[] { keyRail, sideRail })
                {
                    using var at = rail.Move(x, core, 0);
                    Add(ref coreSolid, at.TurnZ(-90 * k));
                }
        Add(ref coreSolid, Mechanism.Stud(h));

        Solid Segment(double x0, double x1, double railAt, double pinAngle)
        {
            const double far = 500;
            var seg = Solid.Box(x0, face, 0.4, x1, far, h);
            Add(ref seg, Solid.Box(x0 + inset, face + inset, 0, x1 - inset, far, 0.5));
            using (var slot = Mechanism.Slot(h, s.RailSideGap)) Cut(ref seg, slot.Move(railAt, face, 0));
            var round = seg & body;
            seg.Dispose();
            var (px, py) = Mechanism.Polar(pins, pinAngle);
            Add(ref round, Mechanism.Pin(px, py, h));
            return round;
        }
        Step("Making the key segments");
        using var key = Segment(seam, core, keyRail, Mechanism.FirstPinAngle);
        Step("Making the side segments");
        using var side = Segment(-500, -seam, sideRail, Mechanism.FirstPinAngle + 45);
        Step("Making the lid and nut");
        using var lid = Mechanism.Lid(pins, lidRadius);
        using var nut = Mechanism.Nut(s.ThreadGap);

        Step("Turning them into meshes");
        // The lid prints face down, so the arrows and the countersinks are crisp.
        using var lidPrint = Flip(lid, Mechanism.LidThick);
        var quarter = Enumerable.Range(0, 4).Select(k => new Placement(-90 * k, 0)).ToArray();
        var lidAt = h + Mechanism.LidSits;
        var nutAt = Mechanism.LidSits + Mechanism.LidThick + 0.05;
        MoldPart Part(string id, string name, int n, Solid print, Solid assembled, params Placement[] at) => new(id, name, n, print.ToMesh(), assembled.ToMesh(), at, print.Volume / 1000);
        MoldPart[] parts =
        [
            Part("core", "Core", 1, coreSolid, coreSolid, new Placement(0, 0)),
            Part("key", "Key", 4, key, key, quarter),
            Part("side", "Side", 4, side, side, quarter),
            Part("lid", "Lid", 1, lidPrint, lid, new Placement(0, lidAt)),
            Part("nut", "Nut", 1, nut, nut, new Placement(nutAt / Mechanism.Pitch * 360, h + nutAt)),
        ];
        coreSolid.Dispose();
        var dims = new MoldDimensions(2 * shape.MaxRadius, h, 2 * shape.RadiusAt(0), 2 * opening, 2 * core, 2 * pins, 2 * lidRadius, parts.Sum(p => p.VolumeCm3 * p.Quantity), shape.VolumeMm3 / 1000);
        return new MoldResult(parts, dims, plan, shape, s);
    }

    /// <summary>Two small blocks to print first. One slides into the other exactly as the real parts do.</summary>
    public static IReadOnlyList<MoldPart> BuildFitTest(MoldSettings? settings = null)
    {
        var s = settings ?? new MoldSettings();
        s.Validate();
        const double h = 30;
        using var a = Solid.Box(-10, -8, 0, 10, 0, h);
        using var rail = Mechanism.Rail(h);
        using var railBlock = a + rail;
        using var b = Solid.Box(-10, 0, 0, 10, 10, h);
        using var slot = Mechanism.Slot(h, s.RailSideGap);
        using var slotBlock = b - slot;
        return
        [
            new("fit-test-rail", "Fit test, rail", 1, railBlock.ToMesh(), railBlock.ToMesh(), [new(0, 0)], railBlock.Volume / 1000),
            new("fit-test-slot", "Fit test, slot", 1, slotBlock.ToMesh(), slotBlock.ToMesh(), [new(0, 0)], slotBlock.Volume / 1000),
        ];
    }

    internal static Solid Flip(Solid s, double height)
    {
        using var turned = s.Turn(180, 0, 0);
        return turned.Move(0, 0, height);
    }

    private static (double Core, ReleasePlan Plan) PickCore(Profile shape, MoldSettings s)
    {
        // aim for the full margin, then give ground half a millimeter at a time
        var margins = new List<double>();
        for (var m = s.ReleaseMargin; m > s.LeastReleaseMargin; m -= 0.5) margins.Add(m);
        margins.Add(s.LeastReleaseMargin);

        if (s.CoreHalfWidth is { } chosen)
        {
            if ((WhyNot(shape, chosen, s) ?? PinOffKey(shape, chosen)) is { } problem) throw new MoldDesignException(problem);
            foreach (var m in margins) if (Release.Plan(shape, chosen, m, s) is { } plan) return (chosen, plan);
            throw new MoldDesignException($"With a {2 * chosen:0.#} mm core, the pieces can't all get out through the opening. Try a bigger core, or leave it on automatic.");
        }
        if (WhyNot(shape, Mechanism.MinCoreHalf, s) is { } small) throw new MoldDesignException("The narrowest part of this shape is too small for the mechanism. " + small);
        foreach (var m in margins)
            for (var a = Mechanism.MinCoreHalf; WhyNot(shape, a, s) is null; a += 0.5)
                if (PinOffKey(shape, a) is null && Release.Plan(shape, a, m, s) is { } plan) return (a, plan);
        throw new MoldDesignException($"The pieces would be trapped in the clay with any core that fits. The opening is {2 * shape.TightestAbove(shape.Points.MaxBy(p => p.R).Z):0} mm across and the widest part is {2 * shape.MaxRadius:0} mm. Make the opening wider or the belly narrower.");
    }

    /// <summary>A key is as wide as the core allows, and its pin has to stand on it. A bigger core makes room.</summary>
    private static string? PinOffKey(Profile shape, double a) =>
        Mechanism.Polar(shape.RadiusAt(shape.Height) - Mechanism.PinFromRim, Mechanism.FirstPinAngle).X + Mechanism.PinFoot > a - 0.5
            ? $"With a {2 * a:0.#} mm core, the keys are too narrow for their pins. Try a bigger core, or leave it on automatic." : null;

    /// <summary>Reasons a core is too big to fit this shape.</summary>
    private static string? WhyNot(Profile shape, double a, MoldSettings s)
    {
        double tight = shape.TightestAbove(0), rim = shape.RadiusAt(shape.Height), face = a + s.CoreFaceGap;
        if (a * Math.Sqrt(2) > tight - 3) return $"A {2 * a:0.#} mm core is too wide for the narrowest part, which is {2 * tight:0.#} mm across.";
        var slotOut = face + Mechanism.RailOut + Mechanism.LeadIn + Mechanism.SlotWall;
        var slotCorner = Math.Sqrt(Math.Pow((a + s.SeamGap / 2) / 2 + Mechanism.RailHeadHalf + s.RailSideGap + Mechanism.LeadIn, 2) + slotOut * slotOut);
        if (slotCorner > tight) return $"With a {2 * a:0.#} mm core, the rail slots would break through the outside.";
        var pinIn = (rim - Mechanism.PinFromRim) * Math.Sin(Mechanism.FirstPinAngle * Math.PI / 180) - Mechanism.PinFoot;
        if (pinIn < face + Mechanism.RailOut + 0.8) return $"With a {2 * a:0.#} mm core, there's no space for the pins at the top.";
        return null;
    }
}
