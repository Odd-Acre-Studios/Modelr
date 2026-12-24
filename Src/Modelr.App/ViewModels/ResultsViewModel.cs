using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>One result, where it is on this PC once saved, and whether it is still on the Mac.</summary>
public sealed partial class ResultViewModel(FileView file, string from, ResultsViewModel results) : ObservableObject
{
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".webp"];

    public FileView File { get; } = file;

    public string Name => File.Name;

    public string From { get; } = from;

    /// <summary>The module that made it, for its color.</summary>
    public string Module => File.Module ?? "";

    /// <summary>What kind of file, to show on it: PNG, WAV, GLB.</summary>
    public string Kind => Path.GetExtension(File.Name).TrimStart('.').ToUpperInvariant();

    public string When => File.CreatedUtc.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaved))]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(ShowInFolderCommand))]
    public partial string? LocalPath { get; private set; }

    [ObservableProperty]
    public partial Bitmap? Preview { get; private set; }

    /// <summary>Still on the Mac, so it can go into another module there, or be deleted there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUse), nameof(Where))]
    [NotifyCanExecuteChangedFor(nameof(DeleteOnMacCommand))]
    public partial bool OnMac { get; set; } = true;

    public bool IsSaved => LocalPath is not null;

    public string Where => OnMac ? "" : "Only on this PC";

    /// <summary>The modules this can go into, as "Use in" offers them.</summary>
    public IReadOnlyList<UseInViewModel> UseIn => results.UseIn(this);

    public bool CanUse => OnMac && UseIn.Count > 0;

    public void Saved(string path)
    {
        LocalPath = path;
        if (Pictures.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using FileStream stream = System.IO.File.OpenRead(path);
                Preview = Bitmap.DecodeToWidth(stream, 320);
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
            {
                // Not a picture after all; it can still be opened.
            }
        }
    }

    [RelayCommand(CanExecute = nameof(IsSaved))]
    private void Open() => results.Open(this);

    [RelayCommand(CanExecute = nameof(IsSaved))]
    private void ShowInFolder() => results.ShowInFolder(this);

    /// <summary>Takes it off the list here. Its file stays in the folder, and on the Mac.</summary>
    [RelayCommand]
    private void Remove() => results.Remove([this]);

    [RelayCommand(CanExecute = nameof(OnMac))]
    private Task DeleteOnMac() => results.DeleteOnMacAsync([this]);

    /// <summary>Takes it from the newest beside Make only.</summary>
    [RelayCommand]
    private void HideFromRecent() => results.HideFromRecent(this);
}

/// <summary>One module a result can go into.</summary>
public sealed partial class UseInViewModel(ModuleItemViewModel module, Action use)
{
    public string Name => module.Name;

    [RelayCommand]
    private void Use() => use();
}

/// <summary>
/// What has been made, newest first: what is on the Mac, and what was saved here even if it has since gone from the Mac.
/// Saved to the results folder on this PC as it comes. What is removed here, or deleted from the folder, stays gone.
/// </summary>
public sealed partial class ResultsViewModel : ObservableObject, IDisposable
{
    private const int RecentShown = 6;

    private readonly AppHost host;
    private FileSystemWatcher? _watcher;
    private bool _saving;
    private IReadOnlyList<FileView> _onMac = [];
    private Func<string, string> _moduleName = id => id;
    private Func<Task>? _confirmed;

    public ResultsViewModel(AppHost host)
    {
        this.host = host;
        Results.CollectionChanged += (_, _) => ShowRecent();
        Watch();
    }

    public ObservableCollection<ResultViewModel> Results { get; } = [];

    /// <summary>The newest few, to show beside Make, less those cleared from there.</summary>
    public ObservableCollection<ResultViewModel> Recent { get; } = [];

    public string Folder => host.Settings.ResultsFolder;

    public bool HasFolder => Folder.Length > 0;

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    /// <summary>A question to answer before something is deleted on the Mac, or null.</summary>
    [ObservableProperty]
    public partial string? Question { get; private set; }

    /// <summary>Opens a module with a result as its input. The window sets it.</summary>
    public Action<ModuleItemViewModel, FileView>? Use { get; set; }

    /// <summary>Which modules take a file. The window sets it.</summary>
    public Func<FileView, IReadOnlyList<ModuleItemViewModel>>? Takers { get; set; }

