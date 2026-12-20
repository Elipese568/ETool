using EliTool.Core.Helpers;

namespace EliTool.Tests;

public class WindowSizePolicyTests
{
    [Fact]
    public void LargeWorkArea_UsesPreferredSizeInsteadOfStretchingToUltrawide()
    {
        var size = WindowSizePolicy.Calculate(3413, 1392);

        Assert.Equal(WindowSizePolicy.PreferredWidth, size.Width);
        Assert.Equal(WindowSizePolicy.PreferredHeight, size.Height);
        Assert.Equal(1.6d, size.Width / size.Height, 2);
    }

    [Theory]
    [InlineData(1920, 1032)]
    [InlineData(2560, 1392)]
    [InlineData(3413, 1392)]
    public void LargeWorkArea_IsCappedAtPreferredSize(double workWidth, double workHeight)
    {
        var size = WindowSizePolicy.Calculate(workWidth, workHeight);

        Assert.True(size.Width <= WindowSizePolicy.PreferredWidth);
        Assert.True(size.Height <= WindowSizePolicy.PreferredHeight);
        Assert.Equal(1.6d, size.Width / size.Height, 2);
    }

    [Theory]
    [InlineData(1366, 728)]
    [InlineData(1536, 824)]
    [InlineData(1024, 728)]
    public void SmallerWorkArea_ScalesDownAndKeepsAspectRatio(double workWidth, double workHeight)
    {
        var size = WindowSizePolicy.Calculate(workWidth, workHeight);

        Assert.True(size.Width <= Math.Ceiling(workWidth * WindowSizePolicy.MaxWorkAreaUsage));
        Assert.True(size.Height <= Math.Ceiling(workHeight * WindowSizePolicy.MaxWorkAreaUsage));
        Assert.Equal(1.6d, size.Width / size.Height, 2);
    }

    [Fact]
    public void InvalidWorkArea_FallsBackToPreferredSize()
    {
        var size = WindowSizePolicy.Calculate(0, -1);

        Assert.Equal((WindowSizePolicy.PreferredWidth, WindowSizePolicy.PreferredHeight), size);
    }
}
