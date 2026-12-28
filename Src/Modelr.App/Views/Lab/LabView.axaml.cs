using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels.Lab;

namespace Modelr.App.Views.Lab;

public sealed partial class LabView : UserControl
{
    public LabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Connect();
        AttachedToVisualTree += (_, _) => _ = (DataContext as LabViewModel)?.OpenedAsync();
    }

    private void Connect()
    {
        if (DataContext is not LabViewModel lab)
            return;
        lab.AskForBuild ??= () => AskAsync("Choose a playtest build", "Playtest build", "*.zip");
        lab.AskForSave ??= () => AskAsync("Choose a save of the game", "Save", "*.json", "*.*");
        lab.Copy ??= text => TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        lab.Paste ??= () => TopLevel.GetTopLevel(this)?.Clipboard?.TryGetTextAsync() ?? Task.FromResult<string?>(null);
    }

    private async Task<string?> AskAsync(string title, string kind, params string[] patterns)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFile> files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, FileTypeFilter = [new FilePickerFileType(kind) { Patterns = patterns }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
