using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels;

namespace Modelr.App.Views;

public sealed partial class ResultsView : UserControl
{
    public ResultsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ResultsViewModel results)
                results.AskForFolder ??= AskWindowsAsync;
        };
    }

    private async Task<string?> AskWindowsAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFolder> folders = await window.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Choose where results are saved on this PC" });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
