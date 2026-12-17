using System.Security.Cryptography;

namespace CinePosto.Domain.Images;

/// <summary>
/// An image file kept by CinePosto, so that the pages never load an image from another site. Its key is the SHA-256 of
/// its bytes: the same image has the same key, and a changed image a new one.
/// </summary>
public sealed record StoredImage(string Key, string ContentType, byte[] Bytes);

/// <summary>What an image file is: its format, read from its bytes, and its key.</summary>
public static class ImageFile
{
    /// <summary>The largest file that is kept. A poster is far smaller.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>
    /// The media type of a JPEG, PNG, GIF, WebP or AVIF file whose size can be read, which every browser can show. Null for
    /// anything else, whatever the site said it was.
    /// </summary>
    public static string? ContentTypeOf(ReadOnlySpan<byte> bytes)
    {
        if (!ImageSize.TryRead(bytes[..Math.Min(bytes.Length, ImageSize.HeaderLength)], out _))
        {
            return null;
        }

        return bytes switch
        {
            [0xFF, 0xD8, ..] => "image/jpeg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
            [(byte)'G', (byte)'I', (byte)'F', ..] => "image/gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "image/webp",
            [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f' or (byte)'s', ..] => "image/avif",
            _ => null,
        };
    }

    /// <summary>The key of an image: the SHA-256 of its bytes, in 64 lowercase hexadecimal digits.</summary>
    public static string KeyOf(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>True for a key as <see cref="KeyOf"/> writes it, and nothing else.</summary>
    public static bool IsKey(string? text) =>
        text is { Length: 64 } && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>The kept image of a file, or null when it is not an image that is kept.</summary>
    public static StoredImage? From(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return bytes.Length is > 0 and <= MaxBytes && ContentTypeOf(bytes) is string type ? new StoredImage(KeyOf(bytes), type, bytes) : null;
    }
}
