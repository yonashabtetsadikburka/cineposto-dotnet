using System.Globalization;
using CinePosto.Infrastructure.Catalog;

namespace CinePosto.Scraper;

/// <summary>Where the scraper takes its data from.</summary>
internal enum ScraperMode
{
    /// <summary>Saved responses read from disk; no network is used.</summary>
    Fixtures,

    /// <summary>The real websites of the cinemas.</summary>
    Live,
}

/// <summary>Scraper configuration, read from environment variables.</summary>
internal sealed record ScraperSettings
{
    public const string DefaultUserAgent = "CinePosto/0.1";

    /// <summary>The value of <c>SCRAPER_CINEMAS</c> that names every cinema that may run in the chosen mode.</summary>
    public const string AllCinemas = "all";

    public required ScraperMode Mode { get; init; }

    public required string DatabasePath { get; init; }

    /// <summary>
    /// <c>CINEPOSTO_DB_SHARE_PATH</c>: the database file on a file share (ADR 0005), or <see langword="null"/>. When set,
    /// the file is copied to <see cref="DatabasePath"/> before the run, replacing it, and put back after.
    /// </summary>
    public string? DatabaseSharePath { get; init; }

    /// <summary>Slugs of the cinemas of the run, or <see langword="null"/> for all of them (fixtures mode only).</summary>
    public IReadOnlySet<string>? Cinemas { get; init; }

    /// <summary>Folder with the saved responses of Clarici. It also sets the days of the run.</summary>
    public string? ClariciFixturesDirectory { get; init; }

    /// <summary>Folder with the saved responses of UCI. Its responses must cover the days of the run.</summary>
    public string? UciFixturesDirectory { get; init; }

    /// <summary>Folder with the saved responses of The Space, one folder per venue. They must cover the days of the run.</summary>
    public string? TheSpaceFixturesDirectory { get; init; }

    /// <summary>Folder with the saved pages of the cinemas read from their website. They must cover the days of the run.</summary>
    public string? PageFixturesDirectory { get; init; }

    /// <summary>Folder with the saved answers of the TMDB API.</summary>
    public string? TmdbFixturesDirectory { get; init; }

    /// <summary>
    /// TMDB API read access token, a secret. Used in live mode only; without it no backdrop is looked up. It is left out
    /// of <see cref="ToString"/> and must never be written to a log.
    /// </summary>
    public string? TmdbReadToken { get; init; }

    public required string UserAgent { get; init; }

    public required TimeSpan HttpTimeout { get; init; }

    /// <summary>Only the mode: a record would otherwise print every value, the token included.</summary>
    public override string ToString() => $"{nameof(ScraperSettings)} {{ {nameof(Mode)} = {Mode} }}";

