using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Core.Jobs;

namespace Modelr.App.ViewModels;

/// <summary>One result, and where it is on this PC once saved.</summary>
public sealed partial class ResultViewModel(FileView file, string from, string module, ResultsViewModel results) : ObservableObject
{
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".webp"];

    public FileView File { get; } = file;

    public string Name => File.Name;

    public string From { get; } = from;

    /// <summary>The module that made it, for its color.</summary>
    public string Module { get; } = module;

    /// <summary>What kind of file, to show on it: PNG, WAV, GLB.</summary>
    public string Kind => Path.GetExtension(File.Name).TrimStart('.').ToUpperInvariant();

    public string When => File.CreatedUtc.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaved))]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(ShowInFolderCommand))]
    public partial string? LocalPath { get; private set; }

    [ObservableProperty]
    public partial Bitmap? Preview { get; private set; }

    public bool IsSaved => LocalPath is not null;

    /// <summary>The modules this can go into, as "Use in" offers them.</summary>
    public IReadOnlyList<UseInViewModel> UseIn => results.UseIn(this);

    public bool CanUse => UseIn.Count > 0;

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
}

/// <summary>One module a result can go into.</summary>
public sealed partial class UseInViewModel(ModuleItemViewModel module, Action use)
{
    public string Name => module.Name;

    [RelayCommand]
    private void Use() => use();
}

/// <summary>Everything the Mac has made, newest first, saved to the results folder on this PC as it comes.</summary>
public sealed partial class ResultsViewModel : ObservableObject
{
    private readonly AppHost host;

    public ResultsViewModel(AppHost host)
    {
        this.host = host;
        Results.CollectionChanged += (_, _) => ShowRecent();
    }

    private bool _saving;

    public ObservableCollection<ResultViewModel> Results { get; } = [];

    /// <summary>The newest few, to show beside Make.</summary>
    public ObservableCollection<ResultViewModel> Recent { get; } = [];

    private void ShowRecent()
    {
        Recent.Clear();
        foreach (ResultViewModel result in Results.Take(6))
            Recent.Add(result);
    }

    public string Folder => host.Settings.ResultsFolder;

    public bool HasFolder => Folder.Length > 0;

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    /// <summary>Opens a module with a result as its input. The window sets it.</summary>
    public Action<ModuleItemViewModel, FileView>? Use { get; set; }

    /// <summary>Which modules take a file. The window sets it.</summary>
    public Func<FileView, IReadOnlyList<ModuleItemViewModel>>? Takers { get; set; }

    public IReadOnlyList<UseInViewModel> UseIn(ResultViewModel result) =>
        [.. (Takers?.Invoke(result.File) ?? []).Select(module => new UseInViewModel(module, () => Use?.Invoke(module, result.File)))];

    /// <summary>Picks a folder. The view sets it; tests answer in its place.</summary>
    public Func<Task<string?>>? AskForFolder { get; set; }

    public void Show(JobsView jobs, Func<string, string> moduleName)
    {
        Dictionary<string, ResultViewModel> known = Results.ToDictionary(r => r.File.Id);
        IEnumerable<ResultViewModel> all = jobs.Finished.Where(j => j.Job.State == JobState.Succeeded)
            .SelectMany(job => job.Results.Select(file => (file, job)))
            .OrderByDescending(r => r.file.CreatedUtc)
            .Select(r => known.GetValueOrDefault(r.file.Id) ?? Create(r.file, JobText.Title(r.job.Job, moduleName(r.job.Job.Module)), r.job.Job.Module));
        List<ResultViewModel> now = [.. all];
        if (now.SequenceEqual(Results))
        {
            _ = SaveAllAsync();
            return; // nothing new: leave the cards be
        }
        Results.Clear();
        foreach (ResultViewModel result in now)
            Results.Add(result);
        _ = SaveAllAsync();
    }

    [RelayCommand]
    private async Task ChooseFolder()
    {
        if (AskForFolder is null || await AskForFolder() is not { } folder)
            return;
        host.Log.UserAction("choose the results folder");
        Message = host.Change(s => s with { ResultsFolder = folder }) ?? "";
        OnPropertyChanged(nameof(Folder));
        OnPropertyChanged(nameof(HasFolder));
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

    private ResultViewModel Create(FileView file, string from, string module)
    {
        var result = new ResultViewModel(file, from, module, this);
        if (host.Results.PathOf(file.Id) is { } path)
            result.Saved(path);
        return result;
    }

    /// <summary>Saves what isn't on this PC yet, one at a time, newest first.</summary>
    private async Task SaveAllAsync()
    {
        if (_saving || !HasFolder)
            return;
        _saving = true;
        try
        {
            while (Results.FirstOrDefault(r => !r.IsSaved) is { } next && host.Link.Client is { } client)
            {
                string folder = Folder;
                string path = await Task.Run(() => host.Results.SaveAsync(client, next.File, folder, CancellationToken.None));
                next.Saved(path);
            }
            Message = "";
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
