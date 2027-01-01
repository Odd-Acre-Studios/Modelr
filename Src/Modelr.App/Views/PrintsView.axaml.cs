using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels.Prints;
using Modelr.Client.Prints;

namespace Modelr.App.Views;

public sealed partial class PrintsView : UserControl
{
    public PrintsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is PrintsViewModel prints)
                prints.AskForFiles ??= AskWindowsAsync;
        };
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (DataContext is PrintsViewModel prints)
                _ = prints.AddAsync(Paths(e.DataTransfer.TryGetFiles() ?? []));
        });
    }

    private async Task<IReadOnlyList<string>> AskWindowsAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return [];
        return Paths(await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose files to print",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("3D models") { Patterns = [.. ModelFile.Types.Select(type => "*." + type)] }],
        }));
    }

    private static List<string> Paths(IEnumerable<IStorageItem> files) => [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
}
