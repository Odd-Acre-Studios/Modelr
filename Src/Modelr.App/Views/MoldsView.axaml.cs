using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels.Molds;
using Modelr.Molds;

namespace Modelr.App.Views;

public sealed partial class MoldsView : UserControl
{
    public MoldsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MoldsViewModel molds)
                return;
            molds.AskForFile ??= AskForFileAsync;
            molds.AskForFolder ??= AskForFolderAsync;
        };
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (DataContext is MoldsViewModel molds && e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
                _ = molds.OpenAsync(path);
        });
    }

    private async Task<string?> AskForFileAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFile> files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a round shape",
            FileTypeFilter = [new FilePickerFileType("Round shapes") { Patterns = [.. ShapeFile.Types.Select(type => "*." + type)] }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> AskForFolderAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFolder> folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Where should the mold's folder go?" });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}
