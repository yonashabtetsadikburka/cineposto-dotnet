using System.Globalization;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Tests;

/// <summary>
/// Films made one by the id of the catalogue (TitleMatcher.AreSameCatalogueFilm), and the aliases that keep them one. Not
/// in the legacy code: the films are synthetic.
/// </summary>
public sealed class FilmCatalogueMergeTests
{
    private const int ISwearId = 1100100;

    private static readonly Cinema Zenith = CinemaCatalog.Clarici;

    private static readonly Cinema Pegasus = new()
    {
        Slug = "other-cinema",
        Name = "Other Cinema",
        City = "Spoleto",
        Address = "Via Esempio 1",
        Latitude = 42.7,
        Longitude = 12.7,
    };

    private static readonly DateOnly Day = new(2026, 12, 19);

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 4, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OneIdAndOneFirstPart_AreOneFilm_AndStayOneOnTheNextScrape()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveBothAsync(db);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear-e-piu-forte-di-me"), null, null, ISwearId, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear"), null, null, ISwearId, null, Now, CancellationToken.None);

        Assert.Equal(1, await db.Store.MergeSameFilmsAsync(CancellationToken.None));
        Assert.Equal(0, await db.Store.MergeSameFilmsAsync(CancellationToken.None));

        // The next night: Pegasus still gives "I swear" without a duration.
        await SaveBothAsync(db);

        db.Context.ChangeTracker.Clear();
        FilmEntity film = Assert.Single(await db.Context.Films.ToListAsync());
        Assert.Equal(("i-swear-e-piu-forte-di-me", "I Swear - È più forte di me", ISwearId, 121), (film.Slug!, film.Title, film.TmdbId!.Value, film.DurationMinutes!.Value));
        Assert.Equal(
            new[] { Pegasus.Slug, Zenith.Slug }.Order(StringComparer.Ordinal),
            (await db.Context.Showings.Where(s => s.FilmId == film.Id).Select(s => s.CinemaSlug).ToListAsync()).Order(StringComparer.Ordinal));
        Assert.Equal([("iswear", film.Id)], (await db.Context.FilmAliases.ToListAsync()).Select(a => (a.TitleKey, a.FilmId)));
    }

    [Fact]
    public async Task TheFilmKept_TakesTheSynopsisOfTheCatalogue_OfTheTrailerCheckedLast()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await SaveBothAsync(db);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear-e-piu-forte-di-me"), null, null, ISwearId, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear"), null, null, ISwearId, "Una trama inventata per i test.", Now.AddMinutes(1), CancellationToken.None);

        Assert.Equal(1, await db.Store.MergeSameFilmsAsync(CancellationToken.None));

        db.Context.ChangeTracker.Clear();
        Assert.Equal("Una trama inventata per i test.", Assert.Single(await db.Context.Films.ToListAsync()).CatalogueDescription);
    }

    [Fact]
    public async Task OtherTitlesOrOtherIds_StayOtherFilms()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(
            Zenith,
            ResultOf(Film("I Swear - È più forte di me", 121, Zenith), Film("Dune", 155, Zenith), Film("Up", 96, Zenith)),
            CancellationToken.None);
        await db.Store.SaveAsync(
            Pegasus,
            ResultOf(Film("Giurato", null, Pegasus), Film("Dune - Parte due", 166, Pegasus), Film("I swear", null, Pegasus)),
            CancellationToken.None);
        // One id, another first part; two ids; one film without an id.
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear-e-piu-forte-di-me"), null, null, ISwearId, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "giurato"), null, null, ISwearId, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "dune"), null, null, 438631, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "dune-parte-due"), null, null, 693134, null, Now, CancellationToken.None);
        await db.Store.SaveTrailerAsync(await IdOfAsync(db, "i-swear"), null, null, null, null, Now, CancellationToken.None);

        Assert.Equal(0, await db.Store.MergeSameFilmsAsync(CancellationToken.None));
        Assert.Equal(6, await db.Context.Films.CountAsync());
        Assert.Empty(await db.Context.FilmAliases.ToListAsync());
    }

    [Theory]
    [InlineData(ISwearId, ISwearId)]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(-5, null)]
    public async Task SaveTrailerAsync_StoresTheIdTheCatalogueGave(int? given, int? stored)
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Zenith, ResultOf(Film("I swear", 121, Zenith)), CancellationToken.None);
        int id = await IdOfAsync(db, "i-swear");
        await db.Store.SaveTrailerAsync(id, null, null, 77, null, Now, CancellationToken.None);

        await db.Store.SaveTrailerAsync(id, null, null, given, null, Now.AddDays(1), CancellationToken.None);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(stored, (await db.Context.Films.SingleAsync()).TmdbId);
    }

    [Fact]
    public async Task ATitleThatChangesKey_KeepsFindingTheFilm()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.SaveAsync(Pegasus, ResultOf(Film("I swear", 121, Pegasus)), CancellationToken.None);
        // The longer title is written better: the film takes it, and its key.
        await db.Store.SaveAsync(Zenith, ResultOf(Film("I Swear - È più forte di me", 121, Zenith)), CancellationToken.None);
        // Without a duration the subtitle rule cannot tell; the old key can.
        await db.Store.SaveAsync(Pegasus, ResultOf(Film("I swear", null, Pegasus)), CancellationToken.None);

        db.Context.ChangeTracker.Clear();
        FilmEntity film = Assert.Single(await db.Context.Films.ToListAsync());
        Assert.Equal(("i-swear", "iswearepiufortedime"), (film.Slug!, film.TitleKey));
        Assert.Equal([("iswear", film.Id)], (await db.Context.FilmAliases.ToListAsync()).Select(a => (a.TitleKey, a.FilmId)));
    }

    [Fact]
    public async Task AnAlias_FollowsItsFilmIntoTheFilmKept_AndGoesWithIt()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        FilmEntity first = new() { Title = "I swear", TitleNormalized = "I swear", TitleKey = "iswear", Slug = "i-swear", TmdbId = ISwearId };
        FilmEntity second = new()
        {
            Title = "I Swear - È più forte di me", TitleNormalized = "I Swear - È più forte di me", TitleKey = "iswearepiufortedime",
            Slug = "i-swear-e-piu-forte-di-me", TmdbId = ISwearId,
        };
        db.Context.Films.AddRange(first, second);
        db.Context.FilmAliases.Add(new FilmAliasEntity { TitleKey = "iswearvos", Film = second });
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        Assert.Equal(1, await FilmTitleKeys.MergeDuplicatesAsync(db.Context, CancellationToken.None));

        db.Context.ChangeTracker.Clear();
        FilmEntity kept = Assert.Single(await db.Context.Films.ToListAsync());
        Assert.Equal(("i-swear", "iswearepiufortedime"), (kept.Slug!, kept.TitleKey));
        Assert.Equal(
            [("iswear", kept.Id), ("iswearvos", kept.Id)],
            (await db.Context.FilmAliases.OrderBy(a => a.TitleKey).ToListAsync()).Select(a => (a.TitleKey, a.FilmId)));

        db.Context.Films.Remove(kept);
        await db.Context.SaveChangesAsync();
        Assert.Empty(await db.Context.FilmAliases.ToListAsync());
    }

    private static async Task SaveBothAsync(TestDatabase db)
    {
        await db.Store.SaveAsync(Zenith, ResultOf(Film("I Swear - È più forte di me", 121, Zenith)), CancellationToken.None);
        await db.Store.SaveAsync(Pegasus, ResultOf(Film("I swear", null, Pegasus)), CancellationToken.None);
    }

    private static async Task<int> IdOfAsync(TestDatabase db, string slug) =>
        await db.Context.Films.Where(f => f.Slug == slug).Select(f => f.Id).SingleAsync();

    private static ScrapeResult ResultOf(params ScrapedFilm[] films) => new() { Films = films };

    private static ScrapedFilm Film(string title, int? duration, Cinema cinema) => new()
    {
        Title = title,
        TitleNormalized = title,
        DurationMinutes = duration,
        Showings =
        [
            new ScrapedShowing
            {
                CinemaSlug = cinema.Slug,
                Date = Day,
                Times = [TimeOnly.Parse("21:00", CultureInfo.InvariantCulture)],
                SourceUrl = "https://example.test/",
            },
        ],
    };
}
