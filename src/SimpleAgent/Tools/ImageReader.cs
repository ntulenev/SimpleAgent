using SimpleAgent.Models.Documents;
using SkiaSharp;

namespace SimpleAgent.Tools;

/// <summary>Decodes a small source image locally and removes metadata when producing its bounded preview.</summary>
internal static class ImageReader
{
    internal static async Task<Attachment> LoadAsync(FileStream file, string name, CancellationToken token)
    {
        if (file.Length is 0 or > MAX_INPUT_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty PNG or JPEG up to 2 MiB.");
        }

        byte[] source = new byte[(int)file.Length];
        await file.ReadExactlyAsync(source, token);
        using var data = SKData.CreateCopy(source);
        using var codec = SKCodec.Create(data);
        if (codec?.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
        {
            throw new InvalidDataException("The attachment must contain PNG or JPEG data.");
        }

        int width = codec.Info.Width, height = codec.Info.Height;
        if (width > MAX_SOURCE_EDGE || height > MAX_SOURCE_EDGE || (long)width * height > MAX_SOURCE_PIXELS)
        {
            throw new InvalidDataException("Image exceeds 4 megapixels or 4096 pixels per side. Crop it locally.");
        }

        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            throw new InvalidDataException("Unable to decode the attached PNG or JPEG.");
        }

        using var preview = RenderUpright(bitmap, codec.EncodedOrigin, ImagePreview.MAX_EDGE);
        using var image = SKImage.FromBitmap(preview);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JPEG_QUALITY);
        return Attachment.FromImage(name, new ImagePreview(preview.Width, preview.Height, encoded.AsSpan()),
            OcrSource.FromImage(source));
    }

    internal static SKBitmap RenderUpright(SKBitmap bitmap, SKEncodedOrigin origin, int maxEdge)
    {
        int width = bitmap.Width, height = bitmap.Height;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int orientedWidth = swap ? height : width, orientedHeight = swap ? width : height;
        double scale = Math.Min(1d, maxEdge / (double)Math.Max(width, height));
        int previewWidth = Math.Max(1, (int)Math.Round(orientedWidth * scale));
        int previewHeight = Math.Max(1, (int)Math.Round(orientedHeight * scale));
        var preview = new SKBitmap(previewWidth, previewHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(preview);
        canvas.Clear(SKColors.White);
        canvas.Scale(previewWidth / (float)orientedWidth, previewHeight / (float)orientedHeight);
        var orientation = Orientation(origin, width, height);
        canvas.Concat(in orientation);
        using var original = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(original, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        return preview;
    }

    private static SKMatrix Orientation(SKEncodedOrigin origin, int width, int height) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, height, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, height, -1, 0, width, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity
    };

    private const int MAX_INPUT_BYTES = 2 * 1024 * 1024;
    private const int MAX_SOURCE_EDGE = 4096;
    private const int MAX_SOURCE_PIXELS = 4_000_000;
    private const int JPEG_QUALITY = 72;
}
