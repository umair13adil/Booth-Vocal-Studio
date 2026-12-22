using Avalonia.Controls;

namespace Booth.App.Views;

public partial class BoothScreenView : UserControl
{
    public BoothScreenView()
    {
        InitializeComponent();
        Words.LineClicked += i => (DataContext as MainViewModel)?.JumpToLine(i);
        Words.MarkClicked += i => (DataContext as MainViewModel)?.MarkLine(i);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Words.Clock = DataContext is MainViewModel vm ? vm.BoothNow : null;
    }
}
