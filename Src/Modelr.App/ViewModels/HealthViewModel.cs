using CommunityToolkit.Mvvm.ComponentModel;
using Modelr.Core.Health;

namespace Modelr.App.ViewModels;

/// <summary>One gauge and its last few minutes.</summary>
public sealed partial class GaugeViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial bool HasBar { get; private set; }

    [ObservableProperty]
    public partial GaugeTone Tone { get; private set; }

    /// <summary>How full it was at each reading, oldest first; null where it couldn't be read.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<double?> History { get; private set; } = [];

    public void Show(Gauge gauge, IReadOnlyList<double?> history)
    {
        Text = gauge.Text;
        Percent = gauge.Percent ?? 0;
        HasBar = gauge.Percent is not null;
        Tone = gauge.Tone;
        History = history;
    }
}

/// <summary>The Mac's gauges, live.</summary>
public sealed partial class HealthViewModel : ObservableObject
{
    private static readonly TimeSpan Shown = TimeSpan.FromMinutes(10);

    private readonly List<HealthReading> _readings = [];
    private int _heatLimit = 2;

    public HealthViewModel() =>
        Gauges = [.. Gauge.From(new HealthReading(default), _heatLimit).Select(g => new GaugeViewModel(g.Name))];

    public IReadOnlyList<GaugeViewModel> Gauges { get; }

    /// <summary>The few that say most, for the rail.</summary>
    public IReadOnlyList<GaugeViewModel> Brief => [.. Gauges.Where(g => g.Name is "Heat" or "Graphics" or "Memory")];

    /// <summary>Whether the gauges are live. Old readings must never pass for new ones.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; private set; }

    private bool _connected;

    public void ShowConnected(bool connected)
    {
        _connected = connected;
        IsLive = connected && _readings.Count > 0;
        if (!connected)
            _readings.Clear();
    }

    public void Start(IEnumerable<HealthReading> readings, int heatLimit)
    {
        _heatLimit = heatLimit;
        // Some may have arrived live while these were being asked for.
        _readings.InsertRange(0, readings.Where(r => _readings.Count == 0 || r.TimeUtc < _readings[0].TimeUtc).ToList());
        Show();
    }

    public void Add(IReadOnlyList<HealthReading> readings)
    {
        if (readings.Count == 0)
            return;
        _readings.AddRange(readings);
        Show();
    }

    private void Show()
    {
        if (_readings.Count == 0)
            return;
        HealthReading latest = _readings[^1];
        _readings.RemoveAll(r => latest.TimeUtc - r.TimeUtc > Shown);
        List<IReadOnlyList<Gauge>> all = [.. _readings.Select(r => Gauge.From(r, _heatLimit))];
        for (int i = 0; i < Gauges.Count; i++)
            Gauges[i].Show(all[^1][i], [.. all.Select(g => g[i].Percent)]);
        IsLive = _connected;
    }
}
