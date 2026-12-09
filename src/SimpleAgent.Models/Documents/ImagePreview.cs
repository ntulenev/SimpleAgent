using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded JPEG preview prepared for one visual inspection.</summary>
public sealed class ImagePreview
{
    /// <summary>Snapshots the locally decoded and re-encoded preview.</summary>
    /// <param name="width">The encoded preview width in pixels.</param>
    /// <param name="height">The encoded preview height in pixels.</param>
    /// <param name="jpeg">The encoded preview without source metadata.</param>
    public ImagePreview(int width, int height, ReadOnlySpan<byte> jpeg)
    {
        if (width is < 1 or > MAX_EDGE || height is < 1 or > MAX_EDGE || jpeg.Length is 0 or > MAX_BYTES)
        {
            throw new InvalidDataException("The image preview exceeds its size limits.");
        }

        Width = width;
        Height = height;
        Jpeg = ImmutableArray.Create(jpeg);
    }

    /// <summary>Gets the preview width.</summary>
    public int Width { get; }
    /// <summary>Gets the preview height.</summary>
    public int Height { get; }
    /// <summary>Gets the immutable JPEG data.</summary>
    public ImmutableArray<byte> Jpeg { get; }

    /// <summary>The longest side permitted in a vision request.</summary>
    public const int MAX_EDGE = 512;
    /// <summary>The encoded byte limit per image.</summary>
    public const int MAX_BYTES = 96 * 1024;
}
