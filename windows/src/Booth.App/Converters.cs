using Avalonia.Data.Converters;
using Avalonia.Media;
using Booth.Core;
using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.App;

public static class Converters
{
    public static readonly IValueConverter OneTapTitle = new FuncValueConverter<OneTap, string>(t => t.Title());
    public static readonly IValueConverter KitName = new FuncValueConverter<object?, string>(k => k is DrumKit d ? d.Name() : "");
    public static readonly IValueConverter GenreTitle = new FuncValueConverter<object?, string>(g => g is Genre x ? x.Title() : "");
    public static readonly IValueConverter StyleTitle = new FuncValueConverter<object?, string>(g => g is DrumStyle x ? x.Title() : "");
    public static readonly IValueConverter MasterTitle = new FuncValueConverter<string?, string>(s => Mastering.Title(s ?? ""));
    public static readonly IValueConverter EngineTitle = new FuncValueConverter<string?, string>(s => s == "ardour" ? "Ardour (MCP)" : "FL Studio");
    public static readonly IValueConverter BoldIf = new FuncValueConverter<bool, FontWeight>(b => b ? FontWeight.Bold : FontWeight.Normal);
}