    /// <summary>Told when files on the Mac were deleted from here, so everything showing them asks again.</summary>
    public Action? MacChanged { get; set; }

    public IReadOnlyList<UseInViewModel> UseIn(ResultViewModel result) =>
        [.. (Takers?.Invoke(result.File) ?? []).Select(module => new UseInViewModel(module, () => Use?.Invoke(module, result.File)))];

    /// <summary>Picks a folder. The view sets it; tests answer in its place.</summary>
    public Func<Task<string?>>? AskForFolder { get; set; }

    /// <summary>The results as the Mac lists its files; with those saved here that it no longer has.</summary>
    public void Show(IReadOnlyList<FileView> onMac, Func<string, string> moduleName)
    {
        _onMac = [.. onMac.Where(f => !f.FromPc && f.Module is not null)];
        _moduleName = moduleName;
        ShowAll();
    }

    /// <summary>For an agent from before it listed its files: the results of the jobs it still has.</summary>
    public void Show(JobsView jobs, Func<string, string> moduleName) => Show(
        [.. jobs.Finished.Where(j => j.Job.State == JobState.Succeeded).SelectMany(job => job.Results.Select(file => file with
        {
            Module = file.Module ?? job.Job.Module,
            About = file.About ?? job.Job.Values.GetValueOrDefault("prompt"),
        }))], moduleName);

    /// <summary>Looks again at what is in the folder: a result whose file was deleted there goes.</summary>
    public void Recheck() => ShowAll();

    private void ShowAll()
    {
        HashSet<string> onMac = [.. _onMac.Select(f => f.Id)];
        Dictionary<string, ResultViewModel> known = Results.ToDictionary(r => r.File.Id);
        List<ResultViewModel> now = [.. _onMac.Concat(host.Results.Saved().Where(f => !onMac.Contains(f.Id)))
            .Where(f => !host.Results.IsRemoved(f.Id))
            .OrderByDescending(f => f.CreatedUtc)
            .Select(f => known.GetValueOrDefault(f.Id) ?? Create(f))];
        foreach (ResultViewModel result in now)
            result.OnMac = onMac.Contains(result.File.Id);
        if (!now.SequenceEqual(Results))
        {
            Results.Clear();
            foreach (ResultViewModel result in now)
                Results.Add(result);
        }
        else
        {
            ShowRecent();
        }
        _ = SaveAllAsync();
    }

    private void ShowRecent()
    {
        List<ResultViewModel> now = [.. Results.Where(r => host.Results.IsRecent(r.File)).Take(RecentShown)];
        if (now.SequenceEqual(Recent))
            return;
        Recent.Clear();
        foreach (ResultViewModel result in now)
            Recent.Add(result);
    }

    /// <summary>Takes results off the list. Their files stay, here and on the Mac.</summary>
    public void Remove(IReadOnlyList<ResultViewModel> results)
    {
        host.Log.UserAction($"remove {results.Count} result(s) from the list");
        host.Results.Remove(results.Select(r => r.File.Id));
        ShowAll();
    }

    /// <summary>Deletes results on the Mac. Those saved here stay on the list, as only on this PC.</summary>
    public async Task DeleteOnMacAsync(IReadOnlyList<ResultViewModel> results)
    {
        if (host.Link.Client is not { } client)
            return;
        host.Log.UserAction($"delete {results.Count} result(s) on the Mac");
        Message = "";
        foreach (ResultViewModel result in results.Where(r => r.OnMac))
        {
            try
            {
                await client.DeleteFileAsync(result.File.Id, CancellationToken.None);
                _onMac = [.. _onMac.Where(f => f.Id != result.File.Id)];
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                Message = $"{result.Name} couldn't be deleted on the Mac: {exception.Message}";
                break;
            }
        }
        ShowAll();
        MacChanged?.Invoke();
    }

    [RelayCommand]
    private void ClearList() => Remove([.. Results]);

    /// <summary>Makes room on the Mac: deletes there what is safely saved here. Asks first.</summary>
    [RelayCommand]
    private void FreeUpMac()
    {
        List<ResultViewModel> saved = [.. Results.Where(r => r.OnMac && r.IsSaved)];
        if (saved.Count == 0)
        {
            Message = "Nothing saved here is still on the Mac.";
            return;
        }
        Ask($"Delete {saved.Count} result(s) on the Mac, about {Sizes.Bytes(saved.Sum(r => r.File.Bytes))}? They stay saved on this PC.",
            () => DeleteOnMacAsync(saved));
    }

