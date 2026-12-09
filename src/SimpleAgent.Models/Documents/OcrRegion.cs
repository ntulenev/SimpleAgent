namespace SimpleAgent.Models.Documents;

/// <summary>A rectangular crop in integer percentages of the upright image, measured from its top left.</summary>
public sealed record OcrRegion
{
    /// <summary>Creates a nonempty rectangle contained by the source image.</summary>
    /// <param name="left">Horizontal offset in percent.</param>
    /// <param name="top">Vertical offset in percent.</param>
    /// <param name="width">Horizontal extent in percent.</param>
    /// <param name="height">Vertical extent in percent.</param>
    public OcrRegion(int left, int top, int width, int height)
    {
        if (width is < 1 or > PERCENT || height is < 1 or > PERCENT || left < 0 || left > PERCENT - width
            || top < 0 || top > PERCENT - height)
        {
            throw new FormatException("Choose a nonempty region within the image using percentages from 0 to 100.");
        }

        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the left offset.</summary>
    public int Left { get; }
    /// <summary>Gets the top offset.</summary>
    public int Top { get; }
    /// <summary>Gets the crop width.</summary>
    public int Width { get; }
    /// <summary>Gets the crop height.</summary>
    public int Height { get; }

    /// <summary>The number of percent units along each axis.</summary>
    public const int PERCENT = 100;
}
