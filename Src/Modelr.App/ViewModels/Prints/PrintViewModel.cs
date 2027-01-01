using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Modelr.Client.Prints;

namespace Modelr.App.ViewModels.Prints;

/// <summary>One print: a row in the list, and what can be changed about it beside the list.</summary>
public sealed partial class PrintViewModel : ObservableObject
{
    private readonly PrintsViewModel _prints;
    private bool _showing;

    public PrintViewModel(PrintItem item, PrintsViewModel prints)
    {
        (_prints, Item) = (prints, item);
        Show(item);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(IsDone), nameof(IsNotDone), nameof(Line), nameof(LastFailed), nameof(History), nameof(HasHistory))]
    public partial PrintItem Item { get; private set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Link { get; set; } = "";

    [ObservableProperty]
    public partial string Settings { get; set; } = "";

    [ObservableProperty]
    public partial string Notes { get; set; } = "";

    [ObservableProperty]
    public partial Bitmap? Picture { get; private set; }

    public string Kind => Path.GetExtension(Item.File).TrimStart('.').ToUpperInvariant();

    public bool IsWaiting => Item.State == PrintState.Waiting;

    public bool IsDone => Item.State == PrintState.Done;

    public bool IsNotDone => !IsDone;

    public bool LastFailed => IsDone && Item.Runs is [.., { Worked: false }];

    public bool HasHistory => Item.Runs.Count > 0;

    /// <summary>Under its name in the list.</summary>
    public string Line => Item switch
    {
        { State: PrintState.Printing, StartedUtc: { } started } => "Printing since " + When(started),
        { State: PrintState.Done, Runs: [.., { } last] } => (last.Worked ? "Printed " : "Failed ") + When(last.EndedUtc),
        _ => "Added " + When(Item.AddedUtc),
    };

    public string History => string.Join("\n", Item.Runs.Reverse().Select(r => $"{When(r.EndedUtc)}: {(r.Worked ? "worked" : "failed")}"));

    /// <summary>Shows it as it is saved now. What is typed and not saved yet must have been saved first.</summary>
    public void Show(PrintItem item)
    {
        _showing = true;
        Item = item;
        (Name, Link, Settings, Notes) = (item.Name, item.Link, item.Settings, item.Notes);
        _showing = false;
    }

    /// <summary>What it is with what was typed. A print always has a name.</summary>
    public PrintItem Typed(PrintItem item) => item with
    {
        Name = Name.Trim() is { Length: > 0 } name ? name : item.Name, Link = Link.Trim(), Settings = Settings, Notes = Notes,
    };

    public void ShowPicture(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png);
            Picture = Bitmap.DecodeToWidth(stream, 480);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // Not a picture after all: its type is shown instead.
        }
    }

    partial void OnNameChanged(string value) => Edited();

    partial void OnLinkChanged(string value) => Edited();

    partial void OnSettingsChanged(string value) => Edited();

    partial void OnNotesChanged(string value) => Edited();

    private void Edited()
    {
        if (!_showing)
            _prints.Edited(this);
    }

    private static string When(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
}

/// <summary>One of the lists: to print, printing, printed.</summary>
public sealed partial class PrintShelfViewModel(string name, PrintState state) : ObservableObject
{
    public PrintState State => state;

    private int _count;

    public string Text => _count == 0 ? name : $"{name} ({_count})";

    public void Count(int count)
    {
        _count = count;
        OnPropertyChanged(nameof(Text));
    }
}
