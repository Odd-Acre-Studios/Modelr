using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Media;
using Modelr.App.ViewModels.Lab;
using Modelr.Client.Lab;

namespace Modelr.App.Views.Lab;

/// <summary>Whether a number went up or down.</summary>
public static class LabWay
{
    public static readonly FuncValueConverter<int, bool> More = new(way => way > 0);
    public static readonly FuncValueConverter<int, bool> Less = new(way => way < 0);
}

internal static class LabInk
{
    public static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#ECEAE6"));
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#A3A19C"));
    public static readonly IBrush Line = new SolidColorBrush(Color.Parse("#2A2C31"));
    public static readonly IBrush Off = new SolidColorBrush(Color.Parse("#3A3C42"));
    public static readonly IBrush Panel = new SolidColorBrush(Color.Parse("#1A1B1F"));
    public static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#111214"));

    public static FormattedText Text(string text, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    public static void Centered(DrawingContext context, FormattedText text, Point at) => context.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
}

/// <summary>
/// A game's talents where the game has them. Full ones are filled, those that can take a point have their color around them.
/// </summary>
public sealed class LabTree : Control
{
    public static readonly StyledProperty<IReadOnlyList<LabTalentView>> TalentsProperty =
        AvaloniaProperty.Register<LabTree, IReadOnlyList<LabTalentView>>(nameof(Talents), []);

    private string? _pointed;

    static LabTree() => AffectsRender<LabTree>(TalentsProperty);

    public event Action<string>? Learn;

    public event Action<string>? Unlearn;

    /// <summary>The talent under the pointer, or null.</summary>
    public event Action<string?>? Pointed;

    public IReadOnlyList<LabTalentView> Talents
    {
        get => GetValue(TalentsProperty);
        set => SetValue(TalentsProperty, value);
    }

    /// <summary>Where a talent is drawn, and how big.</summary>
    public (Point At, double Radius) Place(LabTalentView talent)
    {
        double left = Talents.Min(t => t.Kind.X), right = Talents.Max(t => t.Kind.X), low = Talents.Min(t => t.Kind.Y), high = Talents.Max(t => t.Kind.Y);
        const double around = 0.9;
        double scale = Math.Min(Bounds.Width / (right - left + around), Bounds.Height / (high - low + around));
        return (new Point(Bounds.Width / 2 + (talent.Kind.X - (left + right) / 2) * scale, Bounds.Height / 2 + (talent.Kind.Y - (low + high) / 2) * scale),
            Math.Clamp(scale * (talent.Kind.Major ? 0.34 : 0.26), 6, 26));
    }

    public override void Render(DrawingContext context)
    {
        // Something to click on everywhere, or the pointer would fall through between the talents.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Talents.Count == 0)
            return;
        Dictionary<string, LabTalentView> byName = Talents.ToDictionary(t => t.Kind.Name);
        var full = new Pen(new SolidColorBrush(Color.Parse("#8DB2FF")), 2);
        var empty = new Pen(LabInk.Off, 1.5);
        foreach (LabTalentView talent in Talents)
        {
            foreach (LabTalentView other in talent.Kind.Links.Concat(talent.Kind.Needs).Select(byName.GetValueOrDefault).OfType<LabTalentView>())
                context.DrawLine(talent.IsFull && other.IsFull ? full : empty, Place(talent).At, Place(other).At);
        }
        foreach (LabTalentView talent in Talents)
            Draw(context, talent);
    }

