namespace FamilyFinance.Application.Brochures;

/// <summary>A rectangle on the page, measured from its top left corner.</summary>
public readonly record struct TextBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public TextBox Union(TextBox other) =>
        new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    /// <summary>The shortest distance between the two edges; 0 when they touch or overlap.</summary>
    public double GapTo(TextBox other)
    {
        var dx = Math.Max(0, Math.Max(Left, other.Left) - Math.Min(Right, other.Right));
        var dy = Math.Max(0, Math.Max(Top, other.Top) - Math.Min(Bottom, other.Bottom));
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>How much the two overlap side to side (negative: how far apart they are).</summary>
    public double HorizontalOverlap(TextBox other) => Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
}

/// <summary>A run of text in one font size, as the PDF places it ("1", ".49", "Печено пиле").</summary>
public sealed record TextPiece(string Text, TextBox Box, double Size);

/// <summary>The pieces that stand on one line, left to right.</summary>
public sealed record TextLine(IReadOnlyList<TextPiece> Pieces)
{
    public string Text => string.Join(' ', Pieces.Select(p => p.Text));

    public TextBox Box => Pieces.Select(p => p.Box).Aggregate((a, b) => a.Union(b));

    public double Size => Pieces.Max(p => p.Size);
}

/// <summary>The text of one PDF page with where each line stands.</summary>
public sealed record PageText(int Number, IReadOnlyList<TextLine> Lines);
