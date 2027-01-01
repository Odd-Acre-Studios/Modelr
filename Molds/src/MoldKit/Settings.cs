namespace MoldKit;

/// <summary>Raised when a mold can't be made for this shape or these settings. The message is written for the person using the app.</summary>
public sealed class MoldDesignException(string message) : Exception(message);

/// <summary>Everything the person can change. All lengths are millimeters. The defaults suit a 0.4 mm nozzle and PLA.</summary>
public sealed record MoldSettings
{
    /// <summary>Makes the mold bigger so the fired piece comes out at the size given. 12 means 12%. 0 means the shape is already mold size.</summary>
    public double ClayShrinkagePercent { get; init; }
    /// <summary>Half the width of the square core. Null picks the smallest that lets every piece out.</summary>
    public double? CoreHalfWidth { get; init; }
    /// <summary>Gap all round each rail inside its slot, side to side.</summary>
    public double RailSideGap { get; init; } = 0.25;
    /// <summary>Gap between the core and the segments. This is what keeps the outside true, so keep it small.</summary>
    public double CoreFaceGap { get; init; } = 0.12;
    /// <summary>Gap between neighboring segments where a key meets a side.</summary>
    public double SeamGap { get; init; } = 0.25;
    /// <summary>Extra gap between the nut and the thread, measured outward.</summary>
    public double ThreadGap { get; init; } = 0.32;
    /// <summary>Room to aim for between a piece and the clay opening when it comes out.</summary>
    public double ReleaseMargin { get; init; } = 4.0;
    /// <summary>Least room to accept if no core gives the full <see cref="ReleaseMargin"/>.</summary>
    public double LeastReleaseMargin { get; init; } = 2.0;
    /// <summary>Straightens rounding over this height at the top and bottom, so the lid and the bed meet a clean edge. 0 keeps it.</summary>
    public double SquareEnds { get; init; } = 1.5;
    /// <summary>Trims the mating faces on the first 0.4 mm, where the first layer squashes out.</summary>
    public double FirstLayerRelief { get; init; } = 0.35;
    /// <summary>Facets around the outside.</summary>
    public int RoundSegments { get; init; } = 360;

    internal void Validate()
    {
        static void In(string name, double v, double lo, double hi)
        {
            if (!(v >= lo && v <= hi)) throw new MoldDesignException($"{name} should be between {lo} and {hi}.");
        }
        In("Clay shrinkage", ClayShrinkagePercent, 0, 30);
        if (CoreHalfWidth is { } a) In("The core's width", 2 * a, 2 * Mechanism.MinCoreHalf, 400);
        In("Rail side gap", RailSideGap, 0.05, 0.8);
        In("Core face gap", CoreFaceGap, 0.02, 0.5);
        In("Seam gap", SeamGap, 0.05, 1);
        In("Thread gap", ThreadGap, 0.1, 0.5);
        In("Release margin", ReleaseMargin, 1, 30);
        In("Least release margin", LeastReleaseMargin, 0.5, ReleaseMargin);
        In("Square ends", SquareEnds, 0, 5);
        In("First layer relief", FirstLayerRelief, 0, 0.6);
        In("Round segments", RoundSegments, 64, 1440);
    }
}
