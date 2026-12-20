namespace EliTool.Core.Helpers;

/// <summary>
/// Computes ETool's first-run window size. The shape is a fixed, comfortable 16:10
/// instead of deriving the aspect ratio from an ultrawide monitor. On smaller work
/// areas the same aspect ratio is scaled down to stay inside 82% of the available area.
/// </summary>
public static class WindowSizePolicy
{
    public const double PreferredWidth = 1320d;
    public const double PreferredHeight = 825d;
    public const double MaxWorkAreaUsage = 0.82d;

    public static (double Width, double Height) Calculate(double workAreaWidth, double workAreaHeight)
    {
        if (workAreaWidth <= 0 || workAreaHeight <= 0) return (PreferredWidth, PreferredHeight);

        var widthLimit = workAreaWidth * MaxWorkAreaUsage;
        var heightLimit = workAreaHeight * MaxWorkAreaUsage;
        var scale = Math.Min(1d, Math.Min(widthLimit / PreferredWidth, heightLimit / PreferredHeight));

        var width = Math.Round(PreferredWidth * scale, MidpointRounding.AwayFromZero);
        var height = Math.Round(width / (PreferredWidth / PreferredHeight), MidpointRounding.AwayFromZero);
        return (width, height);
    }
}
