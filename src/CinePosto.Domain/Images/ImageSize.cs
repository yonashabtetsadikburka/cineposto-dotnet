using System.Buffers.Binary;

namespace CinePosto.Domain.Images;

/// <summary>The width and height of an image, in pixels.</summary>
public readonly record struct ImageSize(int Width, int Height)
{
    /// <summary>How many bytes from the start of a file are enough to find its size.</summary>
    public const int HeaderLength = 64 * 1024;

    /// <summary>
    /// Reads the size written at the start of a JPEG, PNG, GIF, WebP or AVIF file. Returns false when the bytes are not
    /// one of these formats, or end before the size.
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte> header, out ImageSize size)
    {
        size = default;
        (int width, int height) = header switch
        {
            [0xFF, 0xD8, ..] => Jpeg(header),
            [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => Png(header),
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7' or (byte)'9', (byte)'a', ..] => Gif(header),
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => WebP(header),
            [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', ..] => Heif(header),
            _ => (0, 0),
        };

        if (width <= 0 || height <= 0)
        {
            return false;
        }

        size = new ImageSize(width, height);
        return true;
    }

    // Segments up to the first "start of frame" (SOF0 to SOF15, except DHT, JPG and DAC, which share the range).
    private static (int, int) Jpeg(ReadOnlySpan<byte> data)
    {
        int i = 2;
        while (i + 3 < data.Length)
        {
            if (data[i] != 0xFF)
            {
                return (0, 0);
            }

            byte marker = data[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD8))
            {
                i += 2;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                return i + 9 <= data.Length
                    ? (BinaryPrimitives.ReadUInt16BigEndian(data[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(data[(i + 5)..]))
                    : (0, 0);
            }

            if (length < 2)
            {
                return (0, 0);
            }

            i += 2 + length;
        }

        return (0, 0);
    }

    private static (int, int) Png(ReadOnlySpan<byte> data) =>
        data.Length >= 24 && data[12..16].SequenceEqual("IHDR"u8)
            ? (Int(BinaryPrimitives.ReadUInt32BigEndian(data[16..])), Int(BinaryPrimitives.ReadUInt32BigEndian(data[20..])))
            : (0, 0);

    private static (int, int) Gif(ReadOnlySpan<byte> data) =>
        data.Length >= 10 ? (BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[8..])) : (0, 0);

    private static (int, int) WebP(ReadOnlySpan<byte> data)
    {
        if (data.Length < 30)
        {
            return (0, 0);
        }

        ReadOnlySpan<byte> chunk = data[12..16];
        if (chunk.SequenceEqual("VP8 "u8) && data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
        {
            return (BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF);
        }

        if (chunk.SequenceEqual("VP8L"u8) && data[20] == 0x2F)
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
            return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            return (UInt24(data[24..]) + 1, UInt24(data[27..]) + 1);
        }

        return (0, 0);
    }

    // AVIF and HEIF: the "ispe" properties of the images; the largest one is the picture, the others are thumbnails.
    private static (int, int) Heif(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || !(data[8..12].SequenceEqual("avif"u8) || data[8..12].SequenceEqual("avis"u8)
            || data[8..12].SequenceEqual("heic"u8) || data[8..12].SequenceEqual("mif1"u8)))
        {
            return (0, 0);
        }

        (int Width, int Height) best = (0, 0);
        int from = 0;
        while (from < data.Length)
        {
            int found = data[from..].IndexOf("ispe"u8);
            if (found < 0)
            {
                break;
            }

            int at = from + found + 4 + 4;
            if (at + 8 > data.Length)
            {
                break;
            }

            (int width, int height) = (Int(BinaryPrimitives.ReadUInt32BigEndian(data[at..])), Int(BinaryPrimitives.ReadUInt32BigEndian(data[(at + 4)..])));
            if ((long)width * height > (long)best.Width * best.Height)
            {
                best = (width, height);
            }

            from = at;
        }

        return best;
    }

    private static int UInt24(ReadOnlySpan<byte> data) => data[0] | (data[1] << 8) | (data[2] << 16);

    private static int Int(uint value) => value > int.MaxValue ? 0 : (int)value;
}
