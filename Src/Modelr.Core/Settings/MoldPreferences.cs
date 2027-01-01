namespace Modelr.Core.Settings;

/// <summary>The most one print can measure, in millimeters. Starts as what one nozzle of a Bambu Lab H2D reaches.</summary>
public sealed record PrinterBed(double Width = 325, double Depth = 320, double Height = 320);

/// <summary>What was last chosen for a mold that goes with the clay and the printer, not the pot. A gap that is null is the usual one.</summary>
public sealed record MoldPreferences
{
    public double ShrinkagePercent { get; init; }

    public double? RailGap { get; init; }

    public double? CoreGap { get; init; }

    public double? SeamGap { get; init; }

    public double? ThreadGap { get; init; }

    public PrinterBed Bed { get; init; } = new();
}
