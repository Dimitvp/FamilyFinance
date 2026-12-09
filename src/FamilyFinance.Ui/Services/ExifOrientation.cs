using System.Buffers.Binary;

namespace FamilyFinance.Ui.Services;

/// <summary>
/// Phones store photos sideways and record the rotation in the EXIF "Orientation" tag; the image decoder ignores it,
/// so receipts would show turned by 90°. Reads just that tag from a JPEG header.
/// </summary>
public static class ExifOrientation
{
    private const ushort OrientationTag = 0x0112;

    /// <summary>Clockwise rotation (0, 90, 180 or 270) that shows the photo upright.</summary>
    public static int RotationDegrees(Stream jpeg)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        return ReadOrientation(jpeg) switch
        {
            3 or 4 => 180,
            5 or 6 => 90,
            7 or 8 => 270,
            _ => 0,
        };
    }

    private static int ReadOrientation(Stream stream)
    {
        Span<byte> marker = stackalloc byte[4];
        if (stream.Read(marker[..2]) != 2 || marker[0] != 0xFF || marker[1] != 0xD8)
        {
            return 1;
        }

        while (stream.Read(marker) == 4 && marker[0] == 0xFF)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(marker[2..]) - 2;
            if (length < 0)
            {
                return 1;
            }

            if (marker[1] != 0xE1)
            {
                stream.Seek(length, SeekOrigin.Current);
                continue;
            }

            var segment = new byte[length];
            return stream.Read(segment) == length ? FromExifSegment(segment) : 1;
        }

        return 1;
    }

    private static int FromExifSegment(ReadOnlySpan<byte> segment)
    {
        if (segment.Length < 14 || !segment[..6].SequenceEqual("Exif\0\0"u8))
        {
            return 1;
        }

        var tiff = segment[6..];
        var littleEndian = tiff[0] == (byte)'I';
        ushort U16(ReadOnlySpan<byte> s) => littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);

        var ifd = (int)U32(tiff[4..]);
        if (ifd + 2 > tiff.Length)
        {
            return 1;
        }

        var count = U16(tiff[ifd..]);
        for (var i = 0; i < count; i++)
        {
            var entry = ifd + 2 + (i * 12);
            if (entry + 12 > tiff.Length)
            {
                break;
            }

            if (U16(tiff[entry..]) == OrientationTag)
            {
                return U16(tiff[(entry + 8)..]);
            }
        }

        return 1;
    }
}
