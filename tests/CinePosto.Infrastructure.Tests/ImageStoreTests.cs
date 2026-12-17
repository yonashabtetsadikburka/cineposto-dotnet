using CinePosto.Domain.Images;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Tests;

/// <summary>The kept copies of the images of the films (table <c>images</c>).</summary>
public sealed class ImageStoreTests
{
    private const string PosterUrl = "https://www.cinema.example.test/locandine/nebbia.jpg";
    private const string BackdropUrl = "https://image.tmdb.org/t/p/w1280/nebbia.jpg";

    private static readonly Cinema Clarici = CinemaCatalog.Clarici;

    private static readonly DateTimeOffset Now = new(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

    private static readonly StoredImage Poster = Image(1);
    private static readonly StoredImage Backdrop = Image(2);

    [Fact]
    public async Task ImagesToFetch_AreThoseOfFilmsWithShowings_NotKeptOrTooOld()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Con Orari", PosterUrl), Film("Senza Orari", "https://www.cinema.example.test/vecchio.jpg") with { Showings = [] });

        Assert.Equal([PosterUrl], await ToFetchAsync(db));

        await db.Store.SaveImageAsync(PosterUrl, Poster, Now.AddDays(-89), CancellationToken.None);
        Assert.Empty(await ToFetchAsync(db));

        // Kept more than 90 days ago: downloaded again.
        await db.Store.SaveImageAsync(PosterUrl, Poster, Now.AddDays(-91), CancellationToken.None);
        Assert.Equal([PosterUrl], await ToFetchAsync(db));
    }

    [Fact]
    public async Task AnUnreadableImage_IsAskedAgainOnlyAfterAMonth()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia", PosterUrl));

        await db.Store.SaveImageAsync(PosterUrl, null, Now.AddDays(-29), CancellationToken.None);
        Assert.Empty(await ToFetchAsync(db));

        await db.Store.SaveImageAsync(PosterUrl, null, Now.AddDays(-31), CancellationToken.None);
        Assert.Equal([PosterUrl], await ToFetchAsync(db));
    }

    [Fact]
    public async Task AKeptImage_IsGivenWithItsFilm_AndReadByItsKey()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia", PosterUrl));
        Film film = await ReadFilmAsync(db);
        await db.Store.SaveBackdropAsync(film.Id, BackdropUrl, null, null, Now, CancellationToken.None);
        Assert.Equal((null, null), (film.PosterImage, film.BackdropImage));

        await db.Store.SaveImageAsync(PosterUrl, Poster, Now, CancellationToken.None);
        await db.Store.SaveImageAsync(BackdropUrl, Backdrop, Now, CancellationToken.None);

        film = await ReadFilmAsync(db);
        Assert.Equal((Poster.Key, Backdrop.Key), (film.PosterImage, film.BackdropImage));
        Assert.Equal(Poster.Key, (await db.Store.GetFilmBySlugAsync(film.Slug, CancellationToken.None))!.PosterImage);
        StoredImage? read = await db.Store.GetImageAsync(Poster.Key, CancellationToken.None);
        Assert.Equal(Poster.ContentType, read?.ContentType);
        Assert.Equal(Poster.Bytes, read?.Bytes);
    }

    [Fact]
    public async Task WithoutACopyOfThePosterChosen_TheCopyOfTheOtherPosterIsGiven()
    {
        // The poster of the cinemas is kept as the one to show, but only the poster of the catalogue has a copy (the
        // images of the facts-only sources are never downloaded).
        const string catalogue = "https://image.tmdb.org/t/p/w500/nebbia.jpg";
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia", PosterUrl));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, null, catalogue, null, Now, CancellationToken.None);
        await db.Store.SaveImageAsync(catalogue, Poster, Now, CancellationToken.None);

        Film film = await ReadFilmAsync(db);

        Assert.Equal(Poster.Key, film.PosterImage);
    }

    [Fact]
    public async Task AnImageThatIsNoLongerThere_LosesItsCopy()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia", PosterUrl));
        await db.Store.SaveImageAsync(PosterUrl, Poster, Now.AddDays(-91), CancellationToken.None);

        await db.Store.SaveImageAsync(PosterUrl, null, Now, CancellationToken.None);

        Assert.Null((await ReadFilmAsync(db)).PosterImage);
        Assert.Null(await db.Store.GetImageAsync(Poster.Key, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-key")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task AKeyThatIsNotKept_GivesNothing(string key)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        Assert.Null(await db.Store.GetImageAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task Purge_DeletesTheCopiesNoFilmUses_AndThoseKeptTooLong()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia", PosterUrl), Film("Faro", "https://www.cinema.example.test/faro.jpg"));
        await db.Store.SaveImageAsync(PosterUrl, Poster, Now.AddDays(-10), CancellationToken.None);
        await db.Store.SaveImageAsync("https://www.cinema.example.test/faro.jpg", Image(3), Now.AddDays(-181), CancellationToken.None);
        await db.Store.SaveImageAsync("https://www.cinema.example.test/dimenticato.jpg", Image(4), Now, CancellationToken.None);

        int purged = await db.Store.PurgeImagesAsync(Now.AddDays(-180), CancellationToken.None);

        Assert.Equal(2, purged);
        db.Context.ChangeTracker.Clear();
        Assert.Equal([PosterUrl], await db.Context.Images.AsNoTracking().Select(i => i.Url).ToListAsync());
    }

    private static Task<IReadOnlyList<string>> ToFetchAsync(TestDatabase db) =>
        db.Store.GetImagesToFetchAsync(Now.AddDays(-90), Now.AddDays(-30), CancellationToken.None);

    // A different file each time: the key is the hash of the bytes.
    private static StoredImage Image(byte seed)
    {
        byte[] bytes = [0x89, (byte)'P', (byte)'N', (byte)'G', seed];
        return new StoredImage(ImageFile.KeyOf(bytes), "image/png", bytes);
    }

    private static Task<SaveOutcome> SaveAsync(TestDatabase db, params ScrapedFilm[] films) =>
        db.Store.SaveAsync(Clarici, new ScrapeResult { Films = films }, CancellationToken.None);

    private static async Task<Film> ReadFilmAsync(TestDatabase db) =>
        Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));

    private static ScrapedFilm Film(string title, string poster) => new()
    {
        Title = title,
        TitleNormalized = title,
        Poster = poster,
        Showings = [new ScrapedShowing { CinemaSlug = Clarici.Slug, Date = new DateOnly(2026, 12, 17), Times = [new TimeOnly(18, 0)] }],
    };
}
