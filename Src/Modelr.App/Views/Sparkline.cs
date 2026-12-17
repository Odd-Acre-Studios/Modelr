using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modelr.App.Views;

/// <summary>A small line of the last few minutes, from 0 to 100, with the newest on the right. Gaps stay gaps.</summary>
public sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double?>> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double?>>(nameof(Values), []);

    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty);

    public IReadOnlyList<double?> Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse("#1B1B1B")), new Rect(Bounds.Size));
        if (Values.Count < 2 || Stroke is null)
            return;
        double step = Bounds.Width / (Values.Count - 1);
        double height = Bounds.Height - 2;
        var line = new StreamGeometry();
        using (StreamGeometryContext path = line.Open())
        {
            bool drawing = false;
            for (int i = 0; i < Values.Count; i++)
            {
                if (Values[i] is not { } value)
                {
                    if (drawing)
                        path.EndFigure(false);
                    drawing = false;
                    continue;
                }
                var point = new Point(i * step, 1 + height * (1 - Math.Clamp(value, 0, 100) / 100));
                if (drawing)
                    path.LineTo(point);
                else
                    path.BeginFigure(point, false);
                drawing = true;
            }
            if (drawing)
                path.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Stroke, 1.5), line);
    }
}
