using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Modelr.Core.AppUpdates;
using Modelr.Core.Connection;
using Modelr.Core.Health;

namespace Modelr.App.Views;

/// <summary>The color for a meaning. The meaning itself is decided in Core.</summary>
public sealed class ToneBrush : IValueConverter
{
    public static readonly ToneBrush Instance = new();

    private static readonly IBrush Good = new SolidColorBrush(Color.Parse("#5BB974"));
    private static readonly IBrush Warm = new SolidColorBrush(Color.Parse("#E8B339"));
    private static readonly IBrush Bad = new SolidColorBrush(Color.Parse("#F2684F"));
    private static readonly IBrush Off = new SolidColorBrush(Color.Parse("#7A7A7A"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        GaugeTone.Normal or LinkStatus.Connected => Good,
        GaugeTone.Warm or LinkStatus.Connecting => Warm,
        GaugeTone.Bad or LinkStatus.Waiting => Bad,
        _ => Off,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public static class BannerTone
{
    public static readonly FuncValueConverter<UpdateBanner?, bool> Info = new(b => b?.Tone == UpdateBannerTone.Info);
    public static readonly FuncValueConverter<UpdateBanner?, bool> Ready = new(b => b?.Tone == UpdateBannerTone.Ready);
    public static readonly FuncValueConverter<UpdateBanner?, bool> Warn = new(b => b?.Tone == UpdateBannerTone.Warn);
}

/// <summary>
/// Each module's own color, so its results and jobs can be told apart at a glance. One it doesn't know is gray: a new
/// module needs nothing here to work.
/// </summary>
public sealed class ModuleTint : IValueConverter
{
    public static readonly ModuleTint Instance = new();

    public static readonly FuncValueConverter<bool, IBrush?> Attention = new(on => on ? Notice : Quiet);

    private static readonly IBrush Notice = new SolidColorBrush(Color.Parse("#8DB2FF"));
    private static readonly IBrush Quiet = new SolidColorBrush(Color.Parse("#A3A19C"));

    private static readonly Dictionary<string, IBrush> Tints = new()
    {
        ["image"] = new SolidColorBrush(Color.Parse("#FF8A6B")),
        ["sound"] = new SolidColorBrush(Color.Parse("#4FD1C5")),
        ["model"] = new SolidColorBrush(Color.Parse("#A78BFA")),
        ["game-ready"] = new SolidColorBrush(Color.Parse("#B7E36B")),
        ["blender"] = new SolidColorBrush(Color.Parse("#FF9F43")),
        ["video"] = new SolidColorBrush(Color.Parse("#F2B84B")),
        ["playtest"] = new SolidColorBrush(Color.Parse("#F472B6")),
        ["voice"] = new SolidColorBrush(Color.Parse("#7CC4F8")),
        ["voice-design"] = new SolidColorBrush(Color.Parse("#E5A3F5")),
    };

    private static readonly IBrush Other = new SolidColorBrush(Color.Parse("#8E8C88"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string id && Tints.TryGetValue(id, out IBrush? tint) ? tint : Other;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
