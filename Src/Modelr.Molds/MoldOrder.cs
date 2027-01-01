using System.Globalization;
using MoldKit;

namespace Modelr.Molds;

/// <summary>A mold to make. The outline is worked out when it is asked for, since a big model takes a moment.</summary>
public sealed record MoldOrder(string Name, Func<Profile> Outline, MoldSettings Settings)
{
    public static MoldOrder Ball(double width, double height, MoldSettings settings) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Ball {width:0.#}x{height:0.#}"), () => Profile.CutSphere(width, height), settings);

    public static MoldOrder From(ShapeFile file, LengthUnit unit, MoldSettings settings) => new(file.Name, () => file.Outline(unit), settings);

    /// <summary>How big the mold and the pot will be: the mold is made bigger by what the clay shrinks.</summary>
    public static string Sizes(Profile outline, double shrinkagePercent)
    {
        string Size(double scale) => string.Create(CultureInfo.InvariantCulture, $"{2 * outline.MaxRadius * scale:0.#} mm wide and {outline.Height * scale:0.#} mm tall");
        return shrinkagePercent > 0
            ? $"The mold will be {Size(1 / (1 - shrinkagePercent / 100))}. Once fired, the inside of the pot will be {Size(1)}."
            : $"The mold will be {Size(1)}. The fired pot will be smaller, by what your clay shrinks.";
    }

    /// <summary>Makes it and checks it. Takes some seconds: not for the window's own thread.</summary>
    /// <exception cref="MoldDesignException">It can't be made. The message is for the person.</exception>
    public MadeMold Make(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        MoldResult mold = MoldBuilder.Build(Outline(), Settings, progress, cancellationToken);
        progress?.Report("Checking that it goes together and comes apart");
        return new MadeMold(Name, mold, MoldChecker.Check(mold, cancellationToken));
    }
}
