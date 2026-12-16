using CinePosto.Domain.Images;

namespace CinePosto.Domain.Tests.Images;

/// <summary>
/// The images in <c>Images/Fixtures</c> are plain coloured rectangles of a few pixels, made with Pillow for these tests.
/// </summary>
public class ImageSizeTests
{
    [Theory]
    [InlineData("poster_20x30.jpg", 20, 30)]
    [InlineData("poster_21x31_progressive.jpg", 21, 31)]
    [InlineData("poster_40x60.png", 40, 60)]
    [InlineData("landscape_30x20.gif", 30, 20)]
    [InlineData("poster_24x36_lossy.webp", 24, 36)]
    [InlineData("poster_25x37_lossless.webp", 25, 37)]
    [InlineData("poster_26x38_alpha.webp", 26, 38)]
    [InlineData("poster_32x48.avif", 32, 48)]
    public void TryRead_ReadsTheSizeOfEachFormat(string file, int width, int height)
    {
        Assert.True(ImageSize.TryRead(Read(file), out ImageSize size));
        Assert.Equal(new ImageSize(width, height), size);
    }

    [Fact]
    public void TryRead_APageThatIsNotAnImage_IsNotRead()
    {
        Assert.False(ImageSize.TryRead(Read("not_an_image.html"), out _));
    }

    // The size ends at byte 10 of a GIF, 24 of a PNG and 30 of a WebP; later in a JPEG and an AVIF.
    [Theory]
    [InlineData("poster_20x30.jpg", 100)]
    [InlineData("poster_40x60.png", 24)]
    [InlineData("landscape_30x20.gif", 10)]
    [InlineData("poster_24x36_lossy.webp", 30)]
    [InlineData("poster_26x38_alpha.webp", 30)]
    [InlineData("poster_32x48.avif", 60)]
    public void TryRead_TheStartOfAFileCutBeforeTheSize_IsNotRead(string file, int sizeEnd)
    {
        byte[] bytes = Read(file);
        for (int length = 0; length < sizeEnd; length++)
        {
            Assert.False(ImageSize.TryRead(bytes.AsSpan(0, length), out _));
        }
    }

    [Fact]
    public void TryRead_AJpegWithABrokenSegment_IsNotRead()
    {
        Assert.False(ImageSize.TryRead([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x00, 0xFF, 0xC0], out _));
        Assert.False(ImageSize.TryRead([0xFF, 0xD8, 0x12, 0x34, 0x56, 0x78], out _));
    }

    [Fact]
    public void TryRead_AnImageWithoutPixels_IsNotRead()
    {
        byte[] gif = [.. "GIF89a"u8, 0, 0, 10, 0];
        Assert.False(ImageSize.TryRead(gif, out _));
    }

    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Fixtures", file));
}
