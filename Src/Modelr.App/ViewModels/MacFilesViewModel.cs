using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Client;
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

    public string Size => SizeText.Of(File.Bytes);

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
        string all = $"{Files.Count} file(s), {SizeText.Of(Files.Sum(f => f.File.Bytes))}";
        Summary = marked == 0 ? all : $"{all}. Marked: {marked}, {SizeText.Of(Files.Where(f => f.IsMarked).Sum(f => f.File.Bytes))}";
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
        Question = $"Delete {marked.Count} file(s) on the Mac, {SizeText.Of(marked.Sum(f => f.File.Bytes))}? Copies saved on this PC stay.";
    }

    [RelayCommand]
    private async Task Confirm()
    {
        Question = null;
        if (host.Link.Client is null)
            return;
        List<MacFileViewModel> marked = [.. Files.Where(f => f.IsMarked)];
        Message = "";
        (IReadOnlyList<string> deleted, Message) = await host.Agent.DeleteFilesAsync([.. marked.Select(f => f.File)]);
        foreach (MacFileViewModel gone in marked.Where(f => deleted.Contains(f.File.Id)))
            Files.Remove(gone);
        ShowSummary();
        Changed?.Invoke();
    }

    [RelayCommand]
    private void CancelQuestion() => Question = null;
}
