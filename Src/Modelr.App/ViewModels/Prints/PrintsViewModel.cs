using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Client.Prints;

namespace Modelr.App.ViewModels.Prints;

/// <summary>
/// What to print and what was printed. Printing itself stays in Bambu Studio. It all stays on this PC, so it works without the Mac.
/// </summary>
public sealed partial class PrintsViewModel : ObservableObject
{
    /// <summary>What is typed is saved once nothing more has been for this long, and before anything else is done.</summary>
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(400);

    private readonly AppHost _host;
    private readonly Dictionary<string, PrintViewModel> _all = [];
    private readonly HashSet<PrintViewModel> _unsaved = [];
    private int _edits;

    public PrintsViewModel(AppHost host)
    {
        _host = host;
        Shelf = Shelves[0];
        Refresh();
    }

    public IReadOnlyList<PrintShelfViewModel> Shelves { get; } =
        [new("To print", PrintState.Waiting), new("Printing", PrintState.Printing), new("Printed", PrintState.Done)];

    [ObservableProperty]
    public partial PrintShelfViewModel Shelf { get; set; }

    /// <summary>While something is searched for, all three lists are searched.</summary>
    [ObservableProperty]
    public partial string Search { get; set; } = "";

    public ObservableCollection<PrintViewModel> Shown { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    public partial PrintViewModel? Selected { get; set; }

    public bool HasSelected => Selected is not null;

    [ObservableProperty]
    public partial string Empty { get; private set; } = "";

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsAdding { get; private set; }

    /// <summary>Asked before a print is removed, or null.</summary>
    [ObservableProperty]
    public partial string? Question { get; private set; }

    /// <summary>Picks files. The view sets it; tests answer in its place.</summary>
    public Func<Task<IReadOnlyList<string>>>? AskForFiles { get; set; }

    [RelayCommand]
    private async Task Add()
    {
        if (AskForFiles is not null)
            await AddAsync(await AskForFiles());
    }

    /// <summary>Files that were chosen, or dropped on the page.</summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || IsAdding)
            return;
        _host.Log.UserAction("add files to print");
        IsAdding = true;
        try
        {
            (IReadOnlyList<PrintItem> added, string? problem) = await Task.Run(() => _host.Prints.AddAsync(paths, CancellationToken.None));
            SaveEdits();
            if (added.Count > 0)
                Follow(added[0].Id, PrintState.Waiting);
            Message = problem ?? "";
        }
        finally
        {
            IsAdding = false;
        }
    }

    /// <summary>Goes to one that was added from another page.</summary>
    public void Show(PrintItem print) => Follow(print.Id, print.State);

    [RelayCommand]
    private void OpenInStudio()
    {
        if (Selected is not { } print)
            return;
        SaveEdits();
        string path = _host.Prints.PathOf(print.Item);
        Message = !File.Exists(path) ? "Its file is gone: " + path
            : _host.Shell.OpenInBambuStudio(path) ? "" : "Bambu Studio couldn't be started. Is it installed in its usual folder, under Program Files?";
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        if (Selected is { } print)
            _host.Shell.ShowInFolder(_host.Prints.PathOf(print.Item));
    }

    [RelayCommand]
    private void OpenLink()
    {
        if (Selected is not { } print)
            return;
        Message = PrintLink.Address(print.Link) is { } address ? "" : "That isn't a web address.";
        if (Message.Length == 0)
            _host.Shell.Open(PrintLink.Address(print.Link)!);
    }

    [RelayCommand]
    private void Started() => Do(_host.Prints.Start, PrintState.Printing);

    [RelayCommand]
    private void Worked() => Do(id => _host.Prints.Finish(id, worked: true), PrintState.Done);

    [RelayCommand]
    private void Failed() => Do(id => _host.Prints.Finish(id, worked: false), PrintState.Done);

    [RelayCommand]
    private void Again() => Do(_host.Prints.Again, PrintState.Waiting);

    [RelayCommand]
    private void First() => Do(_host.Prints.First, PrintState.Waiting);

