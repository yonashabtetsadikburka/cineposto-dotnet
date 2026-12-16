using System.Globalization;
using CinePosto.Domain.Images;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CinePosto.Infrastructure.Tests;

public sealed class SqliteShowtimeStoreTests
{
    private static readonly Cinema Clarici = CinemaCatalog.Clarici;

    private static readonly Cinema Other = new()
    {
        Slug = "other-cinema",
        Name = "Other Cinema",
        City = "Perugia",
        Address = "Via Esempio 1",
        Latitude = 43.1,
        Longitude = 12.4,
    };

    private static readonly DateOnly Day = new(2026, 9, 22);

    [Fact]
    public async Task Migrate_CreatesAnEmptySchemaOnANewFile()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        DatasetInfo info = await db.Store.GetDatasetInfoAsync(CancellationToken.None);

        Assert.Equal(0, info.Cinemas);
        Assert.Equal(0, info.Films);
        Assert.Equal(0, info.Showings);
    }

    [Fact]
    public async Task Migrate_CanRunTwiceOnTheSameFile()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await DatabaseInitializer.MigrateAsync(db.Context, CancellationToken.None);

        Assert.Equal(0, (await db.Store.GetDatasetInfoAsync(CancellationToken.None)).Films);
    }

    [Fact]
    public async Task SaveAsync_StoresTheCatalogAndReadsItBack()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        SaveOutcome outcome = await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00", "18:30"])), CancellationToken.None);

        Assert.Equal(1, outcome.Films);
        Assert.Equal(1, outcome.Showings);
        Assert.True(outcome.ShowingsReplaced);

        Cinema cinema = Assert.Single(await db.Store.GetCinemasAsync(CancellationToken.None));
        Assert.Equal("clarici-foligno", cinema.Slug);
        Assert.Equal("Foligno", cinema.City);

        Film film = Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));
        Assert.Equal("Nebbia sul Lago", film.Title);
        Assert.Equal(100, film.DurationMinutes);
        Assert.Equal(["Fantasia"], film.Genres);

        Showing showing = Assert.Single(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None));
        Assert.Equal(film.Id, showing.FilmId);
        Assert.Equal(Day, showing.Date);
        Assert.Equal([new TimeOnly(18, 30), new TimeOnly(20, 0)], showing.Times);
        Assert.Equal("ITA", showing.Language);
    }

    [Fact]
    public async Task SaveAsync_SameResultTwice_LeavesTheCatalogUnchanged()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        ScrapeResult result = ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"]));

        await db.Store.SaveAsync(Clarici, result, CancellationToken.None);
        await db.Store.SaveAsync(Clarici, result, CancellationToken.None);

        DatasetInfo info = await db.Store.GetDatasetInfoAsync(CancellationToken.None);
        Assert.Equal(1, info.Cinemas);
        Assert.Equal(1, info.Films);
        Assert.Equal(1, info.Showings);
    }

    [Fact]
    public async Task SaveAsync_ReplacesShowingsOfTheCinema()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["22:15"])), CancellationToken.None);

        Showing showing = Assert.Single(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None));
        Assert.Equal([new TimeOnly(22, 15)], showing.Times);
    }

    [Fact]
    public async Task SaveAsync_ErrorsWithoutFilms_KeepsTheLastKnownShowings()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        ScrapeResult failed = new()
        {
            Errors =
            [
                new ConnectorError { CinemaSlug = Clarici.Slug, Timestamp = DateTimeOffset.UtcNow, ExceptionType = "HttpRequestException", Phase = "scrape" },
            ],
        };

        SaveOutcome outcome = await db.Store.SaveAsync(Clarici, failed, CancellationToken.None);

        Assert.False(outcome.ShowingsReplaced);
        Assert.Equal(1, outcome.Showings);
        Assert.Single(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task SaveAsync_EmptyResultWithoutErrors_ClearsTheShowings()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        SaveOutcome outcome = await db.Store.SaveAsync(Clarici, new ScrapeResult(), CancellationToken.None);

        Assert.True(outcome.ShowingsReplaced);
        Assert.Empty(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task SaveAsync_DoesNotBlankOutExistingFilmFields()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        ScrapedFilm sparse = new()
        {
            Title = "Nebbia sul Lago",
            TitleNormalized = "Nebbia sul Lago",
            Showings = [MakeShowing(Clarici.Slug, ["21:00"])],
        };

        await db.Store.SaveAsync(Clarici, ResultOf(sparse), CancellationToken.None);

        Film film = Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));
        Assert.Equal("https://example.test/p.jpg", film.Poster);
        Assert.Equal(100, film.DurationMinutes);
        Assert.Equal(["Fantasia"], film.Genres);
    }

    [Fact]
    public async Task SaveAsync_SameFilmInTwoCinemas_SharesOneFilmRow()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("NEBBIA SUL LAGO", ["21:00"], Other.Slug)), CancellationToken.None);

        DatasetInfo info = await db.Store.GetDatasetInfoAsync(CancellationToken.None);
        Assert.Equal(2, info.Cinemas);
        Assert.Equal(1, info.Films);
        Assert.Equal(2, info.Showings);
    }

    [Fact]
    public async Task SaveAsync_ShowingsThatDifferOnlyInTimes_BecomeOneRow()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        ScrapedFilm film = MakeFilm("Nebbia sul Lago", ["21:00"]) with
        {
            Showings =
            [
                MakeShowing(Clarici.Slug, ["21:00"]),
                MakeShowing(Clarici.Slug, ["18:15"]),
                MakeShowing(Clarici.Slug, ["19:00"]) with { Screen = "Sala 2" },
            ],
        };

        SaveOutcome outcome = await db.Store.SaveAsync(Clarici, ResultOf(film), CancellationToken.None);

        Assert.Equal(2, outcome.Showings);
        IReadOnlyList<Showing> rows = await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None);
        Assert.Equal(2, rows.Count);
        Assert.Equal([new TimeOnly(18, 15), new TimeOnly(21, 0)], rows[0].Times);
        Assert.Null(rows[0].Screen);
        Assert.Equal([new TimeOnly(19, 0)], rows[1].Times);
        Assert.Equal("Sala 2", rows[1].Screen);
    }

    [Fact]
    public async Task SaveAsync_FilmsThatShareARow_HaveTheirShowingsMerged()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        SaveOutcome outcome = await db.Store.SaveAsync(
            Clarici,
            ResultOf(MakeFilm("Nebbia sul Lago", ["21:00"]), MakeFilm("NEBBIA SUL LAGO", ["18:15"])),
            CancellationToken.None);

        Assert.Equal(1, outcome.Films);
        Assert.Equal(1, outcome.Showings);
        Showing row = Assert.Single(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None));
        Assert.Equal([new TimeOnly(18, 15), new TimeOnly(21, 0)], row.Times);
    }

    [Fact]
    public async Task SaveAsync_ShowingOfAnotherCinema_Throws()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"], Other.Slug)), CancellationToken.None));

        Assert.Equal(0, (await db.Store.GetDatasetInfoAsync(CancellationToken.None)).Films);
    }

    [Fact]
    public async Task GetFilmsAsync_FiltersByDate()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        Assert.Single(await db.Store.GetFilmsAsync(Day, CancellationToken.None));
        Assert.Empty(await db.Store.GetFilmsAsync(Day.AddDays(1), CancellationToken.None));
    }

    [Fact]
    public async Task GetShowingsAsync_FiltersByDateCinemaAndFilm()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Festa Sintetica", ["21:00"], Other.Slug)), CancellationToken.None);
        int festaId = (await db.Store.GetFilmsAsync(null, CancellationToken.None)).Single(f => f.Title == "Festa Sintetica").Id;

        Assert.Equal(2, (await db.Store.GetShowingsAsync(Day, null, null, CancellationToken.None)).Count);
        Assert.Empty(await db.Store.GetShowingsAsync(Day.AddDays(1), null, null, CancellationToken.None));
        Assert.Equal(Other.Slug, Assert.Single(await db.Store.GetShowingsAsync(null, Other.Slug, null, CancellationToken.None)).CinemaSlug);
        Assert.Equal(festaId, Assert.Single(await db.Store.GetShowingsAsync(null, null, festaId, CancellationToken.None)).FilmId);
    }

    [Fact]
    public async Task SaveAsync_GivesANewFilmTheSlugOfItsTitle()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        Film film = Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));
        Assert.Equal("nebbia-sul-lago", film.Slug);
        Film? found = await db.Store.GetFilmBySlugAsync("nebbia-sul-lago", CancellationToken.None);
        Assert.Equal(film.Id, found?.Id);
    }

    [Fact]
    public async Task SaveAsync_TwoFilmsWithTheSameSlug_GetANumberedCopy()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        // Three different films for the catalog (keys "fastefurious", "fastfurious" and "fast_furious") with one slug.
        await db.Store.SaveAsync(
            Clarici,
            ResultOf(MakeFilm("Fast & Furious", ["18:00"]), MakeFilm("Fast Furious", ["20:00"])),
            CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Fast_Furious", ["21:00"], Other.Slug)), CancellationToken.None);

        Dictionary<string, string> slugs = (await db.Store.GetFilmsAsync(null, CancellationToken.None)).ToDictionary(f => f.Title, f => f.Slug);
        Assert.Equal(3, slugs.Count);
        Assert.Equal("fast-furious", slugs["Fast & Furious"]);
        Assert.Equal("fast-furious-2", slugs["Fast Furious"]);
        Assert.Equal("fast-furious-3", slugs["Fast_Furious"]);
    }

    [Fact]
    public async Task SaveAsync_ANewTitleForAStoredFilm_KeepsItsSlug()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Il nebbia sul lago (2026)", ["21:00"], Other.Slug)), CancellationToken.None);

        Film film = Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None));
        Assert.Equal("Il nebbia sul lago (2026)", film.Title);
        Assert.Equal("nebbia-sul-lago", film.Slug);
    }

    [Fact]
    public async Task GetFilmBySlugAsync_UnknownOrDifferentlyCasedSlug_ReturnsNull()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        Assert.Null(await db.Store.GetFilmBySlugAsync("nebbia", CancellationToken.None));
        Assert.Null(await db.Store.GetFilmBySlugAsync("Nebbia-Sul-Lago", CancellationToken.None));
    }

    [Fact]
    public async Task GetFilmBySlugAsync_FindsAFilmWithoutShowings()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        await db.Store.SaveAsync(Clarici, ResultOf(), CancellationToken.None);

        Assert.Empty(await db.Store.GetFilmsAsync(null, CancellationToken.None));
        Assert.NotNull(await db.Store.GetFilmBySlugAsync("nebbia-sul-lago", CancellationToken.None));
    }

    [Fact]
    public async Task Migrate_GivesASlugToFilmsStoredWithoutOne_OldestFirst()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(
            Clarici,
            ResultOf(MakeFilm("Fast & Furious", ["18:00"]), MakeFilm("Fast Furious", ["20:00"]), MakeFilm("Nebbia sul Lago", ["21:00"])),
            CancellationToken.None);
        // A database written before slugs existed.
        await db.Context.Films.ExecuteUpdateAsync(update => update.SetProperty(f => f.Slug, (string?)null));
        db.Context.ChangeTracker.Clear(); // the migration runs at start-up, with nothing tracked yet

        await DatabaseInitializer.MigrateAsync(db.Context, CancellationToken.None);

        List<Film> films = [.. (await db.Store.GetFilmsAsync(null, CancellationToken.None)).OrderBy(f => f.Id)];
        Assert.Equal(["fast-furious", "fast-furious-2", "nebbia-sul-lago"], films.Select(f => f.Slug));
    }

    [Fact]
    public async Task Migrate_KeepsTheSlugsThatAreAlreadyGiven()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Fast & Furious", ["18:00"]), MakeFilm("Fast Furious", ["20:00"])), CancellationToken.None);
        // Only the first film lost its slug: the second keeps "fast-furious-2", and the first gets "fast-furious" back.
        int first = (await db.Store.GetFilmsAsync(null, CancellationToken.None)).Min(f => f.Id);
        await db.Context.Films.Where(f => f.Id == first).ExecuteUpdateAsync(update => update.SetProperty(f => f.Slug, (string?)null));
        db.Context.ChangeTracker.Clear();

        await DatabaseInitializer.MigrateAsync(db.Context, CancellationToken.None);

        Assert.Equal(
            ["fast-furious", "fast-furious-2"],
            (await db.Store.GetFilmsAsync(null, CancellationToken.None)).OrderBy(f => f.Id).Select(f => f.Slug));
    }

    [Fact]
    public async Task ListCinemasAsync_AddsTheMissingCinemas_AndKeepsTheShowings()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        int deleted = await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);
        await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);

        Assert.Equal(0, deleted);
        Dictionary<string, Cinema> cinemas = (await db.Store.GetCinemasAsync(CancellationToken.None)).ToDictionary(c => c.Slug);
        Assert.Equal(CinemaCatalog.All.Count, cinemas.Count);
        Assert.Equal(CinemaCatalog.UciPerugia, cinemas["uci-perugia"]);
        Assert.Null(cinemas["uci-perugia"].ShowingsUpdatedAt);
        Assert.NotNull(cinemas[Clarici.Slug].ShowingsUpdatedAt);
        Assert.Single(await db.Store.GetShowingsAsync(null, Clarici.Slug, null, CancellationToken.None));
    }

    [Fact]
    public async Task ListCinemasAsync_WithoutShowtimes_DeletesThoseOfThatCinemaOnly()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        string uci = CinemaCatalog.UciPerugia.Slug;
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        await db.Store.SaveAsync(CinemaCatalog.UciPerugia, ResultOf(MakeFilm("Festa Sintetica", ["21:00"], uci)), CancellationToken.None);

        int deleted = await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string> { uci }, CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.Equal(Clarici.Slug, Assert.Single(await db.Store.GetShowingsAsync(null, null, null, CancellationToken.None)).CinemaSlug);
        Assert.Equal("Nebbia sul Lago", Assert.Single(await db.Store.GetFilmsAsync(null, CancellationToken.None)).Title);
        Assert.Null((await db.Store.GetCinemasAsync(CancellationToken.None)).Single(c => c.Slug == uci).ShowingsUpdatedAt);
    }

    [Fact]
    public async Task SaveAsync_StoresTheChainOfTheCatalog()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.SaveAsync(CinemaCatalog.UciPerugia, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"], CinemaCatalog.UciPerugia.Slug)), CancellationToken.None);
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);

        Dictionary<string, string?> chains = (await db.Store.GetCinemasAsync(CancellationToken.None)).ToDictionary(c => c.Slug, c => c.Chain);
        Assert.Equal(CinemaChains.Uci, chains["uci-perugia"]);
        Assert.Null(chains["clarici-foligno"]);
    }

    [Fact]
    public async Task SaveAsync_StoresTheProvince_AndAnUnknownOneDoesNotBlankIt()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.SaveAsync(CinemaCatalog.TheSpaceTerni, ResultOf(), CancellationToken.None);
        await db.Store.SaveAsync(CinemaCatalog.TheSpaceTerni with { Province = null }, ResultOf(), CancellationToken.None);

        Assert.Equal("Terni", Assert.Single(await db.Store.GetCinemasAsync(CancellationToken.None)).Province);
    }

    [Fact]
    public async Task GetDayProgrammesAsync_CountsTheFilmsOfTheDayAndListsEachTimeOnce()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        ScrapedFilm first = MakeFilm("Nebbia sul Lago", ["21:00", "18:00"]);
        first = first with { Showings = [.. first.Showings, MakeShowing(Clarici.Slug, ["18:00"]) with { Screen = "Sala 2" }, MakeShowing(Clarici.Slug, ["10:00"]) with { Date = Day.AddDays(1) }] };
        await db.Store.SaveAsync(Clarici, ResultOf(first, MakeFilm("Il Gatto del Faro", ["16:00"])), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Nebbia sul Lago", [], Other.Slug)), CancellationToken.None);

        CinemaDayProgramme programme = Assert.Single(await db.Store.GetDayProgrammesAsync(Day, CancellationToken.None));

        Assert.Equal(("clarici-foligno", 2), (programme.CinemaSlug, programme.FilmCount));
        Assert.Equal([new TimeOnly(16, 0), new TimeOnly(18, 0), new TimeOnly(21, 0)], programme.Times);
    }

    [Fact]
    public async Task SaveAsync_DatesOnlyTheShowingsThatItReplaces()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        FixedClock clock = new(new DateTimeOffset(2026, 9, 22, 3, 0, 0, TimeSpan.Zero));
        SqliteShowtimeStore store = new(db.Context, clock);

        await store.SaveAsync(Clarici, ResultOf(MakeFilm("Nebbia sul Lago", ["20:00"])), CancellationToken.None);
        clock.Now = clock.Now.AddDays(1);
        ScrapeResult failed = new() { Errors = [new ConnectorError { CinemaSlug = Clarici.Slug, Timestamp = clock.Now, ExceptionType = "HttpRequestException", Phase = "scrape" }] };
        SaveOutcome outcome = await store.SaveAsync(Clarici, failed, CancellationToken.None);

        Assert.False(outcome.ShowingsReplaced);
        Cinema cinema = Assert.Single(await store.GetCinemasAsync(CancellationToken.None));
        // The failed run kept the showings of the first one, and so their date.
        Assert.Equal(new DateTimeOffset(2026, 9, 22, 3, 0, 0, TimeSpan.Zero), cinema.ShowingsUpdatedAt);
        Assert.Equal(TimeSpan.Zero, cinema.ShowingsUpdatedAt?.Offset);
    }

    [Fact]
    public async Task GetCalendarAsync_ListsTheDaysWithStartTimesAndTheirCinemas()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        ScrapedFilm film = MakeFilm("Nebbia sul Lago", ["20:00"]) with
        {
            Showings =
            [
                MakeShowing(Clarici.Slug, ["20:00"]),
                MakeShowing(Clarici.Slug, ["21:00"]) with { Date = Day.AddDays(2) },
                MakeShowing(Clarici.Slug, []) with { Date = Day.AddDays(1) },
            ],
        };
        await db.Store.SaveAsync(Clarici, ResultOf(film), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Nebbia sul Lago", ["18:00"], Other.Slug)), CancellationToken.None);

        IReadOnlyList<CalendarDay> calendar = await db.Store.GetCalendarAsync(CancellationToken.None);

        Assert.Equal(2, calendar.Count);
        Assert.Equal(Day, calendar[0].Date);
        Assert.Equal(["clarici-foligno", "other-cinema"], calendar[0].CinemaSlugs);
        Assert.Equal(Day.AddDays(2), calendar[1].Date);
        Assert.Equal(["clarici-foligno"], calendar[1].CinemaSlugs);
    }

    [Fact]
    public async Task Migrate_GivesTheirChainAndProvinceToTheCinemasStoredBeforeThem()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        try
        {
            await using (CinePostoDbContext context = CinePostoDatabase.CreateContext(Path.Combine(directory, "old.db")))
            {
                // A database at the migration before chains, with the cinemas that the catalog had then.
                await context.GetService<IMigrator>().MigrateAsync("20261208134613_AddFilmSlug");
                Cinema[] known = [CinemaCatalog.Clarici, CinemaCatalog.UciPerugia, CinemaCatalog.TheSpaceCorciano, CinemaCatalog.TheSpaceTerni];
                foreach (Cinema cinema in known)
                {
                    await context.Database.ExecuteSqlAsync(
                        $"INSERT INTO cinemas (Slug, Name, City, Address, Region, Latitude, Longitude) VALUES ({cinema.Slug}, {cinema.Name}, {cinema.City}, {cinema.Address}, {cinema.Region}, {cinema.Latitude}, {cinema.Longitude})");
                }

                await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);
                IReadOnlyList<Cinema> stored = await new SqliteShowtimeStore(context).GetCinemasAsync(CancellationToken.None);

                Assert.Equal(
                    known.OrderBy(c => c.Slug, StringComparer.Ordinal).Select(c => (c.Slug, c.Chain, c.Province)),
                    stored.OrderBy(c => c.Slug, StringComparer.Ordinal).Select(c => (c.Slug, c.Chain, c.Province)));
                Assert.All(stored, c => Assert.Null(c.ShowingsUpdatedAt));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MigrateAsync_GivesItsOwnKeyToAStoredFilmWithANumber_SoThatItsRowIsNotTakenByAnother()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await using CinePostoDbContext context = CinePostoDatabase.CreateContext(Path.Combine(directory, "numbers.db"));
            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);

            // As they were stored before the correction, and one that is not concerned.
            context.Films.AddRange(
                new FilmEntity { Title = "Storia Sintetica 2", TitleNormalized = "Storia Sintetica", TitleKey = "storiasintetica", Slug = "storia-sintetica-2" },
                new FilmEntity { Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago", TitleKey = "nebbiasullago", Slug = "nebbia-sul-lago" });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);
            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);
            await new SqliteShowtimeStore(context).SaveAsync(
                CinemaCatalog.Clarici, ResultOf(MakeFilm("Storia Sintetica", ["20:00"]), MakeFilm("Storia Sintetica 2", ["21:00"])), CancellationToken.None);

            context.ChangeTracker.Clear();
            Assert.Equal(
                [("storia-sintetica-2", "storiasintetica2"), ("nebbia-sul-lago", "nebbiasullago"), ("storia-sintetica", "storiasintetica")],
                (await context.Films.OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Slug!, f.TitleKey)));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_TitlesWithOtherAccentsOrALanguageVersion_AreOneFilm_WithTheBetterTitle()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        SqliteShowtimeStore store = new(db.Context);
        ScrapedFilm vos = MakeFilm("I Swear - VOS", ["22:00"], Other.Slug) with
        {
            Showings = [MakeShowing(Other.Slug, ["22:00"]) with { Language = null }],
        };

        await store.SaveAsync(Clarici, ResultOf(MakeFilm("Succedera Questa Notte", ["20:00"]), MakeFilm("I swear", ["18:00"])), CancellationToken.None);
        await store.SaveAsync(Other, ResultOf(MakeFilm("Succederà questa notte", ["21:00"], Other.Slug), vos), CancellationToken.None);
        await store.SaveAsync(Clarici, ResultOf(MakeFilm("Succedera Questa Notte", ["20:00"]), MakeFilm("I swear", ["18:00"])), CancellationToken.None);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(
            [("succedera-questa-notte", "Succederà questa notte", "succederaquestanotte"), ("i-swear", "I swear", "iswear")],
            (await db.Context.Films.OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Slug!, f.Title, f.TitleKey)));
        Assert.Equal(
            [("Succederà questa notte", "ITA"), ("Succederà questa notte", "ITA"), ("I swear", "ITA"), ("I swear", "VOS")],
            (await db.Context.Showings.Include(s => s.Film).OrderBy(s => s.FilmId).ThenBy(s => s.Language).ToListAsync())
                .Select(s => (s.Film!.Title, s.Language!)));
    }

    [Fact]
    public async Task SaveAsync_ATitleWithASubtitle_IsTheStoredFilm_WhenDurationAndDirectorAgree_AndASequelIsNot()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        SqliteShowtimeStore store = new(db.Context);
        ScrapedFilm Film(string title, int? duration, string? director, string slug) =>
            MakeFilm(title, ["20:00"], slug) with { DurationMinutes = duration, Director = director };

        await store.SaveAsync(Clarici, ResultOf(Film("I swear", 121, null, Clarici.Slug), Film("Dune", 155, "Denis Villeneuve", Clarici.Slug)), CancellationToken.None);
        await store.SaveAsync(
            Other,
            ResultOf(Film("I SWEAR – È PIÙ FORTE DI ME", 120, "Kirk Jones", Other.Slug), Film("Dune - Parte due", 166, "Denis Villeneuve", Other.Slug)),
            CancellationToken.None);
        await store.SaveAsync(Clarici, ResultOf(Film("I swear", 121, null, Clarici.Slug), Film("Dune", 155, "Denis Villeneuve", Clarici.Slug)), CancellationToken.None);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(
            [
                ("i-swear", "I SWEAR – È PIÙ FORTE DI ME", "iswearepiufortedime", "Kirk Jones"),
                ("dune", "Dune", "dune", "Denis Villeneuve"),
                ("dune-parte-due", "Dune - Parte due", "dunepartedue", "Denis Villeneuve"),
            ],
            (await db.Context.Films.OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Slug!, f.Title, f.TitleKey, f.Director!)));
        Assert.Equal(2, await db.Context.Showings.CountAsync(s => s.Film!.Slug == "i-swear"));
    }

    [Fact]
    public async Task MigrateAsync_MakesOneFilmOfAStoredFilmAndItsTitleWithASubtitle()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        db.Context.Films.AddRange(
            new FilmEntity { Title = "Il re dei re", TitleNormalized = "re dei re", TitleKey = "redeire", Slug = "il-re-dei-re", DurationMinutes = 104, Director = "Seong-ho Jang" },
            new FilmEntity { Title = "Dune", TitleNormalized = "Dune", TitleKey = "dune", Slug = "dune", DurationMinutes = 155 },
            new FilmEntity
            {
                Title = "IL RE DEI RE – LA PIÙ GRANDE...", TitleNormalized = "RE DEI RE - LA PIÙ GRANDE", TitleKey = "redeirelapiùgrande",
                Slug = "il-re-dei-re-la-piu-grande", DurationMinutes = 103, Director = "Seongho Jang", Description = "Trama",
            },
            new FilmEntity { Title = "Dune - Parte due", TitleNormalized = "Dune - Parte due", TitleKey = "dunepartedue", Slug = "dune-parte-due", DurationMinutes = 166 });
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        Assert.Equal(1, await FilmTitleKeys.MergeDuplicatesAsync(db.Context, CancellationToken.None));
        Assert.Equal(0, await FilmTitleKeys.MergeDuplicatesAsync(db.Context, CancellationToken.None));

        db.Context.ChangeTracker.Clear();
        Assert.Equal(
            [
                ("il-re-dei-re", "IL RE DEI RE – LA PIÙ GRANDE...", "redeirelapiugrande", "Trama"),
                ("dune", "Dune", "dune", null),
                ("dune-parte-due", "Dune - Parte due", "dunepartedue", null),
            ],
            (await db.Context.Films.OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Slug!, f.Title, f.TitleKey, f.Description)));
    }

    [Fact]
    public async Task MigrateAsync_MakesOneFilmOfTheFilmsStoredTwiceBecauseOfAccentsOrALanguageVersion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await using CinePostoDbContext context = CinePostoDatabase.CreateContext(Path.Combine(directory, "duplicates.db"));
            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);
            await new SqliteShowtimeStore(context).SaveAsync(
                Clarici, ResultOf(MakeFilm("Succedera Questa Notte", ["20:00"]), MakeFilm("I swear", ["18:00"]), MakeFilm("Nebbia sul Lago", ["19:00"])),
                CancellationToken.None);

            // As the older key stored them: one film per spelling, each with its showings.
            FilmEntity accented = new()
            {
                Title = "Succederà questa notte", TitleNormalized = "Succederà questa notte", TitleKey = "succederàquestanotte",
                Slug = "succedera-questa-notte-2", Director = "Regia Inventata", Description = "Trama",
            };
            FilmEntity version = new() { Title = "I Swear - VOS", TitleNormalized = "I Swear - VOS", TitleKey = "iswearvos", Slug = "i-swear-vos" };
            context.Films.AddRange(accented, version);
            await context.SaveChangesAsync();
            context.Showings.AddRange(
                new ShowingEntity { FilmId = accented.Id, CinemaSlug = Clarici.Slug, Date = Day, TimesJson = "[\"21:00\"]", Language = "ITA" },
                new ShowingEntity { FilmId = version.Id, CinemaSlug = Clarici.Slug, Date = Day, TimesJson = "[\"22:00\"]" });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);
            await DatabaseInitializer.MigrateAsync(context, CancellationToken.None);

            context.ChangeTracker.Clear();
            List<FilmEntity> films = await context.Films.OrderBy(f => f.Id).ToListAsync();
            Assert.Equal(
                [
                    ("succedera-questa-notte", "Succederà questa notte", "succederaquestanotte"),
                    ("i-swear", "I swear", "iswear"),
                    ("nebbia-sul-lago", "Nebbia sul Lago", "nebbiasullago"),
                ],
                films.Select(f => (f.Slug!, f.Title, f.TitleKey)));
            Assert.Equal(("Regia Inventata", "Trama", 100), (films[0].Director, films[0].Description, films[0].DurationMinutes));
            Assert.Equal(
                [("succedera-questa-notte", "[\"20:00\"]", "ITA"), ("succedera-questa-notte", "[\"21:00\"]", "ITA"),
                 ("i-swear", "[\"18:00\"]", "ITA"), ("i-swear", "[\"22:00\"]", "VOS"), ("nebbia-sul-lago", "[\"19:00\"]", "ITA")],
                (await context.Showings.Include(s => s.Film).OrderBy(s => s.FilmId).ThenBy(s => s.TimesJson).ToListAsync())
                    .Select(s => (s.Film!.Slug!, s.TimesJson, s.Language!)));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_OfTwoPostersOfOneFilm_KeepsTheTallerPosterShapedOne()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        DateTimeOffset checkedAt = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        await db.Store.SavePosterSizeAsync("https://example.test/small.jpg", new ImageSize(360, 530), checkedAt, CancellationToken.None);
        await db.Store.SavePosterSizeAsync("https://example.test/large.jpg", new ImageSize(1000, 1500), checkedAt, CancellationToken.None);
        await db.Store.SavePosterSizeAsync("https://example.test/scene.jpg", new ImageSize(1024, 576), checkedAt, CancellationToken.None);
        ScrapedFilm Film(string poster, Cinema cinema) => MakeFilm("Nebbia sul Lago", ["20:00"], cinema.Slug) with { Poster = poster };

        await db.Store.SaveAsync(Clarici, ResultOf(Film("https://example.test/small.jpg", Clarici)), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(Film("https://example.test/large.jpg", Other)), CancellationToken.None);
        await db.Store.SaveAsync(Clarici, ResultOf(Film("https://example.test/small.jpg", Clarici)), CancellationToken.None);
        await db.Store.SaveAsync(Clarici, ResultOf(Film("https://example.test/scene.jpg", Clarici)), CancellationToken.None);
        Assert.Equal("https://example.test/large.jpg", (await db.Context.Films.AsNoTracking().SingleAsync()).Poster);

        // An image of unknown size is better than a landscape one, and replaces another of unknown size, as before.
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Mappa di Vetro", ["20:00"]) with { Poster = "https://example.test/scene.jpg" }), CancellationToken.None);
        await db.Store.SaveAsync(Other, ResultOf(MakeFilm("Mappa di Vetro", ["20:00"], Other.Slug) with { Poster = "https://example.test/unknown.jpg" }), CancellationToken.None);
        await db.Store.SaveAsync(Clarici, ResultOf(MakeFilm("Mappa di Vetro", ["20:00"]) with { Poster = "https://example.test/other.jpg" }), CancellationToken.None);
        Assert.Equal("https://example.test/other.jpg", (await db.Context.Films.AsNoTracking().SingleAsync(f => f.Title == "Mappa di Vetro")).Poster);
    }

    [Fact]
    public async Task GetPostersToMeasureAsync_GivesTheNewImages_AndTheUnreadableOnesCheckedLongAgo()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        DateTimeOffset now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        await db.Store.SavePosterSizeAsync("https://example.test/sized.jpg", new ImageSize(300, 450), now.AddDays(-400), CancellationToken.None);
        await db.Store.SavePosterSizeAsync("https://example.test/unreadable-new.jpg", null, now.AddDays(-2), CancellationToken.None);
        await db.Store.SavePosterSizeAsync("https://example.test/unreadable-old.jpg", null, now.AddDays(-40), CancellationToken.None);

        IReadOnlyList<string> todo = await db.Store.GetPostersToMeasureAsync(
            ["https://example.test/new.jpg", "https://example.test/sized.jpg", "https://example.test/unreadable-new.jpg",
             "https://example.test/unreadable-old.jpg", "https://example.test/new.jpg"],
            now.AddDays(-30), CancellationToken.None);

        Assert.Equal(["https://example.test/new.jpg", "https://example.test/unreadable-old.jpg"], todo);

        // Measured again: the row is replaced, not added.
        await db.Store.SavePosterSizeAsync("https://example.test/unreadable-old.jpg", new ImageSize(500, 750), now, CancellationToken.None);
        PosterSizeEntity row = await db.Context.PosterSizes.AsNoTracking().SingleAsync(p => p.Url == "https://example.test/unreadable-old.jpg");
        Assert.Equal((500, 750, now.UtcDateTime), (row.Width!.Value, row.Height!.Value, row.CheckedAtUtc));
    }

    [Fact]
    public async Task MigrateAsync_TheFilmKeptOfTwoDuplicates_TakesTheBetterPoster()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        DateTimeOffset checkedAt = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        await db.Store.SavePosterSizeAsync("https://example.test/small.jpg", new ImageSize(360, 530), checkedAt, CancellationToken.None);
        await db.Store.SavePosterSizeAsync("https://example.test/large.jpg", new ImageSize(1000, 1500), checkedAt, CancellationToken.None);
        db.Context.Films.AddRange(
            new FilmEntity { Title = "Succedera Questa Notte", TitleNormalized = "Succedera Questa Notte", TitleKey = "succederaquestanotte", Slug = "succedera-questa-notte", Poster = "https://example.test/small.jpg" },
            new FilmEntity { Title = "Succederà questa notte", TitleNormalized = "Succederà questa notte", TitleKey = "succederàquestanotte", Slug = "succedera-questa-notte-2", Poster = "https://example.test/large.jpg" },
            new FilmEntity { Title = "Nebbia", TitleNormalized = "Nebbia", TitleKey = "nebbia", Slug = "nebbia", Poster = "https://example.test/a.jpg" },
            new FilmEntity { Title = "Nebbià", TitleNormalized = "Nebbià", TitleKey = "nebbià", Slug = "nebbia-2", Poster = "https://example.test/b.jpg" });
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        Assert.Equal(2, await FilmTitleKeys.MergeDuplicatesAsync(db.Context, CancellationToken.None));

        // Without sizes, the poster of the film kept stays.
        Assert.Equal(
            [("succedera-questa-notte", "https://example.test/large.jpg"), ("nebbia", "https://example.test/a.jpg")],
            (await db.Context.Films.AsNoTracking().OrderBy(f => f.Id).ToListAsync()).Select(f => (f.Slug!, f.Poster!)));
    }

    private static ScrapeResult ResultOf(params ScrapedFilm[] films) => new() { Films = films };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ScrapedFilm MakeFilm(string title, string[] times, string? cinemaSlug = null)
    {
        return new ScrapedFilm
        {
            Title = title,
            TitleNormalized = title,
            Poster = "https://example.test/p.jpg",
            Genres = ["Fantasia"],
            DurationMinutes = 100,
            Showings = [MakeShowing(cinemaSlug ?? Clarici.Slug, times)],
        };
    }

    private static ScrapedShowing MakeShowing(string cinemaSlug, string[] times)
    {
        return new ScrapedShowing
        {
            CinemaSlug = cinemaSlug,
            Date = Day,
            Times = times.Select(t => TimeOnly.Parse(t, CultureInfo.InvariantCulture)).ToList(),
            Language = "ITA",
            SourceUrl = "https://example.test/",
        };
    }
}
