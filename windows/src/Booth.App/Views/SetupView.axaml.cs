using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Booth.App.Views;

public partial class SetupView : UserControl
{
    public SetupView() => InitializeComponent();

    async void ChooseFl(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SetupViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose FL64.exe",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("FL Studio") { Patterns = ["FL64.exe"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await vm.UseFlExe(path);
    }
}
