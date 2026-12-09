using SkiaSharp;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// A receipt photo made ready to send: turned upright (phones record the rotation instead of rotating the pixels)
/// and, when large, scaled so its long side is at most <see cref="MaxSide"/> px and saved as JPEG. That keeps it
/// under every provider's size limit while the print stays readable.
/// </summary>
public static class ReceiptPhoto
{
    public const int MaxSide = 2400;

    public static readonly IReadOnlyList<string> Extensions = ["jpg", "jpeg", "png", "webp"];

    public static (byte[] Bytes, string MediaType) Prepare(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidOperationException("Файлът не е снимка, която може да се отвори.");
        using var decoded = SKBitmap.Decode(codec);
        using var upright = Upright(decoded, codec.EncodedOrigin);
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(upright.Width, upright.Height));
        using var sized = scale < 1.0
            ? upright.Resize(new SKImageInfo((int)(upright.Width * scale), (int)(upright.Height * scale)), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : upright.Copy();
        using var image = SKImage.FromBitmap(sized);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return (jpeg.ToArray(), "image/jpeg");
    }

    private static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        var (degrees, swaps) = origin switch
        {
            SKEncodedOrigin.RightTop => (90, true),
            SKEncodedOrigin.BottomRight => (180, false),
            SKEncodedOrigin.LeftBottom => (270, true),
            _ => (0, false),
        };
        if (degrees == 0)
        {
            return source.Copy();
        }

        var rotated = new SKBitmap(swaps ? source.Height : source.Width, swaps ? source.Width : source.Height);
        using var canvas = new SKCanvas(rotated);
        canvas.Translate(rotated.Width / 2f, rotated.Height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return rotated;
    }
}
