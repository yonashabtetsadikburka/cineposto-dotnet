using CinePosto.Domain.Images;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CinePosto.Infrastructure.Tests;

public sealed class BackdropStoreTests
{
    private static readonly Cinema Clarici = CinemaCatalog.Clarici;

    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private const string Image = "https://example.test/backdrop.jpg";

    [Fact]
    public async Task GetFilmsNeedingBackdrop_ListsFilmsWithShowingsAndNoStoredLookup()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Con Orari"), Film("Senza Orari") with { Showings = [] }, Film("Dal Cinema") with { Backdrop = Image });

        Film needing = Assert.Single(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));

        Assert.Equal("Con Orari", needing.Title);
    }

    [Theory]
    [InlineData(Image)]
    [InlineData(null)]
    public async Task SaveBackdrop_StoresTheResult_AlsoWhenNothingWasFound(string? url)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        Film film = Assert.Single(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));

        await db.Store.SaveBackdropAsync(film.Id, url, null, null, Now, CancellationToken.None);

        Assert.Equal(url, (await ReadFilmAsync(db)).Backdrop);
        Assert.Empty(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SaveBackdrop_ThenANewScrape_KeepsTheStoredResult()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, Image, null, null, Now, CancellationToken.None);

        await SaveAsync(db, Film("Nebbia sul Lago"));

        Assert.Equal(Image, (await ReadFilmAsync(db)).Backdrop);
        Assert.Empty(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));
    }

    [Fact]
    public async Task SaveBackdrop_NeverReplacesABackdropFromACinema()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Dal Cinema") with { Backdrop = "https://example.test/from-cinema.jpg" });
        int id = (await ReadFilmAsync(db)).Id;

        await db.Store.SaveBackdropAsync(id, Image, null, null, Now, CancellationToken.None);
        await db.Store.ExpireBackdropsAsync(Now.AddYears(1), CancellationToken.None);

        Assert.Equal("https://example.test/from-cinema.jpg", (await ReadFilmAsync(db)).Backdrop);
    }

    [Fact]
    public async Task ACinemaBackdrop_ReplacesALookedUpOne_AndDoesNotExpire()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, Image, null, null, Now, CancellationToken.None);

        await SaveAsync(db, Film("Nebbia sul Lago") with { Backdrop = "https://example.test/from-cinema.jpg" });
        int expired = await db.Store.ExpireBackdropsAsync(Now.AddYears(1), CancellationToken.None);

        Assert.Equal(0, expired);
        Assert.Equal("https://example.test/from-cinema.jpg", (await ReadFilmAsync(db)).Backdrop);
    }

    [Theory]
    [InlineData(Image)]
    [InlineData(null)]
    public async Task ExpireBackdrops_DeletesOnlyTheResultsOlderThanTheLimit(string? url)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, url, null, null, Now, CancellationToken.None);

        Assert.Equal(0, await db.Store.ExpireBackdropsAsync(Now, CancellationToken.None));
        Assert.Equal(url, (await ReadFilmAsync(db)).Backdrop);

        Assert.Equal(1, await db.Store.ExpireBackdropsAsync(Now.AddSeconds(1), CancellationToken.None));
        Assert.Null((await ReadFilmAsync(db)).Backdrop);
        Assert.Single(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ExpireBackdrops_AlsoDeletesTheResultOfAFilmThatIsNoLongerShown()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, Image, null, null, Now, CancellationToken.None);
        await db.Store.SaveAsync(Clarici, new ScrapeResult(), CancellationToken.None);

        Assert.Equal(1, await db.Store.ExpireBackdropsAsync(Now.AddDays(1), CancellationToken.None));
    }

    [Fact]
    public async Task SaveBackdrop_ForAnUnknownFilm_Throws()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Store.SaveBackdropAsync(999, Image, null, null, Now, CancellationToken.None));
    }

    private const string CataloguePoster = "https://image.tmdb.org/t/p/w500/poster.jpg";

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("https://example.test/small.jpg", "360x530", true)]
    [InlineData("https://example.test/scene.jpg", "1024x576", true)]
    [InlineData("https://example.test/large.jpg", "1000x1500", false)]
    [InlineData("https://example.test/narrow.jpg", "500x1200", false)]
    [InlineData("https://example.test/unknown.jpg", null, false)]
    public async Task Read_ShowsThePosterOfTheCatalogue_WhenThePosterOfTheCinemaIsMissingSmallOrAScene(string? poster, string? size, bool catalogue)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        if (size is not null)
        {
            int[] wh = [.. size.Split('x').Select(int.Parse)];
            await db.Store.SavePosterSizeAsync(poster!, new ImageSize(wh[0], wh[1]), Now, CancellationToken.None);
        }

        await SaveAsync(db, Film("Nebbia sul Lago") with { Poster = poster });
        Film stored = Assert.Single(await db.Store.GetFilmsNeedingBackdropAsync(CancellationToken.None));
        await db.Store.SaveBackdropAsync(stored.Id, Image, CataloguePoster, null, Now, CancellationToken.None);

        string? expected = catalogue ? CataloguePoster : poster;
        Assert.Equal(expected, (await ReadFilmAsync(db)).Poster);
        Assert.Equal(expected, (await db.Store.GetFilmBySlugAsync("nebbia-sul-lago", CancellationToken.None))!.Poster);

        // The poster of the cinema is never replaced: it stays stored (NFR-13).
        FilmEntity row = await db.Context.Films.AsNoTracking().SingleAsync();
        Assert.Equal((poster, CataloguePoster), (row.Poster, row.CataloguePoster));
    }

    [Theory]
    [InlineData("SUCCEDERA QUESTA NOTTE", "Succederà questa notte", "Succederà questa notte")]
    [InlineData("SUCCEDERA QUESTA NOTTE", "Un altro film", "SUCCEDERA QUESTA NOTTE")]
    [InlineData("SUCCEDERA QUESTA NOTTE", null, "SUCCEDERA QUESTA NOTTE")]
    public async Task Read_ShowsTheTitleOfTheCatalogue_OnlyWhenItIsTheSameTitle_AndKeepsBoth(string title, string? catalogue, string expected)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film(title));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, Image, null, catalogue, Now, CancellationToken.None);

        Assert.Equal(expected, (await ReadFilmAsync(db)).Title);
        FilmEntity row = await db.Context.Films.AsNoTracking().SingleAsync();
        Assert.Equal((title, catalogue), (row.Title, row.CatalogueTitle));
        Assert.Equal(expected, (await db.Store.GetFilmBySlugAsync(row.Slug!, CancellationToken.None))!.Title);
    }

    [Fact]
    public async Task Expire_ForgetsTheTitleOfTheCatalogueWithItsLookup()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("SUCCEDERA QUESTA NOTTE"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, null, null, "Succederà questa notte", Now, CancellationToken.None);

        Assert.Equal(1, await db.Store.ExpireBackdropsAsync(Now.AddSeconds(1), CancellationToken.None));

        Assert.Equal("SUCCEDERA QUESTA NOTTE", (await ReadFilmAsync(db)).Title);
        Assert.Null((await db.Context.Films.AsNoTracking().SingleAsync()).CatalogueTitle);
    }

    [Fact]
    public async Task Expire_ForgetsThePosterOfTheCatalogueWithItsLookup()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, null, CataloguePoster, null, Now, CancellationToken.None);
        Assert.Equal(CataloguePoster, (await ReadFilmAsync(db)).Poster);

        Assert.Equal(1, await db.Store.ExpireBackdropsAsync(Now.AddSeconds(1), CancellationToken.None));

        Assert.Null((await ReadFilmAsync(db)).Poster);
        Assert.Null((await db.Context.Films.AsNoTracking().SingleAsync()).CataloguePoster);
    }

    [Fact]
    public async Task ABackdropFromACinema_EndsTheLookup_AndItsPoster()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveAsync(db, Film("Nebbia sul Lago"));
        await db.Store.SaveBackdropAsync((await ReadFilmAsync(db)).Id, Image, CataloguePoster, null, Now, CancellationToken.None);

        await SaveAsync(db, Film("Nebbia sul Lago") with { Backdrop = "https://example.test/cinema-backdrop.jpg" });

        FilmEntity row = await db.Context.Films.AsNoTracking().SingleAsync();
        Assert.Equal(("https://example.test/cinema-backdrop.jpg", null, null), (row.Backdrop, row.BackdropFetchedAtUtc, row.CataloguePoster));
        Assert.Null(row.CatalogueTitle);
    }

    [Fact]
    public async Task Migrate_ForgetsTheLookupsMadeBeforePosters_ButNotABackdropFromACinema()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "lookups.db");
            await using (CinePostoDbContext old = CinePostoDatabase.CreateContext(path))
            {
                Directory.CreateDirectory(directory);
                await old.GetService<IMigrator>().MigrateAsync("20261216011624_AddPosterSizes");
                await old.Database.ExecuteSqlRawAsync(
                    "INSERT INTO films (Title, TitleNormalized, TitleKey, GenresJson, Slug, Backdrop, BackdropFetchedAtUtc) VALUES " +
                    "('Cercato', 'Cercato', 'cercato', '[]', 'cercato', 'https://image.tmdb.org/t/p/w1280/b.jpg', '2026-12-01 10:00:00'), " +
                    "('Non Trovato', 'Non Trovato', 'nontrovato', '[]', 'non-trovato', NULL, '2026-12-01 10:00:00'), " +
                    "('Dal Cinema', 'Dal Cinema', 'dalcinema', '[]', 'dal-cinema', 'https://example.test/cinema.jpg', NULL)");
            }

            await using CinePostoDbContext upgraded = CinePostoDatabase.CreateContext(path);
            await DatabaseInitializer.MigrateAsync(upgraded, CancellationToken.None);

            Assert.Equal(
                [(null, null), (null, null), ("https://example.test/cinema.jpg", null)],
                (await upgraded.Films.AsNoTracking().OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Backdrop, f.BackdropFetchedAtUtc)));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Migrate_ForgetsTheLookupsMadeBeforeTitles_ButNotABackdropFromACinema()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "titles.db");
            await using (CinePostoDbContext old = CinePostoDatabase.CreateContext(path))
            {
                Directory.CreateDirectory(directory);
                await old.GetService<IMigrator>().MigrateAsync("20261216135351_AddCinemaFailureStreak");
                await old.Database.ExecuteSqlRawAsync(
                    "INSERT INTO films (Title, TitleNormalized, TitleKey, GenresJson, Slug, Backdrop, BackdropFetchedAtUtc, CataloguePoster) VALUES " +
                    "('Cercato', 'Cercato', 'cercato', '[]', 'cercato', 'https://image.tmdb.org/t/p/w1280/b.jpg', '2026-12-16 10:00:00', 'https://image.tmdb.org/t/p/w500/p.jpg'), " +
                    "('Dal Cinema', 'Dal Cinema', 'dalcinema', '[]', 'dal-cinema', 'https://example.test/cinema.jpg', NULL, NULL)");
            }

            await using CinePostoDbContext upgraded = CinePostoDatabase.CreateContext(path);
            await DatabaseInitializer.MigrateAsync(upgraded, CancellationToken.None);

            Assert.Equal(
                [(null, null, null, null), ("https://example.test/cinema.jpg", null, null, null)],
                (await upgraded.Films.AsNoTracking().OrderBy(f => f.Id).ToListAsync())
                    .Select(f => (f.Backdrop, f.BackdropFetchedAtUtc, f.CataloguePoster, f.CatalogueTitle)));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Migrate_UpgradesADatabaseOfTheFirstSchema_AndKeepsItsFilms()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "old.db");
            await using (CinePostoDbContext old = CinePostoDatabase.CreateContext(path))
            {
                Directory.CreateDirectory(directory);
                await old.GetService<IMigrator>().MigrateAsync("InitialCreate");
                await old.Database.ExecuteSqlRawAsync(
                    "INSERT INTO films (Title, TitleNormalized, TitleKey, GenresJson) VALUES ('Vecchio', 'Vecchio', 'vecchio', '[]')");
            }

            await using CinePostoDbContext upgraded = CinePostoDatabase.CreateContext(path);
            await DatabaseInitializer.MigrateAsync(upgraded, CancellationToken.None);

            FilmEntity film = await upgraded.Films.AsNoTracking().SingleAsync();
            Assert.Equal("Vecchio", film.Title);
            Assert.Null(film.Backdrop);
            Assert.Null(film.BackdropFetchedAtUtc);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static Task<SaveOutcome> SaveAsync(TestDatabase db, params ScrapedFilm[] films) =>
        db.Store.SaveAsync(Clarici, new ScrapeResult { Films = films }, CancellationToken.None);

    private static async Task<Film> ReadFilmAsync(TestDatabase db) =>
        (await db.Store.GetFilmsAsync(null, CancellationToken.None)) is [Film film]
            ? film
            : await ReadWithoutShowingsAsync(db);

    // A film without showings is not listed by the reader, so it is read from its table.
    private static async Task<Film> ReadWithoutShowingsAsync(TestDatabase db)
    {
        FilmEntity row = await db.Context.Films.AsNoTracking().SingleAsync();
        return new Film { Id = row.Id, Title = row.Title, TitleNormalized = row.TitleNormalized, Backdrop = row.Backdrop };
    }

    private static ScrapedFilm Film(string title) => new()
    {
        Title = title,
        TitleNormalized = title,
        Showings = [new ScrapedShowing { CinemaSlug = Clarici.Slug, Date = new DateOnly(2026, 11, 27), Times = [new TimeOnly(18, 0)] }],
    };
}