    private void Draw(DrawingContext context, LabTalentView talent)
    {
        (Point at, double radius) = Place(talent);
        IBrush color = Color.TryParse(talent.Kind.Color, out Color own) ? new SolidColorBrush(own) : LabInk.Muted;
        bool on = talent.Points > 0;
        context.DrawEllipse(LabInk.Panel, null, at, radius, radius);
        if (on)
        {
            using (context.PushOpacity(talent.IsFull ? 1 : 0.45))
                context.DrawEllipse(color, null, at, radius, radius);
        }
        var ring = new Pen(talent.Kind.Name == _pointed ? LabInk.Ink : on || talent.CanLearn ? color : LabInk.Off, talent.Kind.Name == _pointed ? 3 : 2);
        context.DrawEllipse(null, ring, at, radius, radius);
        LabInk.Centered(context, LabInk.Text($"{talent.Points}/{talent.Kind.Most}", Math.Clamp(radius * 0.8, 8, 13), talent.IsFull ? LabInk.Dark : LabInk.Ink), at);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Point(At(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Point(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (At(e.GetPosition(this)) is not { } talent)
            return;
        PointerPointProperties button = e.GetCurrentPoint(this).Properties;
        if (button.IsLeftButtonPressed)
            Learn?.Invoke(talent);
        else if (button.IsRightButtonPressed)
            Unlearn?.Invoke(talent);
        Pointed?.Invoke(talent);
        e.Handled = true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TalentsProperty && _pointed is not null)
            Pointed?.Invoke(_pointed); // its points may be others now
    }

    private void Point(string? talent)
    {
        if (talent == _pointed)
            return;
        _pointed = talent;
        Cursor = talent is null ? null : new Cursor(StandardCursorType.Hand);
        Pointed?.Invoke(talent);
        InvalidateVisual();
    }

    private string? At(Point point) => Talents.Where(t => Place(t) is var (at, radius) && Math.Pow(point.X - at.X, 2) + Math.Pow(point.Y - at.Y, 2) <= radius * radius)
        .Select(t => t.Kind.Name).FirstOrDefault();
}

/// <summary>How much was won, and from where to where it could really be.</summary>
public sealed class LabBar : Control
{
    public static readonly StyledProperty<double> RateProperty = AvaloniaProperty.Register<LabBar, double>(nameof(Rate));
    public static readonly StyledProperty<double> LowProperty = AvaloniaProperty.Register<LabBar, double>(nameof(Low));
    public static readonly StyledProperty<double> HighProperty = AvaloniaProperty.Register<LabBar, double>(nameof(High));
    public static readonly StyledProperty<bool> IsFirstProperty = AvaloniaProperty.Register<LabBar, bool>(nameof(IsFirst));

    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#338CED"));
    private static readonly IBrush First = new SolidColorBrush(Color.Parse("#7A7A7A"));

    static LabBar() => AffectsRender<LabBar>(RateProperty, LowProperty, HighProperty, IsFirstProperty);

    /// <summary>From 0 to 1, as the others.</summary>
    public double Rate
    {
        get => GetValue(RateProperty);
        set => SetValue(RateProperty, value);
    }

    public double Low
    {
        get => GetValue(LowProperty);
        set => SetValue(LowProperty, value);
    }

    public double High
    {
        get => GetValue(HighProperty);
        set => SetValue(HighProperty, value);
    }

    /// <summary>What the others are measured against is gray.</summary>
    public bool IsFirst
    {
        get => GetValue(IsFirstProperty);
        set => SetValue(IsFirstProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        double width = Math.Max(2, Bounds.Width), middle = Bounds.Height / 2;
        context.DrawRectangle(LabInk.Line, null, new RoundedRect(new Rect(0, 0, width, Bounds.Height), 4));
        if (Rate > 0)
            context.DrawRectangle(IsFirst ? First : Fill, null, new RoundedRect(new Rect(0, 0, width * Rate, Bounds.Height), 0, 4, 4, 0));
        var pen = new Pen(LabInk.Ink, 1.5);
        context.DrawLine(pen, new Point(width * Low, middle), new Point(width * High, middle));
        foreach (double end in new[] { Low, High })
            context.DrawLine(pen, new Point(Math.Clamp(width * end, 1, width - 1), middle - 3), new Point(Math.Clamp(width * end, 1, width - 1), middle + 3));
    }
}

/// <summary>What was won at each step, a line for each level, with how far off it can be around it.</summary>
public sealed class LabChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<LabLine>> LinesProperty = AvaloniaProperty.Register<LabChart, IReadOnlyList<LabLine>>(nameof(Lines), []);

    private const double Left = 46, Top = 10, Bottom = 28, Legend = 26;

    // Checked for color-blind readers on this background, in this order.
    private static readonly Color[] Colors = [Color.Parse("#338CED"), Color.Parse("#E76624"), Color.Parse("#00A888"), Color.Parse("#D28E05")];

    private double? _pointer;

    static LabChart() => AffectsRender<LabChart>(LinesProperty);

    public IReadOnlyList<LabLine> Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    private double PlotWidth => Math.Max(1, Bounds.Width - Left - 24);

    private double PlotHeight => Math.Max(1, Bounds.Height - Top - Bottom - Legend);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        LabPoint[] steps = Steps();
        if (steps.Length == 0)
            return;
        double first = steps[0].X, last = steps[^1].X;
        double X(double value) => Left + (last > first ? (value - first) / (last - first) : 0.5) * PlotWidth;
        double Y(double rate) => Top + Legend + (1 - rate) * PlotHeight;
        foreach (double rate in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            context.DrawLine(new Pen(LabInk.Line), new Point(Left, Y(rate)), new Point(Left + PlotWidth, Y(rate)));
            FormattedText text = LabInk.Text(LabScore.Percent(rate), 12, LabInk.Muted);
            context.DrawText(text, new Point(Left - 8 - text.Width, Y(rate) - text.Height / 2));
        }
        foreach (LabPoint step in steps)
            LabInk.Centered(context, LabInk.Text(step.Name, 12, LabInk.Muted), new Point(X(step.X), Bounds.Height - Bottom / 2));
        LabPoint? near = _pointer is { } pointer ? steps.MinBy(s => Math.Abs(X(s.X) - pointer)) : null;
        if (near is not null)
            context.DrawLine(new Pen(LabInk.Off, 1), new Point(X(near.X), Y(1)), new Point(X(near.X), Y(0)));
        double legend = Left;
        foreach ((int i, LabLine line) in Lines.Index())
        {
            var brush = new SolidColorBrush(Colors[i % Colors.Length]);
            Band(context, line, brush, X, Y);
            for (int p = 1; p < line.Points.Count; p++)
                context.DrawLine(new Pen(brush, 2), new Point(X(line.Points[p - 1].X), Y(line.Points[p - 1].Rate)), new Point(X(line.Points[p].X), Y(line.Points[p].Rate)));
            foreach (LabPoint point in line.Points)
                context.DrawEllipse(brush, new Pen(LabInk.Panel, 2), new Point(X(point.X), Y(point.Rate)), point.X == near?.X ? 6 : 5, point.X == near?.X ? 6 : 5);
            // Under the pointer, the legend also says the numbers.
            string at = line.Points.FirstOrDefault(p => p.X == near?.X) is { } here
                ? $": {LabScore.Percent(here.Rate)} ({LabScore.Percent(here.Low)} to {LabScore.Percent(here.High)})" : "";
            FormattedText name = LabInk.Text(line.Name + at, 12, LabInk.Ink);
            context.DrawEllipse(brush, null, new Point(legend + 5, Top + 6), 5, 5);
            context.DrawText(name, new Point(legend + 16, Top + 6 - name.Height / 2));
            legend += name.Width + 34;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    /// <summary>Every step that has a result at any level.</summary>
    private LabPoint[] Steps() => [.. Lines.SelectMany(l => l.Points).DistinctBy(p => p.X).OrderBy(p => p.X)];

    private static void Band(DrawingContext context, LabLine line, IBrush brush, Func<double, double> x, Func<double, double> y)
    {
        if (line.Points.Count < 2)
            return;
        var band = new StreamGeometry();
        using (StreamGeometryContext path = band.Open())
        {
            path.BeginFigure(new Point(x(line.Points[0].X), y(line.Points[0].High)), true);
            foreach (LabPoint point in line.Points.Skip(1))
                path.LineTo(new Point(x(point.X), y(point.High)));
            foreach (LabPoint point in line.Points.Reverse())
                path.LineTo(new Point(x(point.X), y(point.Low)));
            path.EndFigure(true);
        }
        using (context.PushOpacity(0.14))
            context.DrawGeometry(brush, null, band);
    }
}
