using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CinePosto.Connectors.Clarici;
using CinePosto.Connectors.Images;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Connectors.TheSpace;
using CinePosto.Connectors.Tmdb;
using CinePosto.Connectors.Uci;
using CinePosto.Domain.Abstractions;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using CinePosto.Scraper.Fixtures;

namespace CinePosto.Scraper;

/// <summary>
/// Entry point logic of the scraper. Exit codes: 0 success, 1 a cinema failed without producing films,
/// 2 invalid configuration, 3 database error (the share of the database included), 130 cancelled.
/// </summary>
internal static class ScraperApp
{
    public const int ExitOk = 0;
    public const int ExitCinemaFailed = 1;
    public const int ExitConfiguration = 2;
    public const int ExitDatabase = 3;
    public const int ExitCancelled = 130;

    /// <summary>Wait before the second pass of the live mode, which runs again the cinemas that failed (NFR-04).</summary>
    internal static readonly TimeSpan SecondPassDelay = TimeSpan.FromMinutes(5);

    /// <summary>How long the failures of the scraper are kept (FR-11).</summary>
    internal static readonly TimeSpan FailureLogRetention = TimeSpan.FromDays(90);

    /// <summary>
    /// The largest page or JSON answer that is read; a larger one is a failed request. The longest real ones are far
    /// smaller. The images have their own limit.
    /// </summary>
    internal const int MaxAnswerBytes = 10 * 1024 * 1024;

    // In fixtures mode nothing is sent anywhere: the token is a placeholder, and the images point to an address that
    // does not exist, so that the web page does not contact TMDB either.
    private const string FixtureTmdbToken = "fixtures-need-no-token";
    private const string FixtureImageBaseUrl = "https://example.test/tmdb";

    public static async Task<int> RunAsync(
        Func<string, string?> getVariable,
        TextWriter output,
        TextWriter error,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!ScraperSettings.TryParse(getVariable, out ScraperSettings? settings, out string? settingsError))
        {
            await error.WriteLineAsync(settingsError).ConfigureAwait(false);
            return ExitConfiguration;
        }

        ClariciOptions clariciOptions = new();
        UciOptions uciOptions = new();
        TheSpaceOptions theSpaceCorciano = TheSpaceOptions.Corciano;
        TheSpaceOptions theSpaceTerni = TheSpaceOptions.Terni;
        IReadOnlyList<SchemaOrgOptions> schemaOrgCinemas = SchemaOrgOptions.All;
        TimeSpan? pageDelay = null;
        TmdbOptions tmdbOptions = new();
        string? tmdbToken = settings!.TmdbReadToken;

