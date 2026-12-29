using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels;

namespace Modelr.App.Views;

public sealed partial class MakeView : UserControl
{
    public MakeView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MakeViewModel make)
            {
                make.AskForFile ??= AskWindowsAsync;
                make.AskForInputFolder ??= () => ResultsView.AskForFolderAsync(this, "Choose a folder to send to the Mac");
                make.AskForFolder ??= () => ResultsView.AskForFolderAsync(this, "Choose where these results are saved on this PC");
            }
        };
    }

    private async Task<string?> AskWindowsAsync(FileInputViewModel input)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFile> files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a file to send to the Mac",
            FileTypeFilter = [new FilePickerFileType(input.Input.Label) { Patterns = [.. input.Input.Accepts.Select(type => "*." + type)] }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
