using FamilyFinance.Application.Brochures;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace FamilyFinance.Infrastructure.Brochures;

/// <summary>
/// Reads where each text stands on the pages of a brochure PDF (PdfPig). Letters next to each other in one size make a
/// piece ("Печено", ".49"); pieces on one line close to each other make a line.
/// </summary>
public sealed class PdfPigPageReader : IPdfPageReader
{
    /// <summary>A gap wider than this (in letter sizes) starts a new piece or puts a space in it.</summary>
    private const double PieceGap = 0.35;
    private const double WordGap = 0.15;

    /// <summary>Pieces this far apart on one line are two texts (two columns), not one line.</summary>
    private const double LineGap = 1.0;

    /// <summary>Pieces on one line differ in size by less than this ("Акция" next to "Прясна" yes, a price next to a name no).</summary>
    private const double LineSizes = 1.6;

    public IReadOnlyList<PageText> Read(string file)
    {
        try
        {
            using var document = PdfDocument.Open(file);
            return document.GetPages().Select(page => new PageText(page.Number, Lines(Pieces(page)))).ToList();
        }
        catch (UglyToad.PdfPig.Core.PdfDocumentFormatException ex)
        {
            throw new InvalidDataException($"The brochure is not a PDF that can be read: {ex.Message}", ex);
        }
    }

    private static List<TextPiece> Pieces(Page page)
    {
        var pieces = new List<TextPiece>();
        var text = new System.Text.StringBuilder();
        TextBox box = default;
        Letter? last = null;
        foreach (var letter in page.Letters)
        {
            if (string.IsNullOrWhiteSpace(letter.Value))
            {
                continue;
            }

            var size = Size(letter);
            var at = Box(letter, page.Height);
            if (last is not null)
            {
                var lastSize = Size(last);
                var gap = Gap(last, letter);
                var sameRun = Math.Abs(size - lastSize) <= lastSize * 0.15
                    && Math.Abs(at.Bottom - box.Bottom) < lastSize * 0.3
                    && gap > -lastSize * 0.3 && gap < lastSize * PieceGap;
                if (sameRun)
                {
                    if (gap > lastSize * WordGap)
                    {
                        text.Append(' ');
                    }

                    text.Append(letter.Value);
                    box = box.Union(at);
                    last = letter;
                    continue;
                }

                pieces.Add(new TextPiece(text.ToString(), box, lastSize));
                text.Clear();
            }

            text.Append(letter.Value);
            box = at;
            last = letter;
        }

        if (last is not null)
        {
            pieces.Add(new TextPiece(text.ToString(), box, Size(last)));
        }

        return pieces;
    }

    private static List<TextLine> Lines(List<TextPiece> pieces)
    {
        var lines = new List<List<TextPiece>>();
        foreach (var piece in pieces.OrderBy(p => p.Box.Top).ThenBy(p => p.Box.Left))
        {
            var line = lines.FirstOrDefault(l => l[^1] is var end
                && Math.Abs(Middle(end.Box) - Middle(piece.Box)) < Math.Min(end.Box.Height, piece.Box.Height) * 0.5
                && SimilarSize(end, piece)
                && piece.Box.Left - end.Box.Right is var gap && gap > -end.Size * 0.3 && gap < Math.Max(end.Size, piece.Size) * LineGap);
            if (line is null)
            {
                lines.Add([piece]);
            }
            else
            {
                line.Add(piece);
            }
        }

        return lines.Select(l => new TextLine(l)).ToList();
    }

    /// <summary>
    /// The room between two letters, measured from where the first one's advance ends: the drawn outlines of narrow
    /// digits ("1") leave room around them that is no space.
    /// </summary>
    private static double Gap(Letter before, Letter letter) => letter.StartBaseLine.X - before.EndBaseLine.X;

    /// <summary>A big price and the small product name printed after it on the same row ("3.65€ Портокали") are two texts.</summary>
    private static bool SimilarSize(TextPiece a, TextPiece b) => Math.Max(a.Size, b.Size) < Math.Min(a.Size, b.Size) * LineSizes;

    private static double Middle(TextBox box) => (box.Top + box.Bottom) / 2;

    /// <summary>The printed size: the font size scaled by how the text is drawn.</summary>
    private static double Size(Letter letter) => letter.PointSize > 0 ? letter.PointSize : letter.BoundingBox.Height;

    private static TextBox Box(Letter letter, double pageHeight)
    {
        var r = letter.BoundingBox;
        return new TextBox(r.Left, pageHeight - r.Top, r.Right, pageHeight - r.Bottom);
    }
}