        ScrapeWindow window;
        HttpMessageHandler handler;
        RetryHandler? retries = null;
        TimeSpan secondPassDelay = TimeSpan.Zero;
        if (settings!.Mode == ScraperMode.Fixtures)
        {
            FixtureCase fixture;
            UciFixtureCase uciFixture;
            Dictionary<string, FixtureResponse> theSpaceResponses;
            Dictionary<string, FixtureResponse> pageResponses;
            Dictionary<string, FixtureResponse> tmdbResponses;
            tmdbOptions = new TmdbOptions(ImageBaseUrl: FixtureImageBaseUrl) { RequestDelay = TimeSpan.Zero };
            tmdbToken = FixtureTmdbToken;
            try
            {
                fixture = FixtureCase.Load(settings.ClariciFixturesDirectory!);
                uciFixture = UciFixtureCase.Load(settings.UciFixturesDirectory!);
                theSpaceResponses = TheSpaceFixtureCase.Load(settings.TheSpaceFixturesDirectory!)
                    .ToResponses([theSpaceCorciano, theSpaceTerni]);
                pageResponses = PageFixtureCase.Load(settings.PageFixturesDirectory!);
                tmdbResponses = TmdbFixtureCase.Load(settings.TmdbFixturesDirectory!).ToResponses(tmdbOptions);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException or FormatException)
            {
                await error.WriteLineAsync($"Cannot read the fixtures: {ex.Message}").ConfigureAwait(false);
                return ExitConfiguration;
            }

            // One window for every cinema: the days come from the Clarici case and the other cases have to cover them.
            window = new ScrapeWindow(fixture.Today, fixture.Dates);
            Dictionary<string, FixtureResponse> responses = BuildClariciResponses(fixture, clariciOptions);
            foreach ((string url, FixtureResponse response) in uciFixture.ToResponses(uciOptions).Concat(theSpaceResponses).Concat(pageResponses).Concat(tmdbResponses))
            {
                responses[url] = response;
            }

            handler = new FixtureHttpMessageHandler(responses);

            // Saved responses need no pause between requests.
            theSpaceCorciano = theSpaceCorciano with { RequestDelay = TimeSpan.Zero };
            theSpaceTerni = theSpaceTerni with { RequestDelay = TimeSpan.Zero };
            schemaOrgCinemas = [.. schemaOrgCinemas.Select(options => options with { RequestDelay = TimeSpan.Zero })];
            pageDelay = TimeSpan.Zero;
        }
        else
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(ScrapeWindow.TimeZoneId, out TimeZoneInfo? zone))
            {
                await error.WriteLineAsync($"Time zone '{ScrapeWindow.TimeZoneId}' is not available on this system.").ConfigureAwait(false);
                return ExitConfiguration;
            }

            window = ScrapeWindow.ForNow(clock, zone);

            // Each attempt has the timeout of the settings, so the client itself has none.
            retries = new RetryHandler(
                CreateLiveHandler(), settings.HttpTimeout, clock, NoRetryHosts(theSpaceCorciano, theSpaceTerni));
            handler = retries;
            secondPassDelay = SecondPassDelay;
        }

        using HttpClient httpClient = new(handler)
        {
            Timeout = retries is null ? settings.HttpTimeout : Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = MaxAnswerBytes,
        };
        try
        {
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
        }
        catch (FormatException)
        {
            await error.WriteLineAsync("SCRAPER_USER_AGENT is not a valid User-Agent value.").ConfigureAwait(false);
            return ExitConfiguration;
        }

        try
        {
            // ADR 0005: the database of the share is copied here first. A share that cannot be read stops the run, so an
            // empty database never replaces the one on the share.
            if (settings.DatabaseSharePath is string share)
            {
                try
                {
                    bool taken = await SharedDatabaseFile.TakeAsync(share, settings.DatabasePath, cancellationToken).ConfigureAwait(false);
                    await output.WriteLineAsync(taken ? "database taken from share" : "database share empty, starting a new database").ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await error.WriteLineAsync($"Database share error: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
                    return ExitDatabase;
                }
            }

            await using CinePostoDbContext db = CinePostoDatabase.CreateContext(settings.DatabasePath);
            try
            {
                await DatabaseInitializer.MigrateAsync(db, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await error.WriteLineAsync($"Database error: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
                return ExitDatabase;
            }

            SqliteShowtimeStore store = new(db, clock);

            // Done on every run, also without a token: what was looked up too long ago must not be kept.
            int expired = await store.ExpireBackdropsAsync(clock.GetUtcNow() - BackdropEnricher.MaxAge, cancellationToken).ConfigureAwait(false);
            if (expired > 0)
            {
                await output.WriteLineAsync($"backdrops expired={expired}").ConfigureAwait(false);
            }

            int trailersExpired = await store.ExpireTrailersAsync(clock.GetUtcNow() - TrailerEnricher.MaxAge, cancellationToken).ConfigureAwait(false);
            if (trailersExpired > 0)
            {
                await output.WriteLineAsync($"trailers expired={trailersExpired}").ConfigureAwait(false);
            }

            // Every cinema of the catalog is listed, also those that are not part of this run.
            int removed = await store.ListCinemasAsync(CinemaCatalog.All, ConnectorRegistry.WithoutShowtimes, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"listed cinemas={CinemaCatalog.All.Count} showings_removed={removed}").ConfigureAwait(false);

            PosterSizeEnricher posters = new(
                store, new ImageSizeReader(httpClient, settings.Mode == ScraperMode.Fixtures ? TimeSpan.Zero : null, clock), clock);
            int pruned = await store.PruneFailuresAsync(clock.GetUtcNow() - FailureLogRetention, cancellationToken).ConfigureAwait(false);
            if (pruned > 0)
            {
                await output.WriteLineAsync($"failures pruned={pruned}").ConfigureAwait(false);
            }

            ScraperRunner runner = new(store, clock, output, posters, store, secondPassDelay);
            IReadOnlyList<ConnectorRegistration> registrations = ConnectorRegistry.Create(
                httpClient, clock, clariciOptions, uciOptions, theSpaceCorciano, theSpaceTerni, schemaOrgCinemas, pageDelay, settings.Cinemas);
            int exitCode = await runner.RunAsync(registrations, window, settings.Mode, cancellationToken).ConfigureAwait(false);
            if (retries is { RefusingHosts.Count: > 0 })
            {
                await output.WriteLineAsync($"refused hosts={string.Join(',', retries.RefusingHosts.Order(StringComparer.Ordinal))}").ConfigureAwait(false);
            }

            await output.WriteLineAsync(posters.Summary).ConfigureAwait(false);

            if (tmdbToken is null)
            {
                await output.WriteLineAsync("backdrops disabled reason=no_token").ConfigureAwait(false);
            }
            else
            {
                IBackdropProvider backdrops = new TmdbBackdropProvider(httpClient, tmdbToken, tmdbOptions, clock);
                await new BackdropEnricher(store, backdrops, clock, output).RunAsync(cancellationToken).ConfigureAwait(false);
                ITrailerProvider trailers = new TmdbTrailerProvider(httpClient, tmdbToken, tmdbOptions, clock);
                await new TrailerEnricher(store, trailers, clock, output).RunAsync(cancellationToken).ConfigureAwait(false);

                // The trailers gave the ids of the catalogue: a film stored twice under two titles is one again now.
                int merged = await store.MergeSameFilmsAsync(cancellationToken).ConfigureAwait(false);
                await output.WriteLineAsync($"films merged={merged}").ConfigureAwait(false);
            }

            // Last, so that the wide images found above are kept in the same run.
            ImageDownloader images = new(httpClient, settings.Mode == ScraperMode.Fixtures ? TimeSpan.Zero : null, clock);
            await new ImageEnricher(store, images, clock, output, ConnectorRegistry.FactsOnlyImageSources).RunAsync(cancellationToken).ConfigureAwait(false);

            // Also after a cinema failed: the others were updated, and the failure log is in the database too.
            if (settings.DatabaseSharePath is string target)
            {
                try
                {
                    long bytes = await SharedDatabaseFile.PublishAsync(settings.DatabasePath, target, cancellationToken).ConfigureAwait(false);
                    await output.WriteLineAsync($"database published to share bytes={bytes}").ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
                {
                    await error.WriteLineAsync($"Database share error: {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
                    return ExitDatabase;
                }
            }

            return exitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync("Cancelled.").ConfigureAwait(false);
            return ExitCancelled;
        }
    }

    // The hosts of The Space: the decision of 2026-11-27 allows no retries (requirements, section 9).
    private static IEnumerable<string> NoRetryHosts(params TheSpaceOptions[] venues) =>
        venues.SelectMany(v => new[] { new Uri(v.BaseUrl).IdnHost, new Uri(v.ApiBaseUrl).IdnHost }).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The transport of the live mode. It keeps cookies: the guest session of The Space is made of them. It connects only
    /// to addresses that <paramref name="isAllowed"/> accepts, the public ones when it is null, also after a redirect. It
    /// uses no proxy: the proxy would choose the address, so it could not be checked.
    /// </summary>
    internal static SocketsHttpHandler CreateLiveHandler(Func<IPAddress, bool>? isAllowed = null) => new()
    {
        UseCookies = true,
        UseProxy = false,
        ConnectCallback = (context, cancellationToken) =>
            PublicAddress.ConnectAsync(context.DnsEndPoint, isAllowed ?? PublicAddress.IsPublic, cancellationToken),
    };

    private static Dictionary<string, FixtureResponse> BuildClariciResponses(FixtureCase fixture, ClariciOptions options)
    {
        return new Dictionary<string, FixtureResponse>(StringComparer.Ordinal)
        {
            [options.MoviesUrl] = new FixtureResponse(fixture.MoviesStatus, fixture.MoviesBody),
            [options.SettingsUrl] = fixture.SettingsBody is null
                ? new FixtureResponse(HttpStatusCode.NotFound, null)
                : new FixtureResponse(fixture.SettingsStatus, fixture.SettingsBody),
        };
    }
}
