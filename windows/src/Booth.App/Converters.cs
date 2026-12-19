using Avalonia.Data.Converters;
using Avalonia.Media;
using Booth.Core;

namespace Booth.App;

public static class Converters
{
    static readonly IBrush Coral = new SolidColorBrush(BoothColors.Coral), Haze = new SolidColorBrush(BoothColors.Haze),
        Mint = new SolidColorBrush(BoothColors.Mint), Line = new SolidColorBrush(Color.Parse("#3A3440"));

    public static readonly IValueConverter OneTapTitle = new FuncValueConverter<OneTap, string>(t => t.Title());
    /// Coral when the card is picked, haze when not.
    public static readonly IValueConverter SelectedIcon = new FuncValueConverter<bool, IBrush>(b => b ? Coral : Haze);
    /// The FX card's on/off dot.
    public static readonly IValueConverter OnDot = new FuncValueConverter<bool, IBrush>(b => b ? Coral : Line);
    public static readonly IValueConverter Thick = new FuncValueConverter<bool, Avalonia.Thickness>(b => new(b ? 2 : 0));
    /// A take's "% in key", mint when it's good.
    /// Chorus and bridge rows of a song sheet in lilac.
    public static readonly IValueConverter BigSection = new FuncValueConverter<bool, IBrush>(b => b ? new SolidColorBrush(Color.Parse("#B9A8FF")) : new SolidColorBrush(Color.Parse("#F4F1EC")));
    /// Done checks in mint.
    public static readonly IValueConverter Done = new FuncValueConverter<bool, IBrush>(b => b ? Mint : new SolidColorBrush(Color.Parse("#25212A")));
    /// The Ask hint: mint when Booth can do it for free, lilac when it will use tokens.
    public static readonly IValueConverter FreeHint = new FuncValueConverter<bool, IBrush>(b => b ? Mint : new SolidColorBrush(Color.Parse("#B9A8FF")));
    public static readonly IValueConverter GoodScore = new FuncValueConverter<bool, IBrush>(b => b ? Mint : Haze);
}
