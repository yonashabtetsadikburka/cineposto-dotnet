namespace CinePosto.Infrastructure.Persistence;

/// <summary>Row of the <c>cinemas</c> table.</summary>
internal sealed class CinemaEntity
{
    public required string Slug { get; set; }

    public required string Name { get; set; }

    public required string City { get; set; }

    public required string Address { get; set; }

    public required string Region { get; set; }

    /// <summary>Name of the province, or null when it is not known.</summary>
    public string? Province { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? Website { get; set; }

    /// <summary>The chain (<c>CinemaChains</c>), or null for an independent cinema.</summary>
    public string? Chain { get; set; }

    /// <summary>When the showings were last replaced by a successful scrape (UTC); null until that happens.</summary>
    public DateTime? ShowingsUpdatedAtUtc { get; set; }

    /// <summary>How many runs in a row failed for this cinema without any film (FR-13); 0 after a run that did not.</summary>
    public int ConsecutiveFailures { get; set; }

    /// <summary>When the last run that failed for this cinema ended (UTC); null when none did.</summary>
    public DateTime? LastFailureAtUtc { get; set; }
}

/// <summary>Row of the <c>films</c> table. Genres are stored as a JSON array of strings.</summary>
internal sealed class FilmEntity
{
    public int Id { get; set; }

    public required string Title { get; set; }

    public required string TitleNormalized { get; set; }

    /// <summary>Matching key computed from the normalized title; unique across the catalog.</summary>
    public required string TitleKey { get; set; }

    /// <summary>
    /// Name of the film in web addresses; unique across the catalog and never changed once set. Null only for rows
    /// stored before the column existed, until <see cref="FilmSlugs.AssignMissingAsync"/> fills them.
    /// </summary>
    public string? Slug { get; set; }

    public string? OriginalTitle { get; set; }

    public string? Poster { get; set; }

    public string? Backdrop { get; set; }

    /// <summary>
    /// When the backdrop was looked up in an external catalogue (UTC), also when nothing was found. Null when no lookup
    /// is stored, and for a backdrop that came from a cinema.
    /// </summary>
    public DateTime? BackdropFetchedAtUtc { get; set; }

    /// <summary>
    /// The poster found by the same lookup as the backdrop (TMDB), kept apart from <see cref="Poster"/>, the poster of the
    /// cinemas, which it never replaces (NFR-13). It is shown when the poster of the cinemas is missing, small or not
    /// upright, and expires with the lookup.
    /// </summary>
    public string? CataloguePoster { get; set; }

    /// <summary>
    /// The title found by the same lookup (TMDB, in Italian), kept apart from <see cref="Title"/>. It is shown only when it
    /// is the same title written differently (<see cref="Domain.Text.TitleChoice"/>), and expires with the lookup.
    /// </summary>
    public string? CatalogueTitle { get; set; }

    /// <summary>
    /// The YouTube video id of the trailer found in TMDB (<see cref="Domain.Text.TrailerKey"/>). Checked again on every
    /// update and deleted when TMDB has it no more, or when it was not confirmed for too long.
    /// </summary>
    public string? TrailerKey { get; set; }

    /// <summary>The language of <see cref="TrailerKey"/>: <c>it</c> or <c>en</c>.</summary>
    public string? TrailerLanguage { get; set; }

    /// <summary>When TMDB last answered about the trailer (UTC), also when it had none. Null when never asked.</summary>
    public DateTime? TrailerCheckedAtUtc { get; set; }

    /// <summary>
    /// The id of the film in TMDB, found with the trailer: null when TMDB found no film for the title, or was never asked.
    /// Two films with one id and one first part of the title are one film (<see cref="Domain.Text.TitleMatcher.AreSameCatalogueFilm"/>).
    /// </summary>
    public int? TmdbId { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// The synopsis found by the trailer lookup (TMDB, in Italian), kept apart from <see cref="Description"/>, the synopsis
    /// of the cinemas, which it never replaces (NFR-13). It is shown only when no cinema describes the film, is replaced on
    /// every check of the trailer, and expires with the trailer (<see cref="TrailerCheckedAtUtc"/>).
    /// </summary>
    public string? CatalogueDescription { get; set; }

    public string? Director { get; set; }

    public int? DurationMinutes { get; set; }

    public string GenresJson { get; set; } = "[]";
}

/// <summary>
/// Row of the <c>film_aliases</c> table: the key of a title under which a film was stored before it was made one with
/// another (<see cref="FilmTitleKeys.MergeDuplicatesAsync"/>), so that the next scrape of that title finds the film kept
/// instead of storing it again. "iswear" is the film "I Swear - È più forte di me" once the two were made one.
/// </summary>
internal sealed class FilmAliasEntity
{
    public required string TitleKey { get; set; }

    public int FilmId { get; set; }

    public FilmEntity? Film { get; set; }
}

/// <summary>Row of the <c>showings</c> table. Times are stored as a JSON array of <c>HH:mm</c> strings.</summary>
internal sealed class ShowingEntity
{
    public int Id { get; set; }

    public int FilmId { get; set; }

    public FilmEntity? Film { get; set; }

    public required string CinemaSlug { get; set; }

    public CinemaEntity? Cinema { get; set; }

    public DateOnly Date { get; set; }

    public string TimesJson { get; set; } = "[]";

    public string? Screen { get; set; }

    public string? Language { get; set; }

    public string? SourceUrl { get; set; }

    public string SessionAttributesJson { get; set; } = "[]";
}

/// <summary>
/// Row of the <c>poster_sizes</c> table: the size of a poster image, read once. Width and height are null when the image
/// could not be read.
/// </summary>
internal sealed class PosterSizeEntity
{
    public required string Url { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    /// <summary>When the image was read (UTC).</summary>
    public DateTime CheckedAtUtc { get; set; }
}

/// <summary>
/// Row of the <c>images</c> table: the kept copy of an image of a film, by the address it comes from. Without a key the
/// image could not be read when it was asked.
/// </summary>
internal sealed class ImageEntity
{
    public required string Url { get; set; }

    /// <summary>The SHA-256 of <see cref="Bytes"/> (<see cref="Domain.Images.ImageFile.KeyOf"/>), or null.</summary>
    public string? Key { get; set; }

    public string? ContentType { get; set; }

    public byte[]? Bytes { get; set; }

    /// <summary>When the image was downloaded, or found unreadable (UTC).</summary>
    public DateTime FetchedAtUtc { get; set; }
}

/// <summary>Row of the <c>scrape_failures</c> table: one failure of a cinema in a run of the scraper (FR-11).</summary>
internal sealed class ScrapeFailureEntity
{
    public int Id { get; set; }

    public required string CinemaSlug { get; set; }

    /// <summary>When the failure happened (UTC).</summary>
    public DateTime OccurredAtUtc { get; set; }

    /// <summary>1 for the first pass of the run, 2 for the second.</summary>
    public int Pass { get; set; }

    public required string Phase { get; set; }

    public required string ExceptionType { get; set; }

    public string? Url { get; set; }

    public string? Detail { get; set; }
}
