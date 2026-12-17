using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PDFtoImage;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SkiaSharp;
using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.Exceptions;

namespace SimpleAgent.Tools;

/// <summary>Renders one upright raster and recognizes a bounded excerpt using local English language data.</summary>
public sealed class OcrReader : IOcrReader
{
    /// <summary>Creates a reader using the published English language data.</summary>
    /// <param name="services">The host services supplying the configured engine logger.</param>
    public static IOcrReader Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var logger = services.GetRequiredService<ILogger<OcrReader>>();
        ArgumentNullException.ThrowIfNull(logger);
        return new OcrReader(() => new Engine(Path.Combine(AppContext.BaseDirectory, "tessdata"),
            Language.English, EngineMode.LstmOnly, logger: logger));
    }

    /// <summary>Creates a reader with a fresh native engine for each attempted recognition.</summary>
    /// <param name="createEngine">Creates an engine with the configured language data and logger.</param>
    public OcrReader(Func<Engine> createEngine)
    {
        ArgumentNullException.ThrowIfNull(createEngine);
        _createEngine = createEngine;
    }

    /// <inheritdoc/>
    public string Read(OcrSource source, int page, OcrRegion? region, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (page < 1 || page > source.PageCount)
        {
            throw new FormatException($"Choose a physical page from 1 to {source.PageCount}.");
        }

        token.ThrowIfCancellationRequested();
        try
        {
            byte[] original = source.Bytes.ToArray();
            using var raster = source.IsPdf ? RenderPage(original, page) : DecodeImage(original);
            using var image = SKImage.FromBitmap(raster);
            var bounds = GetBounds(region, image.Width, image.Height);
            using var crop = image.Subset(bounds);
            using var encoded = crop.Encode(SKEncodedImageFormat.Png, LOSSLESS_QUALITY);
            using var pixels = TesseractOCR.Pix.Image.LoadFromMemory(encoded.ToArray());
            token.ThrowIfCancellationRequested();
            using var engine = _createEngine();
            using var recognized = engine.Process(pixels, PageSegMode.SingleBlock);
            string text = recognized.Text;
            token.ThrowIfCancellationRequested();
            string area = region is null ? "full image" : $"crop x={bounds.Left}, y={bounds.Top}";
            string header = $"Page {page}/{source.PageCount} · {area} · {bounds.Width} × {bounds.Height} px";
            return Excerpt(header, text);
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or LoadLibraryException
            or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new InvalidDataException("Unable to load native OCR libraries. Check the README runtime setup.", ex);
        }
        catch (PDFtoImage.Exceptions.PdfException ex)
        {
            throw new InvalidDataException("Unable to render the selected PDF page for OCR.", ex);
        }
        catch (Exception ex) when (ex is TesseractException or LeptonicaException)
        {
            throw new InvalidDataException("Unable to recognize this image with the installed English OCR data.", ex);
        }
    }

    private static SKBitmap RenderPage(byte[] original, int page)
    {
        if (!SupportsPdfRendering())
        {
            throw new NotSupportedException("Local PDF rendering requires Windows, Linux or macOS.");
        }

        var size = Conversion.GetPageSize(original, page - 1);
        if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
        {
            throw new InvalidDataException("The selected PDF page has invalid dimensions.");
        }

        double scale = Math.Min(PIXELS_PER_POINT, MAX_PAGE_EDGE / (double)Math.Max(size.Width, size.Height));
        int width = Math.Max(1, (int)Math.Round(size.Width * scale));
        int height = Math.Max(1, (int)Math.Round(size.Height * scale));
        return Conversion.ToImage(original, page - 1, options: new RenderOptions(Width: width, Height: height));
    }

    [SupportedOSPlatformGuard("windows")]
    [SupportedOSPlatformGuard("linux")]
    [SupportedOSPlatformGuard("macos")]
    private static bool SupportsPdfRendering() =>
        OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    private static SKBitmap DecodeImage(byte[] original)
    {
        using var data = SKData.CreateCopy(original);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Unable to open the OCR image.");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Unable to decode the OCR image.");
        return ImageReader.RenderUpright(bitmap, codec.EncodedOrigin, Math.Max(bitmap.Width, bitmap.Height));
    }

    private static SKRectI GetBounds(OcrRegion? region, int width, int height)
    {
        if (region is null)
        {
            return SKRectI.Create(width, height);
        }

        int right = (int)Math.Ceiling((region.Left + region.Width) * width / (double)OcrRegion.PERCENT);
        int bottom = (int)Math.Ceiling((region.Top + region.Height) * height / (double)OcrRegion.PERCENT);
        return new SKRectI(region.Left * width / OcrRegion.PERCENT, region.Top * height / OcrRegion.PERCENT,
            right, bottom);
    }

    internal static string Excerpt(string header, string text)
    {
        var lines = text.Split(LINE_FEED, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            return $"{header} · 0 lines\nNo printed text recognized.";
        }

        var visible = new List<string>();
        int remaining = MAX_CHARACTERS;
        foreach (string line in lines.Take(MAX_LINES))
        {
            if (remaining <= 0)
            {
                break;
            }

            visible.Add(line[..Math.Min(line.Length, remaining)]);
            remaining -= line.Length + 1;
        }

        bool truncated = visible.Count < lines.Length || visible[^1].Length < lines[visible.Count - 1].Length;
        string suffix = truncated ? " · excerpt clipped" : string.Empty;
        return $"{header} · {visible.Count} line(s){suffix}\n" + string.Join(LINE_FEED, visible);
    }

    private readonly Func<Engine> _createEngine;
    private const char LINE_FEED = '\n';
    private const int PIXELS_PER_POINT = 2;
    private const int MAX_PAGE_EDGE = 2000;
    private const int LOSSLESS_QUALITY = 100;
    private const int MAX_CHARACTERS = 1200;
    private const int MAX_LINES = 12;
}
