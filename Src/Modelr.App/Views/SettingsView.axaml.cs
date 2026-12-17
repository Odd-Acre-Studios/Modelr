using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Modelr.App.ViewModels;

namespace Modelr.App.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // What is about to be added, and its buttons, must be in sight.
        AliasPreview.SizeChanged += (_, _) => AliasPreview.BringIntoView();
    }

    /// <summary>Asks for a file, given a title. Tests answer in place of Windows' own window.</summary>
    internal Func<string, Task<string?>>? AskForFile { get; set; }

    private SettingsViewModel ViewModel => (SettingsViewModel)DataContext!;

    private void BrowseProgram(object? sender, RoutedEventArgs e) => _ = PickAsync("Choose the ssh program", ViewModel.SshProgram);

    private void BrowseConfig(object? sender, RoutedEventArgs e) => _ = PickAsync("Choose the SSH config file", ViewModel.SshConfig);

    private void BrowseKey(object? sender, RoutedEventArgs e) => _ = PickAsync("Choose the private key file", ViewModel.KeyFile);

    private async Task PickAsync(string title, FieldViewModel field)
    {
        if (await (AskForFile ?? AskWindowsAsync)(title) is { } path)
            field.Value = path;
    }

    private async Task<string?> AskWindowsAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return null;
        IReadOnlyList<IStorageFile> files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
