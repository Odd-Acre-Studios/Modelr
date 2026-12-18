using Avalonia;
using Avalonia.Controls;
using Modelr.App.Services;
using Modelr.Core.Settings;

namespace Modelr.App.Views;

/// <summary>The window. It comes back where it was, if that is still on a monitor.</summary>
public sealed partial class MainWindow : Window
{
    private readonly AppHost? _host;
    private WindowPlacement? _lastNormal;

    // For the designer.
    public MainWindow() => InitializeComponent();

    /// <summary>A tool picked in the rail opens it on Make.</summary>
    private void ToolTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel model)
            model.SelectedTab = ViewModels.MainWindowViewModel.MakeTab;
    }

    public MainWindow(AppHost host) : this()
    {
        _host = host;
        Opened += (_, _) => Place();
        PositionChanged += (_, _) => NoteNormal();
        SizeChanged += (_, _) => NoteNormal();
        // Always: the window comes back where it was, at the size it was (Matt, 2026-12-17: not optional).
        Closing += (_, _) => host.Change(s => s with { Window = Placement() });
    }

    private List<ScreenArea> Areas() => [.. Screens.All.Select(s =>
        new ScreenArea(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling, s.IsPrimary))];

    private void Place()
    {
        if (WindowPlacementRules.Restore(_host!.Settings.Window, Areas(), MinWidth, MinHeight) is not { } place)
            return;
        Position = new PixelPoint(place.X, place.Y);
        (Width, Height) = (place.Width, place.Height);
        _lastNormal = place with { Maximized = false };
        if (place.Maximized)
            WindowState = WindowState.Maximized;
    }

    private void NoteNormal()
    {
        if (WindowState == WindowState.Normal && IsVisible)
            _lastNormal = new WindowPlacement(Position.X, Position.Y, ClientSize.Width, ClientSize.Height);
    }

    private WindowPlacement? Placement() => WindowState == WindowState.Maximized
        ? WindowPlacementRules.Maximized(_lastNormal, Position.X, Position.Y, Areas(), MinWidth, MinHeight)
        : _lastNormal;
}
