using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Booth.App.Views;

public partial class StartView : UserControl
{
    static StartView()
    {
        // A rename box (song header or song list) takes the keyboard as soon as it shows, with the old name selected.
        IsVisibleProperty.Changed.AddClassHandler<TextBox>((t, _) =>
        {
            if (t.IsVisible && t.Classes.Contains("rename"))
                Dispatcher.UIThread.Post(() => { t.Focus(); t.SelectAll(); });
        });
    }

    public StartView() => InitializeComponent();
}
