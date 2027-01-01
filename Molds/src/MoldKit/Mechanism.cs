namespace MoldKit;

/// <summary>
/// The fixed parts of the mechanism: dovetail rails, mushroom pins, the lid they lock into, and a nut. Designed for Modelr from what a
/// 0.4 mm nozzle prints well, which is why none of it depends on the pot. Lengths are millimeters. "Above top" is measured from
/// the top face of the core and the segments.
/// </summary>
/// <remarks>
/// What the sizes come from: a wall that carries load is at least four lines, 1.7 mm. Nothing leans out more than 45 degrees, so nothing
/// needs support. Parts that turn past each other are at least 0.35 mm apart.
/// </remarks>
internal static class Mechanism
{
    /// <summary>Room for two rails on each face of the core with solid plastic between them, and for the stud on top.</summary>
    public const double MinCoreHalf = 21;

    // Dovetail rails on the core. The neck is as wide as ten lines, so that it bends rather than snaps. Flared by 32 degrees: steep enough to
    // hold the segment close, shallow enough to print without support.
    public const double RailNeckHalf = 2.2, RailHeadHalf = 4.8, RailOut = 4.2;
    public const double RailStart = 1.5;                    // clear of the first layers, which squash out
    public const double LeadIn = 0.4, LeadInHeight = 1.6;   // the slot is wider where it first meets the rail
    public const double SlotWall = 1.7;                     // least plastic outside a slot

    /// <summary>Where the side piece's rail is, as a part of the core's half width. The key's is in the middle of the key.</summary>
    public const double SideRailAt = -0.42;

    // The lid rests on the stud's flange and the pins' feet, and turns under the pins' heads.
    public const double LidSits = 1.2, LidThick = 3.6, LidPastRim = 2.5, LidTurn = 24;
    private const double Turning = 0.35;

    // Mushroom pins. The cone under the head is at 45 degrees, half a millimeter above the lid's own, for the nut to take up.
    public const double PinFoot = 3.4, PinNeck = 2.7, PinHead = 4.4, PinTop = 6.8;
    private const double ConeDeep = 1.1, ConeSlack = 0.5;
    private const double ChannelHalf = PinNeck + Turning, HoleRadius = PinHead + Turning;
    private const double NeckTop = LidSits + LidThick - ConeDeep - ChannelHalf + PinNeck + ConeSlack;

    /// <summary>The key's pin. Halfway between an axis and a diagonal, so that the eight pins are the same either side of every seam.</summary>
    public const double FirstPinAngle = 67.5;

    /// <summary>The pin's head, and two lines of plastic outside it.</summary>
    public const double PinFromRim = PinHead + 0.85;

    // The stud on the core, and its nut. One start, right-handed, with flanks at 45 degrees.
    private const double FlangeRadius = 9.5, CollarRadius = 6.8, CollarTop = 2.8, LidBore = CollarRadius + 0.4;
    private const double StudRoot = 5.0, StudCrest = 6.0, StudThreadFrom = CollarTop + CollarRadius - StudRoot, StudTop = 15.5;
    public const double Pitch = 3.0;
    private const double CrestDegrees = 80, FlankDegrees = (StudCrest - StudRoot) / Pitch * 360;
    private const double NutHeight = 7.0, NutAcrossFlats = 26, NutCorner = 14.2, NutChamfer = 0.6;

    private const double Engraved = 0.5;

    /// <summary>One rail, standing on the plane y = 0 and pointing to +y, centered on x = 0.</summary>
    public static Solid Rail(double top)
    {
        // Rooted a little way into the core. It starts as a 45 degree ramp, so each layer rests on the one before.
        using var full = Dovetail(0, 1, 0, top);
        using var ramp = Solid.Hull([.. from x in new[] { -2 * RailHeadHalf, 2 * RailHeadHalf }
                                        from p in new (double Y, double Z)[] { (-1, RailStart - 1), (RailOut, RailStart + RailOut), (RailOut, top), (-1, top) }
                                        select (x, p.Y, p.Z)]);
        return full & ramp;
    }

