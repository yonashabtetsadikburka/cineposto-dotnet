using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Tests;

public sealed class TrailerStoreTests
{
    private static readonly Cinema Clarici = CinemaCatalog.Clarici;

    private static readonly DateTimeOffset Now = new(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);

    private const string Key = "dQw4w9WgXcQ";

    [Fact]
    public async Task GetFilmsToCheckTrailer_ListsFilmsWithShowingsNeverCheckedOrCheckedBefore()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Con Orari"), Film("Senza Orari") with { Showings = [] });

        Film film = Assert.Single(await db.Store.GetFilmsToCheckTrailerAsync(Now, CancellationToken.None));
        Assert.Equal("Con Orari", film.Title);

        await db.Store.SaveTrailerAsync(film.Id, Key, "it", null, null, Now, CancellationToken.None);
        Assert.Empty(await db.Store.GetFilmsToCheckTrailerAsync(Now, CancellationToken.None));
        Assert.Single(await db.Store.GetFilmsToCheckTrailerAsync(Now.AddHours(1), CancellationToken.None));
    }

    [Fact]
    public async Task SaveTrailer_IsReadWithTheFilm_AndANoneDeletesIt()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        int id = (await ReadFilmAsync(db)).Id;

        await db.Store.SaveTrailerAsync(id, Key, "it", null, null, Now, CancellationToken.None);
        Film film = await ReadFilmAsync(db);
        Assert.Equal((Key, "it"), (film.TrailerKey, film.TrailerLanguage));

        await db.Store.SaveTrailerAsync(id, null, null, null, null, Now.AddDays(1), CancellationToken.None);
        film = await ReadFilmAsync(db);
        Assert.Equal((null, null), (film.TrailerKey, film.TrailerLanguage));
    }

    [Theory]
    [InlineData("short", "it")]
    [InlineData("dQw4w9WgXcQ&x", "it")]
    [InlineData("dQw4w9WgXc/", "it")]
    [InlineData(Key, "fr")]
    [InlineData(Key, null)]
    public async Task SaveTrailer_KeepsNothingThatIsNotAYouTubeIdInItalianOrEnglish(string key, string? language)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        int id = (await ReadFilmAsync(db)).Id;

        await db.Store.SaveTrailerAsync(id, key, language, null, null, Now, CancellationToken.None);

        Assert.Null((await ReadFilmAsync(db)).TrailerKey);
    }

    [Fact]
    public async Task ExpireTrailers_DeletesThoseNotConfirmedSince_AndKeepsTheOthers()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Vecchio"), Film("Nuovo"));
        FilmEntity[] rows = await db.Context.Films.AsNoTracking().OrderBy(f => f.Title).ToArrayAsync();
        int nuovo = rows[0].Id;
        int vecchio = rows[1].Id;
        await db.Store.SaveTrailerAsync(vecchio, Key, "en", null, null, Now.AddDays(-31), CancellationToken.None);
        await db.Store.SaveTrailerAsync(nuovo, Key, "it", null, null, Now.AddDays(-1), CancellationToken.None);

        int expired = await db.Store.ExpireTrailersAsync(Now.AddDays(-30), CancellationToken.None);

        Assert.Equal(1, expired);
        db.Context.ChangeTracker.Clear();
        Assert.Null((await db.Context.Films.AsNoTracking().SingleAsync(f => f.Id == vecchio)).TrailerKey);
        Assert.Equal(Key, (await db.Context.Films.AsNoTracking().SingleAsync(f => f.Id == nuovo)).TrailerKey);
    }

    [Fact]
    public async Task SaveTrailer_KeepsTheSynopsisOfTheCatalogueApart_AndANoneDeletesIt()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago") with { Description = "La trama del cinema." });
        int id = (await ReadFilmAsync(db)).Id;

        await db.Store.SaveTrailerAsync(id, null, null, 42, "  La trama del catalogo.  ", Now, CancellationToken.None);
        Film film = await ReadFilmAsync(db);
        Assert.Equal(("La trama del cinema.", "La trama del catalogo."), (film.Description, film.CatalogueDescription));

        await db.Store.SaveTrailerAsync(id, null, null, 42, " ", Now.AddDays(1), CancellationToken.None);
        film = await ReadFilmAsync(db);
        Assert.Equal(("La trama del cinema.", null), (film.Description, film.CatalogueDescription));
    }

    [Fact]
    public async Task ExpireTrailers_DeletesTheSynopsesOfTheCatalogueNotConfirmedSince_AndKeepsTheOthers()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Vecchio"), Film("Nuovo"));
        FilmEntity[] rows = await db.Context.Films.AsNoTracking().OrderBy(f => f.Title).ToArrayAsync();
        int nuovo = rows[0].Id;
        int vecchio = rows[1].Id;
        await db.Store.SaveTrailerAsync(vecchio, null, null, 1, "Trama vecchia.", Now.AddDays(-31), CancellationToken.None);
        await db.Store.SaveTrailerAsync(nuovo, null, null, 2, "Trama nuova.", Now.AddDays(-1), CancellationToken.None);

        int expired = await db.Store.ExpireTrailersAsync(Now.AddDays(-30), CancellationToken.None);

        // The count is of the trailers, and neither film has one.
        Assert.Equal(0, expired);
        db.Context.ChangeTracker.Clear();
        Assert.Null((await db.Context.Films.AsNoTracking().SingleAsync(f => f.Id == vecchio)).CatalogueDescription);
        Assert.Equal("Trama nuova.", (await db.Context.Films.AsNoTracking().SingleAsync(f => f.Id == nuovo)).CatalogueDescription);
    }

    [Fact]
    public async Task ANewScrape_KeepsTheSynopsisOfTheCatalogue()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveTrailerAsync((await ReadFilmAsync(db)).Id, null, null, 42, "La trama del catalogo.", Now, CancellationToken.None);

        await SaveAsync(db, Film("Nebbia sul Lago"));

        Assert.Equal("La trama del catalogo.", (await ReadFilmAsync(db)).CatalogueDescription);
    }

    [Fact]
    public async Task ANewScrape_KeepsTheTrailer()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveTrailerAsync((await ReadFilmAsync(db)).Id, Key, "it", null, null, Now, CancellationToken.None);

        await SaveAsync(db, Film("Nebbia sul Lago"));

        Assert.Equal(Key, (await ReadFilmAsync(db)).TrailerKey);
    }

    private static Task<SaveOutcome> SaveAsync(TestDatabase db, params ScrapedFilm[] films) =>
        db.Store.SaveAsync(Clarici, new ScrapeResult { Films = films }, CancellationToken.None);

    private static async Task<Film> ReadFilmAsync(TestDatabase db) =>
        Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));

    private static ScrapedFilm Film(string title) => new()
    {
        Title = title,
        TitleNormalized = title,
        Showings = [new ScrapedShowing { CinemaSlug = Clarici.Slug, Date = new DateOnly(2026, 11, 27), Times = [new TimeOnly(18, 0)] }],
    };
}
