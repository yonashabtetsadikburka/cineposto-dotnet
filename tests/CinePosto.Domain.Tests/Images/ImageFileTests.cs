using System.Text;
using CinePosto.Domain.Images;

namespace CinePosto.Domain.Tests.Images;

/// <summary>Which files are kept, and their keys. The files are those of <see cref="ImageSizeTests"/>.</summary>
public class ImageFileTests
{
    [Theory]
    [InlineData("poster_20x30.jpg", "image/jpeg")]
    [InlineData("poster_21x31_progressive.jpg", "image/jpeg")]
    [InlineData("poster_40x60.png", "image/png")]
    [InlineData("landscape_30x20.gif", "image/gif")]
    [InlineData("poster_24x36_lossy.webp", "image/webp")]
    [InlineData("poster_26x38_alpha.webp", "image/webp")]
    [InlineData("poster_32x48.avif", "image/avif")]
    public void TheFormat_IsReadFromTheBytes(string file, string type)
    {
        Assert.Equal(type, ImageFile.ContentTypeOf(Read(file)));
    }

    [Fact]
    public void APage_ACutImage_AndAnHeicImage_AreNotKept()
    {
        Assert.Null(ImageFile.ContentTypeOf(Read("not_an_image.html")));
        Assert.Null(ImageFile.ContentTypeOf(Read("poster_40x60.png").AsSpan(0, 20)));
        Assert.Null(ImageFile.ContentTypeOf([]));

        // The same file declared as HEIC, which most browsers cannot show.
        byte[] heic = Read("poster_32x48.avif");
        "heic"u8.CopyTo(heic.AsSpan(8));
        Assert.Null(ImageFile.ContentTypeOf(heic));
    }

    [Fact]
    public void TheKey_IsTheSha256OfTheBytes()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ImageFile.KeyOf(Encoding.ASCII.GetBytes("abc")));
        Assert.True(ImageFile.IsKey(ImageFile.KeyOf(Read("poster_20x30.jpg"))));
    }

    [Theory]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", true)]
    [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", false)]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015a", false)]
    [InlineData("../../../../etc/passwd/../../../../../../../../../../../../../", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyAKeyAsWritten_IsAKey(string? text, bool isKey)
    {
        Assert.Equal(isKey, ImageFile.IsKey(text));
    }

    [Fact]
    public void From_KeepsTheBytesAsTheyAre_WithTheirKeyAndType()
    {
        byte[] bytes = Read("poster_40x60.png");

        StoredImage? image = ImageFile.From(bytes);

        Assert.NotNull(image);
        Assert.Same(bytes, image.Bytes);
        Assert.Equal(ImageFile.KeyOf(bytes), image.Key);
        Assert.Equal("image/png", image.ContentType);
    }

    [Fact]
    public void From_AFileTooLarge_IsNotKept()
    {
        byte[] png = Read("poster_40x60.png");
        byte[] large = new byte[ImageFile.MaxBytes + 1];
        png.CopyTo(large, 0);

        Assert.Null(ImageFile.From(large));
        Assert.NotNull(ImageFile.From(large[..ImageFile.MaxBytes]));
    }

    private static byte[] Read(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "Fixtures", file));
}
