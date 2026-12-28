using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.Client.Lab;

namespace Modelr.App.ViewModels.Lab;

/// <summary>A number that can be typed, and dragged between two ends. Showing a new one doesn't count as a change by the person.</summary>
/// <param name="digits">How many are kept after the point.</param>
/// <param name="change">Told what the person made of it.</param>
public sealed class LabNumberField(int digits, Action<double> change) : ObservableObject
{
    private double _value;
    private string _text = "0";
    private bool _showing;

    public double Least { get; private set; }

    public double Most { get; private set; } = 1;

    public string Text
    {
        get => _text;
        set
        {
            if (_showing || value == _text || value is null)
                return;
            _text = value;
            // Half typed, such as "1.", or out of range: the last good number stays until it is one again.
            IsWrong = !double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double typed) || typed < Least || typed > Most;
            OnPropertyChanged(nameof(IsWrong));
            if (IsWrong || Rounded(typed) == _value)
                return;
            _value = Rounded(typed);
            OnPropertyChanged(nameof(Value));
            change(_value);
        }
    }

    public double Value
    {
        get => _value;
        set
        {
            if (_showing || Rounded(value) == _value)
                return;
            Set(Rounded(value));
            change(_value);
        }
    }

    public bool IsWrong { get; private set; }

    /// <summary>Between which numbers it has to be, to show beside it.</summary>
    public string Ends => $"{Write(Least)} to {Write(Most)}";

    public void Show(double value, double least, double most)
    {
        _showing = true;
        if ((least, most) != (Least, Most))
        {
            (Least, Most) = (least, most);
            OnPropertyChanged(nameof(Least));
            OnPropertyChanged(nameof(Most));
            OnPropertyChanged(nameof(Ends));
        }
        _showing = false;
        if (Rounded(value) != _value || (_text == "0" && _value == 0))
            Set(Rounded(value));
    }

    private void Set(double value)
    {
        (_value, _text, IsWrong) = (value, Write(value), false);
        _showing = true;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsWrong));
        _showing = false;
    }

    private double Rounded(double value) => Math.Round(value, digits);

    private static string Write(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>Something to switch on or off.</summary>
public sealed class LabChip(string id, string text, Action<bool> change) : ObservableObject
{
    private bool _isOn;

    public string Id => id;

    public string Text => text;

    public string Detail { get; init; } = "";

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (value == _isOn)
                return;
            _isOn = value;
            OnPropertyChanged();
            change(value);
            // One of several can't be switched off by itself: it shows what is true.
            OnPropertyChanged();
        }
    }

    public void Show(bool on)
    {
        _isOn = on;
        OnPropertyChanged(nameof(IsOn));
    }
}

/// <summary>One of several, by name. The list only changes when it is really another: a box would forget what was chosen.</summary>
public sealed class LabPick<T>(Action<T> change) : ObservableObject where T : class
{
    private T? _chosen;
    private bool _showing;

    public IReadOnlyList<T> Options { get; private set; } = [];

    public T? Chosen
    {
        get => _chosen;
        set
        {
            // While its list is replaced a box says null, or picks what it had before again. Neither is the person's choice.
            if (_showing || value is null || value.Equals(_chosen))
                return;
            _chosen = value;
            OnPropertyChanged();
            change(value);
        }
    }

    public void Show(IReadOnlyList<T> options, T? chosen)
    {
        _showing = true;
        if (!Options.SequenceEqual(options))
        {
            _chosen = null;
            Options = options;
            OnPropertyChanged(nameof(Options));
        }
        _chosen = chosen;
        OnPropertyChanged(nameof(Chosen));
        _showing = false;
    }
}

/// <summary>A name to choose by, and what it stands for.</summary>
public sealed record LabChoice(string Id, string Name)
{
    public string Color { get; init; } = "#ECEAE6";

    public override string ToString() => Name;
}

internal static class LabLists
{
    /// <summary>Makes a list as long as it should be, keeping the rows that stay: one being typed in would lose its place.</summary>
    public static void Fit<T>(this ObservableCollection<T> rows, int count, Func<int, T> make)
    {
        while (rows.Count > count)
            rows.RemoveAt(rows.Count - 1);
        while (rows.Count < count)
            rows.Add(make(rows.Count));
    }
}

/// <summary>One of the hero's numbers, against the hero it started from.</summary>
/// <param name="Way">1 for more than before, -1 for less, 0 for the same.</param>
public sealed record LabNumberView(string Name, string Value, string Change, int Way)
{
    public static LabNumberView Of(LabNumber number, IReadOnlyList<LabNumber> before)
    {
        double was = before.FirstOrDefault(n => n.Id == number.Id)?.Value ?? 0;
        double change = was == 0 ? 0 : Math.Round((number.Value / was - 1) * 100);
        string text = was == 0 && number.Value != 0 ? "new" : change == 0 ? "same" : change.ToString("+0;-0", CultureInfo.InvariantCulture) + "%";
        return new(number.Name, LabPlans.Show(number.Value, !number.Percent), text, was == 0 && number.Value > 0 ? 1 : Math.Sign(change));
    }
}
