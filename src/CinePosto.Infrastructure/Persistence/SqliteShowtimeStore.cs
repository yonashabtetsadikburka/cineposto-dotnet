using System.Globalization;
using System.Text.Json;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;
using CinePosto.Domain.Models;
using CinePosto.Domain.Showings;
using CinePosto.Domain.Text;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>Stores and reads the catalog in the SQLite database.</summary>
public sealed class SqliteShowtimeStore : IScrapeResultWriter, IShowtimeReader, IBackdropStore, ITrailerStore, IPosterSizeStore, IScrapeFailureLog, IScrapeFailureReader, IImageStore, IImageReader
{
    private const string TimeFormat = "HH:mm";

    private readonly CinePostoDbContext _db;
    private readonly TimeProvider _clock;

    /// <summary>Creates a store over the given context. The clock dates the replacement of the showings of a cinema.</summary>
    public SqliteShowtimeStore(CinePostoDbContext db, TimeProvider? clock = null)
    {
        _db = db;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SaveOutcome> SaveAsync(Cinema cinema, ScrapeResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cinema);
        ArgumentNullException.ThrowIfNull(result);

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        CinemaEntity cinemaRow = await UpsertCinemaAsync(cinema, cancellationToken).ConfigureAwait(false);

        bool failedWithoutFilms = result.Errors.Count > 0 && result.Films.Count == 0;
        if (failedWithoutFilms)
        {
            // Keep serving the last known showings of this cinema (FR-12).
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            int kept = await _db.Showings.CountAsync(s => s.CinemaSlug == cinema.Slug, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SaveOutcome { Films = 0, Showings = kept, ShowingsReplaced = false };
        }

        await _db.Showings.Where(s => s.CinemaSlug == cinema.Slug).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        cinemaRow.ShowingsUpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;

        // Two scraped films can be the same film row, so their showings are gathered per row before being merged.
        Dictionary<string, FilmEntity> films = new(StringComparer.Ordinal);
        Dictionary<FilmEntity, List<ScrapedShowing>> showingsByFilm = [];
        List<FilmEntity> filmOrder = [];
        foreach (ScrapedFilm scraped in result.Films)
        {
            FilmEntity film = await UpsertFilmAsync(scraped, films, cancellationToken).ConfigureAwait(false);
            if (!showingsByFilm.TryGetValue(film, out List<ScrapedShowing>? gathered))
            {
                gathered = [];
                showingsByFilm[film] = gathered;
                filmOrder.Add(film);
            }

            // "I Swear - VOS" is stored as "I swear": the version in the title goes to the showings that have no language.
            string? version = TitleNormalizer.LanguageVersion(scraped.Title);
            foreach (ScrapedShowing showing in scraped.Showings)
            {
                if (!string.Equals(showing.CinemaSlug, cinema.Slug, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Showing of cinema '{showing.CinemaSlug}' cannot be stored for cinema '{cinema.Slug}'.");
                }

                gathered.Add(version is not null && showing.Language is null ? showing with { Language = version } : showing);
            }
        }

        int showingCount = 0;
        foreach (FilmEntity film in filmOrder)
        {
            // The legacy output step: one row per day, language, screen and attributes, with all its times.
            foreach (ScrapedShowing showing in ShowingConsolidator.Consolidate(showingsByFilm[film]))
            {
                _db.Showings.Add(new ShowingEntity
                {
                    Film = film,
                    CinemaSlug = cinema.Slug,
                    Date = showing.Date,
                    TimesJson = JsonSerializer.Serialize(
                        showing.Times.Select(t => t.ToString(TimeFormat, CultureInfo.InvariantCulture))),
                    Screen = showing.Screen,
                    Language = showing.Language,
                    SourceUrl = showing.SourceUrl,
                    SessionAttributesJson = JsonSerializer.Serialize(showing.SessionAttributes),
                });
                showingCount++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SaveOutcome { Films = films.Count, Showings = showingCount, ShowingsReplaced = true };
    }

    /// <inheritdoc />
    public async Task<int> ListCinemasAsync(IReadOnlyList<Cinema> cinemas, IReadOnlySet<string> withoutShowtimes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        ArgumentNullException.ThrowIfNull(withoutShowtimes);

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int deleted = 0;
        foreach (Cinema cinema in cinemas)
        {
            CinemaEntity row = await UpsertCinemaAsync(cinema, cancellationToken).ConfigureAwait(false);
            if (withoutShowtimes.Contains(cinema.Slug))
            {
                deleted += await _db.Showings.Where(s => s.CinemaSlug == cinema.Slug).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                row.ShowingsUpdatedAtUtc = null;
            }
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Cinema>> GetCinemasAsync(CancellationToken cancellationToken)
    {
        List<CinemaEntity> rows = await _db.Cinemas.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(c => new Cinema
        {
            Slug = c.Slug,
            Name = c.Name,
            City = c.City,
            Address = c.Address,
            Region = c.Region,
            Province = c.Province,
            Latitude = c.Latitude,
            Longitude = c.Longitude,
            Website = c.Website,
            Chain = c.Chain,
            ShowingsUpdatedAt = c.ShowingsUpdatedAtUtc is DateTime updated
                ? new DateTimeOffset(DateTime.SpecifyKind(updated, DateTimeKind.Utc))
                : null,
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CalendarDay>> GetCalendarAsync(CancellationToken cancellationToken)
    {
        // A showing whose times are an empty list does not put its cinema on the day.
        var pairs = await _db.Showings.AsNoTracking()
            .Where(s => s.TimesJson != "[]")
            .Select(s => new { s.Date, s.CinemaSlug })
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return pairs
            .GroupBy(p => p.Date)
            .OrderBy(g => g.Key)
            .Select(g => new CalendarDay(g.Key, [.. g.Select(p => p.CinemaSlug).Order(StringComparer.Ordinal)]))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CinemaDayProgramme>> GetDayProgrammesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var rows = await _db.Showings.AsNoTracking()
            .Where(s => s.Date == date && s.TimesJson != "[]")
            .Select(s => new { s.CinemaSlug, s.FilmId, s.TimesJson })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .GroupBy(r => r.CinemaSlug, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CinemaDayProgramme(
                g.Key,
                g.Select(r => r.FilmId).Distinct().Count(),
                [.. g.SelectMany(r => ReadTimes(r.TimesJson)).Distinct().Order()]))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Film>> GetFilmsAsync(DateOnly? date, CancellationToken cancellationToken)
    {
        IQueryable<FilmEntity> query = _db.Films.AsNoTracking()
            .Where(f => _db.Showings.Any(s => s.FilmId == f.Id && (date == null || s.Date == date)));

        List<FilmEntity> rows = await query.OrderBy(f => f.Title).ThenBy(f => f.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, ImageSize> sizes = await PosterSizes.ReadAsync(_db, rows.Select(f => f.Poster), cancellationToken).ConfigureAwait(false);
        Dictionary<string, string> images = await StoredImages.KeysAsync(
            _db, rows.SelectMany(f => new[] { f.Poster, f.CataloguePoster, f.Backdrop }), cancellationToken).ConfigureAwait(false);
        return rows.Select(f => ToFilm(f, sizes, images)).ToList();
    }

    /// <inheritdoc />
    public async Task<Film?> GetFilmBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slug);

        FilmEntity? row = await _db.Films.AsNoTracking().FirstOrDefaultAsync(f => f.Slug == slug, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        return ToFilm(
            row,
            await PosterSizes.ReadAsync(_db, [row.Poster], cancellationToken).ConfigureAwait(false),
            await StoredImages.KeysAsync(_db, [row.Poster, row.CataloguePoster, row.Backdrop], cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Showing>> GetShowingsAsync(DateOnly? date, string? cinemaSlug, int? filmId, CancellationToken cancellationToken)
    {
        IQueryable<ShowingEntity> query = _db.Showings.AsNoTracking();
        if (date is not null)
        {
            query = query.Where(s => s.Date == date);
        }

        if (!string.IsNullOrEmpty(cinemaSlug))
        {
            query = query.Where(s => s.CinemaSlug == cinemaSlug);
        }

        if (filmId is not null)
        {
            query = query.Where(s => s.FilmId == filmId);
        }

        List<ShowingEntity> rows = await query
            .OrderBy(s => s.Date).ThenBy(s => s.CinemaSlug).ThenBy(s => s.FilmId).ThenBy(s => s.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return rows.Select(s => new Showing
        {
            FilmId = s.FilmId,
            CinemaSlug = s.CinemaSlug,
            Date = s.Date,
            Times = ReadTimes(s.TimesJson),
            Screen = s.Screen,
            Language = s.Language,
            SourceUrl = s.SourceUrl,
            SessionAttributes = ReadStrings(s.SessionAttributesJson),
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<DatasetInfo> GetDatasetInfoAsync(CancellationToken cancellationToken)
    {
        return new DatasetInfo
        {
            Cinemas = await _db.Cinemas.CountAsync(cancellationToken).ConfigureAwait(false),
            Films = await _db.Films.CountAsync(cancellationToken).ConfigureAwait(false),
            Showings = await _db.Showings.CountAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    /// <inheritdoc />
    public async Task<int> ExpireBackdropsAsync(DateTimeOffset madeBefore, CancellationToken cancellationToken)
    {
        DateTime limit = madeBefore.UtcDateTime;
        return await _db.Films
            .Where(f => f.BackdropFetchedAtUtc != null && f.BackdropFetchedAtUtc < limit)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(f => f.Backdrop, (string?)null)
                    .SetProperty(f => f.BackdropFetchedAtUtc, (DateTime?)null)
                    .SetProperty(f => f.CataloguePoster, (string?)null)
                    .SetProperty(f => f.CatalogueTitle, (string?)null),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Film>> GetFilmsNeedingBackdropAsync(CancellationToken cancellationToken)
    {
        List<FilmEntity> rows = await _db.Films.AsNoTracking()
            .Where(f => f.Backdrop == null && f.BackdropFetchedAtUtc == null && _db.Showings.Any(s => s.FilmId == f.Id))
            .OrderBy(f => f.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Select(f => ToFilm(f, new Dictionary<string, ImageSize>())).ToList();
    }

    /// <inheritdoc />
    public async Task SaveBackdropAsync(int filmId, string? backdropUrl, string? posterUrl, string? catalogueTitle, DateTimeOffset madeAt, CancellationToken cancellationToken)
    {
        FilmEntity film = await _db.Films.FindAsync([filmId], cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"There is no film {filmId}.");

        // Data from a cinema is never replaced by data from a catalogue (NFR-13).
        if (film.Backdrop is not null && film.BackdropFetchedAtUtc is null)
        {
            return;
        }

        film.Backdrop = backdropUrl;
        film.BackdropFetchedAtUtc = madeAt.UtcDateTime;
        film.CataloguePoster = posterUrl;
        film.CatalogueTitle = catalogueTitle;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<int> ExpireTrailersAsync(DateTimeOffset confirmedBefore, CancellationToken cancellationToken)
    {
        DateTime limit = confirmedBefore.UtcDateTime;
        await _db.Films
            .Where(f => f.CatalogueDescription != null && (f.TrailerCheckedAtUtc == null || f.TrailerCheckedAtUtc < limit))
            .ExecuteUpdateAsync(update => update.SetProperty(f => f.CatalogueDescription, (string?)null), cancellationToken)
            .ConfigureAwait(false);
        return await _db.Films
            .Where(f => f.TrailerKey != null && (f.TrailerCheckedAtUtc == null || f.TrailerCheckedAtUtc < limit))
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(f => f.TrailerKey, (string?)null)
                    .SetProperty(f => f.TrailerLanguage, (string?)null),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Film>> GetFilmsToCheckTrailerAsync(DateTimeOffset checkedBefore, CancellationToken cancellationToken)
    {
        DateTime limit = checkedBefore.UtcDateTime;
        List<FilmEntity> rows = await _db.Films.AsNoTracking()
            .Where(f => (f.TrailerCheckedAtUtc == null || f.TrailerCheckedAtUtc < limit) && _db.Showings.Any(s => s.FilmId == f.Id))
            .OrderBy(f => f.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Select(f => ToFilm(f, new Dictionary<string, ImageSize>())).ToList();
    }

    /// <inheritdoc />
    public async Task SaveTrailerAsync(int filmId, string? key, string? language, int? tmdbId, string? overview, DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        FilmEntity film = await _db.Films.FindAsync([filmId], cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"There is no film {filmId}.");

        bool valid = TrailerKey.IsValid(key) && language is not null && TrailerKey.Languages.Contains(language);
        film.TrailerKey = valid ? key : null;
        film.TrailerLanguage = valid ? language : null;
        film.TrailerCheckedAtUtc = checkedAt.UtcDateTime;
        film.TmdbId = tmdbId is > 0 ? tmdbId : null;
        film.CatalogueDescription = string.IsNullOrWhiteSpace(overview) ? null : overview.Trim();
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one film of the films that are one (<see cref="FilmTitleKeys.MergeDuplicatesAsync"/>): run after the trailers,
    /// whose lookup gives the id of the catalogue, so that a film stored twice is one again in the same run. Returns how
    /// many films were removed.
    /// </summary>
    public async Task<int> MergeSameFilmsAsync(CancellationToken cancellationToken)
    {
        // Every change is saved already. The rows tracked so far are let go: the merge moves showings in the database,
        // and a showing still tracked with the film removed would be deleted with it.
        _db.ChangeTracker.Clear();
        return await FilmTitleKeys.MergeDuplicatesAsync(_db, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task RecordFailuresAsync(IReadOnlyList<ConnectorError> errors, int pass, CancellationToken cancellationToken) =>
        ScrapeFailures.RecordAsync(_db, errors, pass, cancellationToken);

    /// <inheritdoc />
    public Task<int> RecordOutcomeAsync(string cinemaSlug, bool failed, CancellationToken cancellationToken) =>
        ScrapeFailures.RecordOutcomeAsync(_db, cinemaSlug, failed, _clock.GetUtcNow(), cancellationToken);

    /// <inheritdoc />
    public Task<FailureReport> GetFailureReportAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken) =>
        ScrapeFailures.ReportAsync(_db, since, limit, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetImagesToFetchAsync(DateTimeOffset refreshBefore, DateTimeOffset unreadableBefore, CancellationToken cancellationToken) =>
        StoredImages.ToFetchAsync(_db, refreshBefore, unreadableBefore, cancellationToken);

    /// <inheritdoc />
    public Task SaveImageAsync(string url, StoredImage? image, DateTimeOffset fetchedAt, CancellationToken cancellationToken) =>
        StoredImages.SaveAsync(_db, url, image, fetchedAt, cancellationToken);

    /// <inheritdoc />
    public Task<int> PurgeImagesAsync(DateTimeOffset keptBefore, CancellationToken cancellationToken) =>
        StoredImages.PurgeAsync(_db, keptBefore, cancellationToken);

    /// <inheritdoc />
    public Task<StoredImage?> GetImageAsync(string key, CancellationToken cancellationToken) =>
        StoredImages.GetAsync(_db, key, cancellationToken);

    /// <inheritdoc />
    public Task<int> PruneFailuresAsync(DateTimeOffset recordedBefore, CancellationToken cancellationToken) =>
        ScrapeFailures.PruneAsync(_db, recordedBefore, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetPostersToMeasureAsync(IEnumerable<string> urls, DateTimeOffset unreadableBefore, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(urls);
        List<string> wanted = [.. urls.Distinct(StringComparer.Ordinal)];
        DateTime before = unreadableBefore.UtcDateTime;
        HashSet<string> known = [.. await _db.PosterSizes.AsNoTracking()
            .Where(p => wanted.Contains(p.Url) && (p.Width != null || p.CheckedAtUtc >= before))
            .Select(p => p.Url)
            .ToListAsync(cancellationToken).ConfigureAwait(false)];
        return [.. wanted.Where(url => !known.Contains(url))];
    }

    /// <inheritdoc />
    public async Task SavePosterSizeAsync(string url, ImageSize? size, DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        PosterSizeEntity? row = await _db.PosterSizes.FindAsync([url], cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new PosterSizeEntity { Url = url };
            _db.PosterSizes.Add(row);
        }

        row.Width = size?.Width;
        row.Height = size?.Height;
        row.CheckedAtUtc = checkedAt.UtcDateTime;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // The poster shown is the one of the cinemas, or the one of the catalogue when that is missing, small or a scene
    // (PosterChoice.ShowsCataloguePoster). Both stay stored.
    // The keys of the kept copies go with the addresses; a list without them (empty keys) has no copies.
    private static Film ToFilm(FilmEntity f, IReadOnlyDictionary<string, ImageSize> sizes, IReadOnlyDictionary<string, string>? images = null)
    {
        string? poster = f.CataloguePoster is not null
            && PosterChoice.ShowsCataloguePoster(f.Poster is not null, f.Poster is not null && sizes.TryGetValue(f.Poster, out ImageSize size) ? size : null)
                ? f.CataloguePoster
                : f.Poster;
        images ??= new Dictionary<string, string>();
        return new Film
        {
            Id = f.Id,
            Slug = f.Slug ?? string.Empty,
            Title = TitleChoice.Displayed(f.Title, f.CatalogueTitle),
            TitleNormalized = f.TitleNormalized,
            OriginalTitle = f.OriginalTitle,
            Poster = poster,
            Backdrop = f.Backdrop,
            // Without a copy of the poster chosen, the copy of the other one, if there is one.
            PosterImage = StoredImages.KeyOf(poster, images) ?? StoredImages.KeyOf(poster == f.Poster ? f.CataloguePoster : f.Poster, images),
            BackdropImage = StoredImages.KeyOf(f.Backdrop, images),
            Description = f.Description,
            CatalogueDescription = f.CatalogueDescription,
            Director = f.Director,
            DurationMinutes = f.DurationMinutes,
            Genres = ReadStrings(f.GenresJson),
            TrailerKey = f.TrailerKey,
            TrailerLanguage = f.TrailerKey is null ? null : f.TrailerLanguage,
        };
    }

    private static List<TimeOnly> ReadTimes(string json) =>
        ReadStrings(json).Select(t => TimeOnly.ParseExact(t, TimeFormat, CultureInfo.InvariantCulture)).ToList();

    private static List<string> ReadStrings(string json)
    {
        return JsonSerializer.Deserialize<List<string>>(json) ?? [];
    }

    private async Task<CinemaEntity> UpsertCinemaAsync(Cinema cinema, CancellationToken cancellationToken)
    {
        CinemaEntity? entity = await _db.Cinemas.FindAsync([cinema.Slug], cancellationToken).ConfigureAwait(false);
        if (entity is null)
        {
            entity = new CinemaEntity
            {
                Slug = cinema.Slug,
                Name = cinema.Name,
                City = cinema.City,
                Address = cinema.Address,
                Region = cinema.Region,
                Province = cinema.Province,
                Latitude = cinema.Latitude,
                Longitude = cinema.Longitude,
                Website = cinema.Website,
                Chain = cinema.Chain,
            };
            _db.Cinemas.Add(entity);
            return entity;
        }

        entity.Name = cinema.Name;
        entity.City = cinema.City;
        entity.Address = cinema.Address;
        entity.Region = cinema.Region;
        entity.Province = cinema.Province ?? entity.Province;
        entity.Latitude = cinema.Latitude;
        entity.Longitude = cinema.Longitude;
        entity.Website = cinema.Website ?? entity.Website;
        // The chain comes from the catalog, which is the reference: a cinema that leaves a chain loses it.
        entity.Chain = cinema.Chain;
        return entity;
    }

    // "I SWEAR – È PIÙ FORTE DI ME" is the film stored as "I swear" when the durations and the directors agree
    // (TitleMatcher.AreSameFilm). The candidates are the films whose key starts with the key of the first part of the title.
    private async Task<FilmEntity?> FindWithSubtitleAsync(ScrapedFilm scraped, Dictionary<string, FilmEntity> seen, CancellationToken cancellationToken)
    {
        string main = TitleNormalizer.MainKey(scraped.TitleNormalized);
        if (main.Length == 0)
        {
            return null;
        }

        List<FilmEntity> stored = await _db.Films.Where(f => f.TitleKey.StartsWith(main)).OrderBy(f => f.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return stored.Concat(seen.Values.Where(f => f.Id == 0)).FirstOrDefault(f => TitleMatcher.AreSameFilm(
            f.TitleNormalized, f.DurationMinutes, f.Director, scraped.TitleNormalized, scraped.DurationMinutes, scraped.Director));
    }

    private async Task<FilmEntity> UpsertFilmAsync(ScrapedFilm scraped, Dictionary<string, FilmEntity> seen, CancellationToken cancellationToken)
    {
        string key = TitleNormalizer.Key(scraped.TitleNormalized);
        if (!seen.TryGetValue(key, out FilmEntity? entity))
        {
            entity = await _db.Films.FirstOrDefaultAsync(f => f.TitleKey == key, cancellationToken).ConfigureAwait(false)
                ?? await _db.Films.FirstOrDefaultAsync(f => _db.FilmAliases.Any(a => a.TitleKey == key && a.FilmId == f.Id), cancellationToken).ConfigureAwait(false)
                ?? await FindWithSubtitleAsync(scraped, seen, cancellationToken).ConfigureAwait(false);
            if (entity is null)
            {
                entity = new FilmEntity
                {
                    Title = scraped.Title,
                    TitleNormalized = scraped.TitleNormalized,
                    TitleKey = key,
                    Slug = await FilmSlugs.NextFreeAsync(_db, scraped.Title, cancellationToken).ConfigureAwait(false),
                };
                _db.Films.Add(entity);
            }

            seen[key] = entity;
        }

        // Newer scrapes refine the stored values but never blank them out. Of two titles of the same film, the better
        // written one is kept ("Succederà questa notte" rather than "Succedera Questa Notte" or "… - VOS").
        if (TitleNormalizer.PreferredTitle(entity.Title, scraped.Title) == scraped.Title)
        {
            entity.Title = scraped.Title;
            entity.TitleNormalized = scraped.TitleNormalized;

            // The key follows the title shown when no other film has it, so that the films stored are found by it.
            if (entity.TitleKey != key && !seen.Any(s => s.Key == key && s.Value != entity)
                && !await _db.Films.AnyAsync(f => f.TitleKey == key && f.Id != entity.Id, cancellationToken).ConfigureAwait(false))
            {
                // The other title keeps finding the film: "I swear" after the film became "I Swear - È più forte di me".
                await FilmAliases.RememberAsync(_db, entity.TitleKey, entity, cancellationToken).ConfigureAwait(false);
                entity.TitleKey = key;
            }
        }

        entity.OriginalTitle = scraped.OriginalTitle ?? entity.OriginalTitle;
        // Of two posters of one film, the one with the shape of a poster and the taller (PosterChoice).
        if (scraped.Poster is not null && entity.Poster is not null && scraped.Poster != entity.Poster)
        {
            Dictionary<string, ImageSize> sizes = await PosterSizes.ReadAsync(_db, [entity.Poster, scraped.Poster], cancellationToken).ConfigureAwait(false);
            entity.Poster = PosterSizes.Better(entity.Poster, scraped.Poster, sizes);
        }
        else
        {
            entity.Poster = scraped.Poster ?? entity.Poster;
        }
        if (scraped.Backdrop is not null)
        {
            // A backdrop from a cinema replaces a looked up one and does not expire.
            entity.Backdrop = scraped.Backdrop;
            entity.BackdropFetchedAtUtc = null;

            // The lookup ends here, and its poster with it: without a date it would never expire.
            entity.CataloguePoster = null;
            entity.CatalogueTitle = null;
        }

        entity.Description = scraped.Description ?? entity.Description;
        entity.Director = scraped.Director ?? entity.Director;
        entity.DurationMinutes = scraped.DurationMinutes ?? entity.DurationMinutes;
        if (scraped.Genres.Count > 0)
        {
            entity.GenresJson = JsonSerializer.Serialize(scraped.Genres);
        }

        return entity;
    }
}