    /// <summary>The slot to cut from a segment whose inner face is at y = 0. Runs the full height.</summary>
    /// <remarks>It is as deep as the rail is high: the segment stands off the core, and that is the gap at the rail's tip too.</remarks>
    public static Solid Slot(double height, double side)
    {
        using var main = Dovetail(side, 1, -1, height + 1);
        using var mouth = Dovetail(side + LeadIn, 1, -1, LeadInHeight);
        return main + mouth;
    }

    /// <summary>A mushroom pin at (x, y), sunk slightly into the segment so it joins.</summary>
    public static Solid Pin(double x, double y, double top)
    {
        const double foot = LidSits - 0.05;
        using var pin = Solid.Revolve(
            [(0, -0.5), (PinFoot, -0.5), (PinFoot, foot), (PinNeck, foot), (PinNeck, NeckTop), (PinHead, NeckTop + PinHead - PinNeck), (PinHead, PinTop), (0, PinTop)], 72);
        return pin.Move(x, y, top);
    }

    /// <summary>What the lid drops over in the middle: a flange to rest on, a collar to center it, and a thread.</summary>
    public static Solid Stud(double top)
    {
        using var body = Solid.Revolve(
            [(0, -0.5), (FlangeRadius, -0.5), (FlangeRadius, LidSits), (CollarRadius, LidSits), (CollarRadius, CollarTop), (StudRoot, StudThreadFrom), (StudRoot, StudTop), (0, StudTop)], 96);
        using var thread = Thread(0, 0, StudTop);
        // Cut to start above the collar, and to a cone at the top that leads the nut on.
        using var limit = Solid.Revolve(
            [(0, StudThreadFrom - 0.2), (StudCrest + 1, StudThreadFrom - 0.2), (StudCrest + 1, StudTop - 2), (StudRoot, StudTop - 0.02), (0, StudTop - 0.02)], 96);
        using var cut = thread & limit;
        using var all = body + cut;
        return all.Move(0, 0, top);
    }

    /// <summary>The nut, flat on z = 0. At rest its thread lines up with a stud whose own base is at z = 0.</summary>
    public static Solid Nut(double gap)
    {
        using var hex = Solid.Extrude([.. Enumerable.Range(0, 6).Select(i => Polar(NutAcrossFlats / 2 / Math.Cos(Math.PI / 6), 60 * i))], NutHeight);
        using var round = Solid.Revolve(
            [(0, 0), (NutCorner - NutChamfer, 0), (NutCorner, NutChamfer), (NutCorner, NutHeight - NutChamfer), (NutCorner - NutChamfer, NutHeight), (0, NutHeight)], 96);
        using var blank = hex & round;
        using var thread = Thread(gap, gap / 2 / Pitch * 360, NutHeight + 2);
        using var hole = thread.Move(0, 0, -1).TurnedForMove(-1);
        double wide = StudCrest + gap + 0.3, narrow = StudRoot + gap - 0.3, mouth = wide - narrow;
        using var below = Solid.Cylinder(0, 0, -0.01, mouth, wide, narrow);
        using var above = Solid.Cylinder(0, 0, NutHeight - mouth + 0.01, mouth, narrow, wide);
        using var threaded = blank - hole;
        using var open = threaded - below;
        return open - above;
    }

    /// <summary>After sliding a thread up or down, turn it so it still lines up with the original one.</summary>
    public static Solid TurnedForMove(this Solid s, double dz) => s.TurnZ(dz / Pitch * 360);