    /// <summary>
    /// Reads the settings. There is no default mode, so the scraper never reaches the network by accident.
    /// Returns <see langword="false"/> with a message when the configuration is not usable.
    /// </summary>
    public static bool TryParse(Func<string, string?> getVariable, out ScraperSettings? settings, out string? error)
    {
        settings = null;

        string? modeText = getVariable("SCRAPER_MODE");
        ScraperMode mode;
        if (string.Equals(modeText, "fixtures", StringComparison.OrdinalIgnoreCase))
        {
            mode = ScraperMode.Fixtures;
        }
        else if (string.Equals(modeText, "live", StringComparison.OrdinalIgnoreCase))
        {
            mode = ScraperMode.Live;
        }
        else
        {
            error = "SCRAPER_MODE must be 'fixtures' or 'live'.";
            return false;
        }

        string? clariciFixturesDirectory = getVariable("SCRAPER_CLARICI_FIXTURES_DIR");
        if (mode == ScraperMode.Fixtures && string.IsNullOrWhiteSpace(clariciFixturesDirectory))
        {
            error = "SCRAPER_CLARICI_FIXTURES_DIR is required when SCRAPER_MODE is 'fixtures'.";
            return false;
        }

        string? uciFixturesDirectory = getVariable("SCRAPER_UCI_FIXTURES_DIR");
        if (mode == ScraperMode.Fixtures && string.IsNullOrWhiteSpace(uciFixturesDirectory))
        {
            error = "SCRAPER_UCI_FIXTURES_DIR is required when SCRAPER_MODE is 'fixtures'.";
            return false;
        }

        string? theSpaceFixturesDirectory = getVariable("SCRAPER_THESPACE_FIXTURES_DIR");
        if (mode == ScraperMode.Fixtures && string.IsNullOrWhiteSpace(theSpaceFixturesDirectory))
        {
            error = "SCRAPER_THESPACE_FIXTURES_DIR is required when SCRAPER_MODE is 'fixtures'.";
            return false;
        }

        string? pageFixturesDirectory = getVariable("SCRAPER_PAGES_FIXTURES_DIR");
        if (mode == ScraperMode.Fixtures && string.IsNullOrWhiteSpace(pageFixturesDirectory))
        {
            error = "SCRAPER_PAGES_FIXTURES_DIR is required when SCRAPER_MODE is 'fixtures'.";
            return false;
        }

        string? tmdbFixturesDirectory = getVariable("SCRAPER_TMDB_FIXTURES_DIR");
        if (mode == ScraperMode.Fixtures && string.IsNullOrWhiteSpace(tmdbFixturesDirectory))
        {
            error = "SCRAPER_TMDB_FIXTURES_DIR is required when SCRAPER_MODE is 'fixtures'.";
            return false;
        }

        // The saved answers need no token: in fixtures mode a real one is not even read.
        string? tmdbReadToken = mode == ScraperMode.Live ? getVariable("TMDB_READ_TOKEN")?.Trim() : null;
        if (tmdbReadToken?.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')) == true)
        {
            // The value is not repeated in the message, because it is a secret.
            error = "TMDB_READ_TOKEN has characters that a token cannot have.";
            return false;
        }

        double timeoutSeconds = 30;
        string? timeoutText = getVariable("SCRAPER_HTTP_TIMEOUT_SECONDS");
        if (!string.IsNullOrWhiteSpace(timeoutText)
            && !(double.TryParse(timeoutText, NumberStyles.Float, CultureInfo.InvariantCulture, out timeoutSeconds)
                 && timeoutSeconds is >= 1 and <= 300))
        {
            error = "SCRAPER_HTTP_TIMEOUT_SECONDS must be a number between 1 and 300.";
            return false;
        }

        if (!TryReadCinemas(getVariable("SCRAPER_CINEMAS"), mode, out IReadOnlySet<string>? cinemas, out error))
        {
            return false;
        }

        string? databasePath = getVariable("CINEPOSTO_DB_PATH");
        databasePath = string.IsNullOrWhiteSpace(databasePath) ? "cineposto.db" : databasePath;
        string? sharePath = getVariable("CINEPOSTO_DB_SHARE_PATH");
        sharePath = string.IsNullOrWhiteSpace(sharePath) ? null : sharePath.Trim();
        if (sharePath is not null && string.Equals(Path.GetFullPath(sharePath), Path.GetFullPath(databasePath), StringComparison.OrdinalIgnoreCase))
        {
            error = "CINEPOSTO_DB_SHARE_PATH must be another file than CINEPOSTO_DB_PATH: SQLite must not be opened on the share.";
            return false;
        }

        string? userAgent = getVariable("SCRAPER_USER_AGENT");

        settings = new ScraperSettings
        {
            Mode = mode,
            DatabasePath = databasePath,
            DatabaseSharePath = sharePath,
            Cinemas = cinemas,
            ClariciFixturesDirectory = clariciFixturesDirectory,
            UciFixturesDirectory = uciFixturesDirectory,
            TheSpaceFixturesDirectory = theSpaceFixturesDirectory,
            PageFixturesDirectory = pageFixturesDirectory,
            TmdbFixturesDirectory = tmdbFixturesDirectory,
            TmdbReadToken = string.IsNullOrEmpty(tmdbReadToken) ? null : tmdbReadToken,
            UserAgent = string.IsNullOrWhiteSpace(userAgent) ? DefaultUserAgent : userAgent,
            HttpTimeout = TimeSpan.FromSeconds(timeoutSeconds),
        };
        error = null;
        return true;
    }

    /// <summary>
    /// Reads the slugs separated by commas, or <see cref="AllCinemas"/>. Live mode has no default, so that the real websites
    /// are never called by accident, and "all" leaves out the cinemas that must not run live.
    /// </summary>
    private static bool TryReadCinemas(string? text, ScraperMode mode, out IReadOnlySet<string>? cinemas, out string? error)
    {
        cinemas = null;
        error = null;

        string[] slugs = (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (slugs.Length == 0)
        {
            if (mode == ScraperMode.Live)
            {
                error = "SCRAPER_CINEMAS is required when SCRAPER_MODE is 'live': name the cinemas to scrape, separated by commas, or write 'all'.";
            }

            return error is null;
        }

        if (slugs is [AllCinemas])
        {
            cinemas = mode == ScraperMode.Live
                ? CinemaCatalog.WithConnector.Select(c => c.Slug).ToHashSet(StringComparer.Ordinal)
                : null;
            return true;
        }

        string? unknown = slugs.FirstOrDefault(slug => CinemaCatalog.Find(slug) is null);
        if (unknown is not null)
        {
            error = $"SCRAPER_CINEMAS has an unknown cinema: '{unknown}'. Known cinemas: {string.Join(", ", CinemaCatalog.WithConnector.Select(c => c.Slug))}.";
            return false;
        }

        string? listedOnly = slugs.FirstOrDefault(slug => CinemaCatalog.ListedOnly.Any(c => string.Equals(c.Slug, slug, StringComparison.Ordinal)));
        if (listedOnly is not null)
        {
            error = $"SCRAPER_CINEMAS has '{listedOnly}', which has no connector: the site only lists it (docs/01-analysis/requirements.md, section 9).";
            return false;
        }

        cinemas = slugs.ToHashSet(StringComparer.Ordinal);
        return true;
    }
}
