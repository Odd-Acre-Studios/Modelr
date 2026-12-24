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
                results.AskForFolder ??= () => AskForFolderAsync(this, "Choose where results are saved on this PC");
        };
    }

    internal static async Task<string?> AskForFolderAsync(Control asking, string title)
    {
        if (TopLevel.GetTopLevel(asking) is not { } window)
            return null;
        IReadOnlyList<IStorageFolder> folders = await window.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