    /// <summary>The lid, lying with its underside on z = 0 and turned to the locked position.</summary>
    public static Solid Lid(double pinCircle, double radius)
    {
        const double chamfer = 0.5;
        using var blank = Solid.Revolve([(0, 0), (radius, 0), (radius, LidThick - chamfer), (radius - chamfer, LidThick), (0, LidThick)], 360);
        var cuts = new List<Solid> { Solid.Cylinder(0, 0, -1, LidThick + 2, LidBore, segments: 96), Arrow(90), Arrow(270) };
        for (var i = 0; i < 8; i++)
        {
            var locked = FirstPinAngle + 45 * i;
            var (x, y) = Polar(pinCircle, locked - LidTurn);
            cuts.Add(Solid.Cylinder(x, y, -1, LidThick + 2, HoleRadius));
            cuts.Add(Channel(pinCircle, locked, ChannelHalf, -1));
            // The cone the head sits in, in steps of about a layer. Each is as wide as the cone is at its top, so the head never touches one.
            const int steps = 6;
            for (var s = 1; s <= steps; s++)
                cuts.Add(Channel(pinCircle, locked, ChannelHalf + ConeDeep * s / steps, LidThick - ConeDeep + ConeDeep * (s - 1) / steps));
        }
        using var all = Solid.Union(cuts);
        return blank - all;
    }

    public static (double X, double Y) Polar(double r, double degrees) => (r * Math.Cos(degrees * Math.PI / 180), r * Math.Sin(degrees * Math.PI / 180));

    /// <summary>A dovetail from <paramref name="root"/> below y = 0 to the rail's height, each side moved out by <paramref name="side"/>.</summary>
    private static Solid Dovetail(double side, double root, double z0, double z1)
    {
        double neck = RailNeckHalf + side, head = RailHeadHalf + side;
        using var up = Solid.Extrude([(-neck, -root), (neck, -root), (neck, 0), (head, RailOut), (-head, RailOut), (-neck, 0)], z1 - z0);
        return up.Move(0, 0, z0);
    }

    /// <summary>The curved way from where a pin is locked to the hole it drops through, open above z0.</summary>
    private static Solid Channel(double ring, double locked, double half, double z0)
    {
        const int n = 20;
        double up = LidThick + 1 - z0;
        using var band = Solid.Extrude(
            [.. Enumerable.Range(0, n + 1).Select(i => Polar(ring + half, locked - LidTurn * (n - i) / n)), .. Enumerable.Range(0, n + 1).Select(i => Polar(ring - half, locked - LidTurn * i / n))], up);
        using var way = band.Move(0, 0, z0);
        var (x, y) = Polar(ring, locked);
        using var end = Solid.Cylinder(x, y, z0, up, half);
        return way + end;
    }

    /// <summary>A curved arrow sunk into the lid's top, the way it turns to lock: clockwise, as the nut does, so that tightening the nut can't open it.</summary>
    private static Solid Arrow(double at)
    {
        const double ring = 15, half = 0.6, reach = 30, head = 12;
        const int n = 16;
        double bottom = LidThick - Engraved, up = Engraved + 1;
        using var line = Solid.Extrude(
            [.. Enumerable.Range(0, n + 1).Select(i => Polar(ring + half, at - reach + 2 * reach * i / n)), .. Enumerable.Range(0, n + 1).Select(i => Polar(ring - half, at + reach - 2 * reach * i / n))], up);
        using var point = Solid.Extrude([Polar(ring - 2.4, at - reach), Polar(ring, at - reach - head), Polar(ring + 2.4, at - reach)], up);
        using var both = line + point;
        return both.Move(0, 0, bottom);
    }

    /// <summary>A screw thread: an off-round outline, twisted as it goes up.</summary>
    /// <param name="out">How far to push it outward, for a nut.</param>
    /// <param name="wider">How much wider each side of the crest is, in degrees, for a nut.</param>
    private static Solid Thread(double @out, double wider, double height)
    {
        const int around = 144;
        double flat = CrestDegrees / 2 + wider;
        return Solid.Extrude([.. Enumerable.Range(0, around).Select(i =>
        {
            double degrees = 360.0 * i / around, from = Math.Min(degrees, 360 - degrees);
            return Polar(@out + StudCrest - (StudCrest - StudRoot) * Math.Clamp((from - flat) / FlankDegrees, 0, 1), degrees);
        })], height, (int)Math.Ceiling(height / 0.15), height / Pitch * 360);
    }
}
