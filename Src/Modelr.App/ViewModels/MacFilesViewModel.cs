using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>One file on the Mac, to keep or mark for deleting.</summary>
public sealed partial class MacFileViewModel(FileView file, string madeBy) : ObservableObject
{
    public FileView File { get; } = file;

    public string Name => File.Name;

    /// <summary>The module that made it, for its color; empty for one sent from the PC.</summary>
    public string Module => File.Module ?? "";

    public string MadeBy { get; } = madeBy;

    public string Size => Sizes.Bytes(File.Bytes);

    public string When => File.CreatedUtc.ToLocalTime().ToString("d MMM HH:mm", System.Globalization.CultureInfo.CurrentCulture);

    [ObservableProperty]
    public partial bool IsMarked { get; set; }
}

/// <summary>
/// Every file on the Mac, results and files sent from this PC, with what they take up: mark some, and the agent deletes
/// them. Once they are gone, nothing offers them any more.
/// </summary>
public sealed partial class MacFilesViewModel(AppHost host) : ObservableObject
{
    public ObservableCollection<MacFileViewModel> Files { get; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string? Question { get; private set; }

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    /// <summary>Told when files were deleted, so everything showing them asks again.</summary>
    public Action? Changed { get; set; }

    public void Show(IReadOnlyList<FileView> files, Func<string, string> moduleName)
    {
        HashSet<string> marked = [.. Files.Where(f => f.IsMarked).Select(f => f.File.Id)];
        Files.Clear();
        foreach (FileView file in files)
        {
            var row = new MacFileViewModel(file, file.FromPc ? "Sent from this PC" : file.Module is { } id ? moduleName(id) : "Made on the Mac")
            {
                IsMarked = marked.Contains(file.Id),
            };
            row.PropertyChanged += (_, _) => ShowSummary();
            Files.Add(row);
        }
        ShowSummary();
    }

    private void ShowSummary()
    {
        int marked = Files.Count(f => f.IsMarked);
        string all = $"{Files.Count} file(s), {Sizes.Bytes(Files.Sum(f => f.File.Bytes))}";
        Summary = marked == 0 ? all : $"{all}. Marked: {marked}, {Sizes.Bytes(Files.Where(f => f.IsMarked).Sum(f => f.File.Bytes))}";
    }

    [RelayCommand]
    private void MarkAll()
    {
        bool all = Files.Any(f => !f.IsMarked);
        foreach (MacFileViewModel file in Files)
            file.IsMarked = all;
    }

    [RelayCommand]
    private void DeleteMarked()
    {
        List<MacFileViewModel> marked = [.. Files.Where(f => f.IsMarked)];
        if (marked.Count == 0)
        {
            Message = "Mark the files to delete first.";
            return;
        }
        Question = $"Delete {marked.Count} file(s) on the Mac, {Sizes.Bytes(marked.Sum(f => f.File.Bytes))}? Copies saved on this PC stay.";
    }

    [RelayCommand]
    private async Task Confirm()
    {
        Question = null;
        if (host.Link.Client is not { } client)
            return;
        List<MacFileViewModel> marked = [.. Files.Where(f => f.IsMarked)];
        host.Log.UserAction($"delete {marked.Count} file(s) on the Mac");
        Message = "";
        int deleted = 0;
        List<string> kept = [];
        foreach (MacFileViewModel file in marked)
        {
            try
            {
                await client.DeleteFileAsync(file.File.Id, CancellationToken.None);
                Files.Remove(file);
                deleted++;
            }
            catch (AgentException exception)
            {
                kept.Add(exception.Message); // such as a file a waiting job needs
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                kept.Add("The connection was lost.");
                break;
            }
        }
        Message = kept.Count == 0 ? $"Deleted {deleted}." : $"Deleted {deleted}. Not deleted: " + string.Join(" ", kept.Distinct());
        ShowSummary();
        Changed?.Invoke();
    }

    [RelayCommand]
    private void CancelQuestion() => Question = null;
}
