using Avalonia.Controls;

namespace Booth.App.Views;

public partial class TourView : UserControl
{
    public TourView() => InitializeComponent();
    public void FocusNext() => NextButton.Focus();
}
