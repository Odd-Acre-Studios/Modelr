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
