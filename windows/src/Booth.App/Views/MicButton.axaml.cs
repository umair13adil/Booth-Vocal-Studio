using Avalonia.Controls;

namespace Booth.App.Views;

public partial class MicButton : UserControl
{
    public MicButton() => InitializeComponent();
    void OnOpened(object? sender, EventArgs e) => (DataContext as MicPickerViewModel)?.Opened();
    void OnClosed(object? sender, EventArgs e) => (DataContext as MicPickerViewModel)?.Closed();
}
