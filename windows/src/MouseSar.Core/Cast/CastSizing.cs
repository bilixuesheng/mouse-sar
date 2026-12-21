namespace MouseSar.Core.Cast;

/// <summary>Picks the encoded picture size for a display.</summary>
public static class CastSizing
{
    /// <summary>Standard heights the automatic mode steps through, largest first.</summary>
    public static readonly int[] AutoHeights = [1440, 1080, 900, 720, 540, 360];

    /// <summary>
    /// The display scaled down (never up) so its height is at most <paramref name="maxHeight"/> (0 = no limit), keeping
    /// the aspect ratio. Both sides are even, as H.264 encoders need.
    /// </summary>
    public static (int Width, int Height) OutputSize(int width, int height, int maxHeight)
    {
        if (maxHeight > 0 && height > maxHeight)
        {
            width = (int)Math.Round(width * (double)maxHeight / height);
            height = maxHeight;
        }
        return (Math.Max(2, width & ~1), Math.Max(2, height & ~1));
    }
}
