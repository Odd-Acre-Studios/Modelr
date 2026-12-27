using Modelr.Core.Api;
using Modelr.Core.Health;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Modelr.Cli;

/// <summary>
/// A report's lines, drawn: a name, a bar if it has one, and the text. The same letters whether or not there is color, so a script
/// reads what a person does.
/// </summary>
internal static class Report
{
    private const int NameWidth = 10;
    private const int BarWidth = 30;

    /// <summary>Not gray: some terminal colors make gray the same as the background.</summary>
    private static readonly Style Faint = new(decoration: Decoration.Dim);

    public static IRenderable Draw(IReadOnlyList<ReportLine> lines) => Draw(lines, Math.Max(NameWidth, lines.Select(l => l.Name.Length + 1).DefaultIfEmpty().Max()));

    private static Rows Draw(IReadOnlyList<ReportLine> lines, int nameWidth) => new(lines.Select(line => Line(line, nameWidth)));

    private static Paragraph Line(ReportLine line, int nameWidth)
    {
        var drawn = new Paragraph();
        drawn.Append(line.Name.PadRight(nameWidth), Faint);
        Style tone = line.Tone switch
        {
            GaugeTone.Bad => new Style(Color.Red, decoration: Decoration.Bold),
            GaugeTone.Warm => new Style(Color.Yellow),
            GaugeTone.Unknown => Faint,
            _ => Style.Plain,
        };
        if (line.Percent is { } percent)
        {
            int full = (int)Math.Round(Math.Clamp(percent, 0, 100) * BarWidth / 100);
            drawn.Append("[", Faint);
            drawn.Append(new string('#', full), line.Tone == GaugeTone.Normal ? new Style(Color.Green) : tone);
            drawn.Append(new string('.', BarWidth - full) + "] ", Faint);
        }
        drawn.Append(line.Text, tone);
        return drawn;
    }
}
