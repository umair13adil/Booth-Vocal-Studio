using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Booth.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm) vm.PickFileRequested += backing => _ = PickAsync(vm, backing);
    }

    async Task PickAsync(MainViewModel vm, bool backing)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = backing ? "Choose the song to sing over" : "Choose your vocal",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.wav", "*.mp3", "*.m4a", "*.aac", "*.flac", "*.wma"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) vm.ImportFile(path, backing);
    }
}