    [RelayCommand]
    private void Remove() => Question = Selected is { } print
        ? $"Remove {print.Item.Name}, with its notes and Modelr's copy of the file? The file you added it from stays." : null;

    [RelayCommand]
    private void ConfirmRemove()
    {
        Question = null;
        if (Selected is not { } print)
            return;
        _unsaved.Remove(print);
        SaveEdits();
        Message = _host.Prints.Remove(print.Item.Id) ?? "";
        Refresh();
    }

    [RelayCommand]
    private void Keep() => Question = null;

    public void Edited(PrintViewModel print)
    {
        _unsaved.Add(print);
        _ = SaveSoonAsync();
    }

    /// <summary>Saves what was typed. What couldn't be saved is tried again with the next change.</summary>
    public void SaveEdits()
    {
        foreach (PrintViewModel print in _unsaved.ToList())
        {
            if (_host.Prints.Edit(print.Item.Id, print.Typed) is { } problem)
            {
                Message = problem;
                return;
            }
            _unsaved.Remove(print);
        }
    }

    private async Task SaveSoonAsync()
    {
        int edit = ++_edits;
        await Task.Delay(Settled);
        if (edit == _edits)
            SaveEdits();
    }

    private void Do(Func<string, string?> what, PrintState then)
    {
        if (Selected is not { } print)
            return;
        SaveEdits();
        Message = what(print.Item.Id) ?? "";
        if (Message.Length == 0)
            Follow(print.Item.Id, then);
    }

    /// <summary>Goes to the list a print is in now, with it still chosen.</summary>
    private void Follow(string id, PrintState state)
    {
        Search = "";
        Shelf = Shelves.First(s => s.State == state);
        Refresh();
        Selected = Shown.FirstOrDefault(p => p.Item.Id == id);
    }

    partial void OnShelfChanged(PrintShelfViewModel value) => Refresh();

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnSelectedChanged(PrintViewModel? value)
    {
        Question = null;
        if (value is { Picture: null })
            _ = ShowPictureAsync(value);
    }

    private void Refresh()
    {
        SaveEdits();
        (IReadOnlyList<PrintItem> items, string? problem) = _host.Prints.Read();
        Message = problem ?? Message;
        foreach (PrintItem item in items)
        {
            if (!_all.TryGetValue(item.Id, out PrintViewModel? known))
                _all[item.Id] = new PrintViewModel(item, this);
            else if (!_unsaved.Contains(known))
                known.Show(item);
        }
        foreach (PrintShelfViewModel shelf in Shelves)
            shelf.Count(items.Count(i => i.State == shelf.State));

        string words = Search.Trim();
        IEnumerable<PrintItem> wanted = words.Length > 0 ? items.Where(i => i.Has(words)) : items.Where(i => i.State == Shelf.State);
        // Those done, latest first. The others are in the order they are to be printed.
        List<PrintViewModel> now = [.. wanted.OrderBy(i => i.State).ThenByDescending(i => i.State == PrintState.Done ? i.Runs.LastOrDefault()?.EndedUtc : null)
            .Select(i => _all[i.Id])];
        PrintViewModel? selected = Selected;
        if (!now.SequenceEqual(Shown))
        {
            Shown.Clear();
            foreach (PrintViewModel print in now)
                Shown.Add(print);
        }
        Selected = selected is not null && Shown.Contains(selected) ? selected : Shown.FirstOrDefault();
        Empty = Shown.Count > 0 ? "" : words.Length > 0 ? "Nothing has those words." : Shelf.State switch
        {
            PrintState.Waiting => "Nothing to print. Add files, or drop them here.",
            PrintState.Printing => "Nothing is said to be printing.",
            _ => "Nothing has been printed yet.",
        };
    }

    private async Task ShowPictureAsync(PrintViewModel print)
    {
        string path = _host.Prints.PathOf(print.Item);
        if (await Task.Run(() => ModelFile.Picture(path)) is { } png)
            print.ShowPicture(png);
    }
}
