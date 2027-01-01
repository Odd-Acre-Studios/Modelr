using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Modelr.App.Services;
using Modelr.Core.Settings;

namespace Modelr.App.Views;

/// <summary>The window. It comes back where it was, if that is still on a monitor.</summary>
public sealed partial class MainWindow : Window
{
    private readonly AppHost? _host;

    /// <summary>
    /// Runs once nothing has changed for a moment. While Windows maximizes a window, its new size can be told before its new state,
    /// and looked at right then it would be taken for the normal size.
    /// </summary>
    private readonly DispatcherTimer _settled = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private WindowPlacement? _lastNormal;

    /// <summary>Before it was minimized, if it is now.</summary>
    private bool _maximized;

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
        // Before it shows: a size set later isn't what Windows goes back to from maximized.
        Place();
        PositionChanged += (_, _) => Moved();
        SizeChanged += (_, _) => Moved();
        _settled.Tick += (_, _) => Save();
        // Always: the window comes back where it was, at the size it was (Matt, 2026-12-17: not optional). Saved as it changes, not only
        // here, as an update ends the app without closing its window.
        Closing += (_, _) =>
        {
            Save();
            (DataContext as ViewModels.MainWindowViewModel)?.Prints.SaveEdits();
        };
        Closed += (_, _) => _settled.Stop();
    }

    private List<ScreenArea> Areas() => [.. Screens.All.Select(s =>
        new ScreenArea(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Scaling, s.IsPrimary))];

    private void Place()
    {
        if (WindowPlacementRules.Restore(_host!.Settings.Window, Areas(), MinWidth, MinHeight) is not { } place)
            return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(place.X, place.Y);
        (Width, Height) = (place.Width, place.Height);
        _lastNormal = place with { Maximized = false };
        _maximized = place.Maximized;
        if (place.Maximized)
            WindowState = WindowState.Maximized;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
            Moved();
    }

    private void Moved()
    {
        if (_host is null || !IsVisible)
            return;
        _settled.Stop();
        _settled.Start();
    }

    private void Save()
    {
        _settled.Stop();
        if (WindowState == WindowState.Normal && IsVisible)
            _lastNormal = new WindowPlacement(Position.X, Position.Y, ClientSize.Width, ClientSize.Height);
        if (WindowState != WindowState.Minimized)
            _maximized = WindowState == WindowState.Maximized;
        WindowPlacement? now = !_maximized ? _lastNormal
            : WindowState == WindowState.Minimized ? _lastNormal is null ? null : _lastNormal with { Maximized = true } // its position says nothing now
            : WindowPlacementRules.Maximized(_lastNormal, Position.X, Position.Y, Areas(), MinWidth, MinHeight);
        if (now is not null && now != _host!.Settings.Window)
            _host.Change(s => s with { Window = now });
    }
}
