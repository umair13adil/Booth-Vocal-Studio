using Avalonia.Data.Converters;
using Avalonia.Media;
using Booth.Core;

namespace Booth.App;

public static class Converters
{
    static readonly IBrush Coral = new SolidColorBrush(BoothColors.Coral), Haze = new SolidColorBrush(BoothColors.Haze),
        Mint = new SolidColorBrush(BoothColors.Mint), Line = new SolidColorBrush(Color.Parse("#3A3440"));

    // Jam screen: the bar playing now and the bars being kept are lilac (what Booth's band is doing).
    static readonly IBrush Lilac = new SolidColorBrush(BoothColors.Lilac), LilacDeep = new SolidColorBrush(Color.Parse("#2A2436")),
        Stage = new SolidColorBrush(Color.Parse("#1E1B22")), Line1 = new SolidColorBrush(Color.Parse("#2E2934"));
    public static readonly IValueConverter JamNowFill = new FuncValueConverter<bool, IBrush>(b => b ? LilacDeep : Stage);
    public static readonly IValueConverter JamNowLine = new FuncValueConverter<bool, IBrush>(b => b ? Lilac : Line1);
    public static readonly IValueConverter JamKeptFill = new FuncValueConverter<bool, IBrush>(b => b ? Lilac : Line);

    public static readonly IValueConverter OneTapTitle = new FuncValueConverter<OneTap, string>(t => t.Title());
    /// Coral when the card is picked, haze when not.
    public static readonly IValueConverter SelectedIcon = new FuncValueConverter<bool, IBrush>(b => b ? Coral : Haze);
    /// The FX card's on/off dot.
    public static readonly IValueConverter OnDot = new FuncValueConverter<bool, IBrush>(b => b ? Coral : Line);
    public static readonly IValueConverter FitsOpacity = new FuncValueConverter<bool, double>(b => b ? 1.0 : 0.5);
    public static readonly IValueConverter Thick = new FuncValueConverter<bool, Avalonia.Thickness>(b => new(b ? 2 : 0));
    /// A take's "% in key", mint when it's good.
    /// Chorus and bridge rows of a song sheet in lilac.
    public static readonly IValueConverter BigSection = new FuncValueConverter<bool, IBrush>(b => b ? new SolidColorBrush(Color.Parse("#B9A8FF")) : new SolidColorBrush(Color.Parse("#F4F1EC")));
    /// Done checks in mint.
    public static readonly IValueConverter Done = new FuncValueConverter<bool, IBrush>(b => b ? Mint : new SolidColorBrush(Color.Parse("#25212A")));
    /// The Ask hint: mint when Booth can do it for free, lilac when it will use tokens.
    public static readonly IValueConverter FreeHint = new FuncValueConverter<bool, IBrush>(b => b ? Mint : new SolidColorBrush(Color.Parse("#B9A8FF")));
    /// The guide checklist row for the step on screen gets a soft background.
    public static readonly IValueConverter CurrentStep = new FuncValueConverter<bool, IBrush>(b => b ? new SolidColorBrush(Color.Parse("#25212A")) : Brushes.Transparent);
    public static readonly IValueConverter GoodScore = new FuncValueConverter<bool, IBrush>(b => b ? Mint : Haze);
}
