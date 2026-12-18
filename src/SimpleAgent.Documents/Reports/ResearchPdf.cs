using SimpleAgent.Models.Documents;
using SkiaSharp;

namespace SimpleAgent.Tools;

/// <summary>Paginates text to A4, measuring the selected font before each line break.</summary>
internal static class ResearchPdf
{
    internal static void Write(Stream output, IReadOnlyList<ReportParagraph> paragraphs)
    {
        using var document = SKDocument.CreatePdf(output);
        using var face = SKTypeface.FromFamilyName("Segoe UI");
        using var title = new SKFont(face, TITLE);
        using var body = new SKFont(face, BODY);
        using var ink = new SKPaint { IsAntialias = true };
        var canvas = document.BeginPage(WIDTH, HEIGHT);
        float y = MARGIN;
        foreach (var block in paragraphs)
        {
            var font = block.Heading ? title : body;
            ink.Color = block.Heading ? SKColors.Teal : SKColors.Black;
            float height = font.Size * LEADING;
            foreach (string line in ResearchDocument.Lines(block.Text))
            {
                int offset = 0;
                while (offset < line.Length)
                {
                    if (y + height > HEIGHT - MARGIN)
                    {
                        document.EndPage();
                        canvas = document.BeginPage(WIDTH, HEIGHT);
                        y = MARGIN;
                    }
                    int count = TakeLine(font, line, offset, ink);
                    y += height;
                    canvas.DrawText(line.Substring(offset, count), MARGIN, y, SKTextAlign.Left, font, ink);
                    offset += count;
                }
            }
            y += GAP;
        }
        document.EndPage();
        document.Close();
    }

    private static int TakeLine(SKFont font, string line, int offset, SKPaint ink)
    {
        const int probe = 512;
        string part = line.Substring(offset, Math.Min(probe, line.Length - offset));
        int count = (int)font.BreakText(part, WIDTH - MARGIN - MARGIN, ink);
        if (count == 0)
        {
            throw new InvalidDataException("A text run cannot fit on a PDF page.");
        }
        if (offset + count < line.Length)
        {
            const char space = ' ';
            int boundary = part.LastIndexOf(space, count - 1);
            if (boundary > 0)
            {
                return boundary + 1;
            }
            if (count > 1 && char.IsHighSurrogate(part[count - 1]))
            {
                count--;
            }
        }
        return count;
    }

    private const float WIDTH = 595;
    private const float HEIGHT = 842;
    private const float MARGIN = 48;
    private const float TITLE = 16;
    private const float BODY = 11;
    private const float GAP = 7;
    private const float LEADING = 1.4f;
}
