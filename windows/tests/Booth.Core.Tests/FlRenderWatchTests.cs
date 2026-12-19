using Booth.Core.FLStudio;

namespace Booth.Core.Tests;

public class FlRenderWatchTests
{
    const string Exe = @"""C:\Program Files\Image-Line\FL Studio 2024\FL64.exe""";

    [Fact]
    public void ReadsArgumentsAndSpotsRenders()
    {
        Assert.Equal(@"""C:\Music\song.flp""", FlRenderWatch.ArgumentsOf($@"{Exe} ""C:\Music\song.flp"""));
        Assert.Equal("", FlRenderWatch.ArgumentsOf(Exe));
        Assert.Equal("/R x.flp", FlRenderWatch.ArgumentsOf(@"C:\FL\FL64.exe /R x.flp"));
        Assert.True(FlRenderWatch.IsRender($@"{Exe} /R /Ewav ""C:\a b\song.flp"""));
        Assert.True(FlRenderWatch.IsRender($@"{Exe} /r /Ewav x.flp"));
        Assert.False(FlRenderWatch.IsRender($@"{Exe} ""C:\Renders\R\song.flp"""));
        Assert.False(FlRenderWatch.IsRender(Exe));
    }

    [Fact]
    public void RenderAloneNeedsNothing()
    {
        var w = new FlRenderWatch(100);
        w.Poll([(100, $"{Exe} /R /Ewav a.flp")]);
        w.Poll([]);
        Assert.False(w.SingerOpenedFl);
        Assert.False(w.ShouldReopen(anyFlRunningNow: false));
    }

    [Fact]
    public void SingerOpeningFlDuringTheRenderIsReopenedWithTheirFile()
    {
        var w = new FlRenderWatch(100);
        w.Poll([(100, null)]);
        // The singer double-clicks a project: a short-lived FL64 hands it to the render instance and exits.
        w.Poll([(100, null), (200, $@"{Exe} ""C:\Music\My song.flp""")]);
        w.Poll([(100, null)]);
        Assert.True(w.SingerOpenedFl);
        Assert.Equal(@"""C:\Music\My song.flp""", w.SingerArgs);
        Assert.True(w.ShouldReopen(anyFlRunningNow: false));
        // If their FL is still running on its own, nothing needs reopening.
        Assert.False(w.ShouldReopen(anyFlRunningNow: true));
    }

    [Fact]
    public void AnotherRenderIsNotTheSingerAndUnreadableLaunchesStillCount()
    {
        var w = new FlRenderWatch(100);
        w.Poll([(300, $"{Exe} /R /Emp3 b.flp")]);
        Assert.False(w.SingerOpenedFl);
        w.Poll([(400, null)]);
        Assert.True(w.SingerOpenedFl);
        Assert.Null(w.SingerArgs);   // reopened without a file
    }
}