    public void HideFromRecent(ResultViewModel result)
    {
        host.Results.HideFromRecent(result.File.Id);
        ShowRecent();
    }

    [RelayCommand]
    private void ClearRecent()
    {
        host.Log.UserAction("clear the recent results");
        host.Results.ClearRecent(DateTimeOffset.UtcNow);
        ShowRecent();
    }

    private void Ask(string question, Func<Task> then) => (Question, _confirmed) = (question, then);

    [RelayCommand]
    private async Task Confirm()
    {
        Func<Task>? then = _confirmed;
        (Question, _confirmed) = (null, null);
        if (then is not null)
            await then();
    }

    [RelayCommand]
    private void CancelQuestion() => (Question, _confirmed) = (null, null);

    [RelayCommand]
    private async Task ChooseFolder()
    {
        if (AskForFolder is null || await AskForFolder() is not { } folder)
            return;
        host.Log.UserAction("choose the results folder");
        Message = host.Change(s => s with { ResultsFolder = folder }) ?? "";
        OnPropertyChanged(nameof(Folder));
        OnPropertyChanged(nameof(HasFolder));
        Watch();
        await SaveAllAsync();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (HasFolder)
            host.Shell.Open(Folder);
    }

    public void Open(ResultViewModel result)
    {
        if (result.LocalPath is { } path)
            host.Shell.Open(path);
    }

    public void ShowInFolder(ResultViewModel result)
    {
        if (result.LocalPath is { } path)
            host.Shell.ShowInFolder(path);
    }

    public void Dispose() => _watcher?.Dispose();

    private ResultViewModel Create(FileView file)
    {
        string module = file.Module is { } id ? _moduleName(id) : "";
        var result = new ResultViewModel(file, file.About is { Length: > 0 } about ? $"{module}: {about}" : module, this);
        if (host.Results.PathOf(file.Id) is { } path)
            result.Saved(path);
        return result;
    }

    /// <summary>
    /// Notices a file deleted or renamed in the results folder, so its result goes from the list at once. Only Modelr's own
    /// results are looked at: anything else put in the folder is left alone.
    /// </summary>
    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!HasFolder || !Directory.Exists(Folder))
            return;
        try
        {
            _watcher = new FileSystemWatcher(Folder) { IncludeSubdirectories = false, EnableRaisingEvents = true };
            _watcher.Deleted += (_, _) => host.Post(Recheck);
            _watcher.Renamed += (_, _) => host.Post(Recheck);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
        {
            _watcher = null; // it is still checked whenever the results are shown
        }
    }

    /// <summary>Where a result goes: the folder chosen when it was queued, or else the one its module last used, or else the usual.</summary>
    private string FolderFor(FileView file)
    {
        string chosen = host.Results.FolderOf(file.JobId) ?? host.Settings.SaveTo.GetValueOrDefault(file.Module ?? "", "");
        return chosen.Length > 0 ? chosen : Folder;
    }

    /// <summary>Saves what isn't on this PC yet, one at a time, newest first.</summary>
    private async Task SaveAllAsync()
    {
        if (_saving)
            return;
        _saving = true;
        string note = "";
        try
        {
            while (Results.FirstOrDefault(r => !r.IsSaved && r.OnMac && FolderFor(r.File).Length > 0) is { } next && host.Link.Client is { } client)
            {
                string folder = FolderFor(next.File);
                string? path;
                try
                {
                    path = await Task.Run(() => host.Results.SaveAsync(client, next.File, folder, CancellationToken.None));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && HasFolder && folder != Folder)
                {
                    // Its drive may be gone, say. Better in the usual place than nowhere, or holding up the rest.
                    path = await Task.Run(() => host.Results.SaveAsync(client, next.File, Folder, CancellationToken.None));
                    note = $"{next.Name} couldn't be saved in {folder}, so it is in the results folder: {exception.Message}";
                }
                if (path is not null)
                    next.Saved(path);
                else
                    Results.Remove(next); // removed meanwhile
            }
            Message = note;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Message = "A result couldn't be saved: " + exception.Message + ". It is tried again when the connection is back.";
        }
        finally
        {
            _saving = false;
        }
    }
}
