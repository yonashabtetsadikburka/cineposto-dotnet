using System.Text.Json;
using CinePosto.Connectors.Clarici;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Connectors.TheSpace;
using CinePosto.Connectors.Uci;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using CinePosto.Scraper;
using Microsoft.Data.Sqlite;

namespace CinePosto.Scraper.Tests;

/// <summary>Runs the whole scraper against saved fixtures and a real SQLite file, without any network.</summary>
public sealed class ScraperAppTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));

    /// <summary>
    /// What the saved responses of all the cinemas give. Supercinema has nothing in them, "Nebbia sul Lago" is in all the
    /// others and "La Mappa di Vetro" in both venues of The Space, so there are 4 films.
    /// </summary>
    private static readonly DatasetInfo AllCinemas = new() { Cinemas = 26, Films = 4, Showings = 43 };

    private string DatabasePath => Path.Combine(_directory, "scraper.db");

    /// <summary>The summary line the scraper prints for one cinema.</summary>
    // The line of the first pass: a cinema that failed has one more, with "pass=2".
    private static string LineOf(string output, string slug, int pass = 1)
    {
        string prefix = pass == 1 ? $"cinema={slug} mode=" : $"cinema={slug} pass={pass} ";
        return output.Split('\n').Single(line => line.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>The cinemas that the scraper printed a summary line for.</summary>
    private static string[] CinemasOf(string output) =>
        [.. output.Split('\n').Where(line => line.StartsWith("cinema=", StringComparison.Ordinal)).Select(line => line.Split(' ')[0]["cinema=".Length..])];

    [Fact]
    public async Task Run_InFixturesMode_PopulatesTheDatabase()
    {
        (int exit, string output, string error) = await RunAsync("settings_valid");

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error);
        Assert.Contains("cinema=clarici-foligno mode=fixtures films=2 showings=2 errors=0", output);
        Assert.Contains("cinema=uci-perugia mode=fixtures films=2 showings=3 errors=0", output);
        Assert.Contains("cinema=the-space-corciano mode=fixtures films=2 showings=3 errors=0", output);
        Assert.Contains("cinema=the-space-terni mode=fixtures films=2 showings=2 errors=0", output);

        // A film shown in several cinemas is stored once.
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_StoresTheBackdropsThatTheLegacyCodeChooses_AndAsksOnlyOnce()
    {
        (_, string first, _) = await RunAsync("settings_valid");
        (_, string second, _) = await RunAsync("settings_valid");

        // Clarici sends the backdrop of one of the four films itself, so that film is not looked up.
        Assert.Contains("backdrops films=3 found=1 not_found=2 failed=0", first);
        Assert.Contains("backdrops films=0 found=0 not_found=0 failed=0", second);

        // The expected addresses come from the legacy code; the fixtures mode only moves the looked up ones to a host
        // that does not exist.
        using JsonDocument lookedUp = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(FixtureTests.TmdbFixtureDirectory("window"), "expected.json")));
        await using CinePostoDbContext db = CinePostoDatabase.CreateContext(DatabasePath);
        Dictionary<string, string?> stored = (await new SqliteShowtimeStore(db).GetFilmsAsync(null, CancellationToken.None))
            .ToDictionary(film => film.Title, film => film.Backdrop, StringComparer.Ordinal);

        Assert.Equal(4, stored.Count);
        Assert.Equal(ClariciBackdrop("Nebbia sul Lago"), stored["Nebbia sul Lago"]);
        foreach (string title in new[] { "La Mappa di Vetro", "Il Gatto del Faro", "Festa Sintetica" })
        {
            string? legacy = lookedUp.RootElement.GetProperty(title).GetString();
            Assert.Equal(legacy?.Replace("https://image.tmdb.org/t/p", "https://example.test/tmdb", StringComparison.Ordinal), stored[title]);
        }
    }

    [Fact]
    public async Task Run_WhenTheCinemaWithABackdropFails_LooksItUp_ThenPrefersTheCinema()
    {
        (_, string first, _) = await RunAsync("movies_http500");

        // Without Clarici nobody sends a backdrop for "Nebbia sul Lago", so it is looked up.
        Assert.Contains("backdrops films=3 found=2 not_found=1 failed=0", first);
        Assert.StartsWith("https://example.test/tmdb/", await BackdropOfAsync("Nebbia sul Lago"), StringComparison.Ordinal);

        await RunAsync("settings_valid");

        Assert.Equal(ClariciBackdrop("Nebbia sul Lago"), await BackdropOfAsync("Nebbia sul Lago"));
    }

    private static string? ClariciBackdrop(string title)
    {
        // The expected output of the legacy Clarici connector for the same saved responses.
        string path = Path.Combine(FixtureTests.FixtureDirectory("settings_valid"), "expected.json");
        using JsonDocument expected = JsonDocument.Parse(File.ReadAllText(path));
        return expected.RootElement.GetProperty("films").EnumerateArray()
            .Single(film => film.GetProperty("title").GetString() == title)
            .GetProperty("backdrop").GetString();
    }

    private async Task<string?> BackdropOfAsync(string title)
    {
        await using CinePostoDbContext db = CinePostoDatabase.CreateContext(DatabasePath);
        return (await new SqliteShowtimeStore(db).GetFilmsAsync(null, CancellationToken.None))
            .Single(film => film.Title == title).Backdrop;
    }

    [Fact]
    public async Task Run_InFixturesMode_NeverPrintsOrUsesARealToken()
    {
        (_, string output, string error) = await RunAsync("settings_valid", token: "placeholder-not-a-token");

        Assert.DoesNotContain("placeholder-not-a-token", output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_Twice_LeavesTheCatalogUnchanged()
    {
        await RunAsync("settings_valid");
        (int exit, _, _) = await RunAsync("settings_valid");

        Assert.Equal(0, exit);
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WhenTheSourceFails_ReturnsOneAndKeepsTheLastKnownShowings()
    {
        await RunAsync("settings_valid");

        (int exit, string output, _) = await RunAsync("movies_http500");

        Assert.Equal(1, exit);
        // A failed cinema reports the showings it kept, not the ones it found.
        Assert.Contains("cinema=clarici-foligno mode=fixtures films=0 showings=2 errors=1 showings_replaced=false", output);
        Assert.Contains("error cinema=clarici-foligno phase=scrape", output);
        Assert.Contains("showings_replaced=true", LineOf(output, "uci-perugia"));
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WhenUciFails_ReturnsOneAndKeepsItsLastKnownShowings()
    {
        await RunAsync("settings_valid");

        (int exit, string output, _) = await RunAsync("settings_valid", "eight_day_window_http500");

        Assert.Equal(1, exit);
        Assert.Contains("cinema=uci-perugia mode=fixtures films=0 showings=3 errors=8 showings_replaced=false", output);
        Assert.Contains("error cinema=uci-perugia phase=scrape type=HttpRequestException", output);
        Assert.Contains("showings_replaced=true", LineOf(output, "clarici-foligno"));
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WhenTheWebsitesFail_KeepsTheirShowingsAndStoresTheOthers()
    {
        await RunAsync("settings_valid");

        (int exit, string output, _) = await RunAsync("settings_valid", pagesFixture: "http500");

        Assert.Equal(1, exit);
        Assert.All(
            SchemaOrgOptions.All.Select(o => o.CinemaSlug).Concat(["cinema-metropolis", "cinema-astra-gubbio", "cinema-sala-frau", "postmodernissimo", "politeama-lucioli", "cinema-monicelli", "multisala-corso", "cinema-sala-pegasus", "cinema-ed-lewis", "cinema-teatro-astra-san-giustino", "cinema-don-bosco"]),
            slug => Assert.Contains("films=0", LineOf(output, slug)));
        Assert.Contains("showings=2 errors=1 showings_replaced=false", LineOf(output, "cinema-zenith"));
        Assert.Contains("showings=2 errors=1 showings_replaced=false", LineOf(output, "cinema-zenith", pass: 2));
        Assert.Contains("showings_replaced=true", LineOf(output, "clarici-foligno"));
        Assert.Contains("second_pass cinemas=17 delay_seconds=0 ", output);
        Assert.Equal(AllCinemas, await ReadInfoAsync());

        // Every failure is in the failure log, with its pass (FR-11).
        await using SqliteConnection connection = new($"Data Source={DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using SqliteCommand query = connection.CreateCommand();
        query.CommandText = "SELECT Pass, ExceptionType FROM scrape_failures WHERE CinemaSlug = 'cinema-zenith' ORDER BY Pass";
        List<(long Pass, string Type)> failures = [];
        await using (SqliteDataReader reader = await query.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                failures.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        Assert.Equal([(1L, "HttpRequestException"), (2L, "HttpRequestException")], failures);
    }

    [Fact]
    public async Task Run_WhenEverySourceFails_ReturnsOneAndStoresNothing()
    {
        (int exit, string output, _) = await RunAsync("movies_http500", "eight_day_window_http500", "eight_day_window_blocked", pagesFixture: "http500");

        Assert.Equal(1, exit);
        Assert.Contains("cinema=clarici-foligno mode=fixtures films=0", output);
        Assert.Contains("cinema=uci-perugia mode=fixtures films=0", output);
        Assert.Contains("cinema=the-space-corciano mode=fixtures films=0", output);
        Assert.Contains("cinema=the-space-terni mode=fixtures films=0", output);
        Assert.Equal(0, (await ReadInfoAsync()).Films);
    }

    [Fact]
    public async Task Run_WhenTheSpaceRefusesTheRequests_KeepsItsShowingsAndStoresTheOthers()
    {
        await RunAsync("settings_valid");

        (int exit, string output, _) = await RunAsync("settings_valid", theSpaceFixture: "eight_day_window_blocked");

        Assert.Equal(1, exit);
        // One error per venue, not one per day: nothing else is asked after the refusal.
        Assert.Contains("cinema=the-space-corciano mode=fixtures films=0 showings=3 errors=1 showings_replaced=false", output);
        Assert.Contains("cinema=the-space-terni mode=fixtures films=0 showings=2 errors=1 showings_replaced=false", output);
        Assert.Contains("showings_replaced=true", LineOf(output, "clarici-foligno"));
        Assert.Contains("showings_replaced=true", LineOf(output, "uci-perugia"));
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WhenThePayloadIsNotJson_ReturnsOneAndStillStoresTheOtherCinema()
    {
        (int exit, string output, _) = await RunAsync("movies_body_not_json");

        Assert.Equal(1, exit);
        Assert.Contains("cinema=clarici-foligno mode=fixtures films=0", output);
        Assert.Equal(new DatasetInfo { Cinemas = 26, Films = 3, Showings = 41 }, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WithOneCinema_RunsOnlyThatOne_AndListsTheOthers()
    {
        (int exit, string output, _) = await RunAsync("settings_valid", cinemas: "clarici-foligno");

        Assert.Equal(0, exit);
        Assert.Equal("clarici-foligno", Assert.Single(CinemasOf(output)));
        Assert.Equal(new DatasetInfo { Cinemas = 26, Films = 2, Showings = 2 }, await ReadInfoAsync());
    }

    [Fact]
    public void Registry_LeavesNoShowtimesOfTheCinemasThatAreOnlyListed()
    {
        Assert.Equal(
            CinemaCatalog.ListedOnly.Select(c => c.Slug).Order(StringComparer.Ordinal),
            ConnectorRegistry.WithoutShowtimes.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("uci-perugia", ConnectorRegistry.WithoutShowtimes);
    }

    [Fact]
    public async Task Run_ListsTheCinemasWithoutAConnector_AndNeverAsksThem()
    {
        (int exit, string output, _) = await RunAsync("settings_valid");

        Assert.Equal(0, exit);
        Assert.Contains("listed cinemas=26", output);
        Assert.NotEmpty(CinemaCatalog.ListedOnly);
        Assert.Empty(CinemaCatalog.ListedOnly.Select(c => c.Slug).Intersect(CinemasOf(output)));

        (int refused, _, string error) = await RunAsync("settings_valid", cinemas: "cinema-caporali");

        Assert.Equal(ScraperApp.ExitConfiguration, refused);
        Assert.Contains("no connector", error);
    }

    [Fact]
    public async Task Run_WithBothVenuesOfClarici_KeepsTheirShowingsApart_AndSharesTheFilms()
    {
        (int exit, string output, _) = await RunAsync("two_venues", cinemas: "clarici-foligno,multisala-supercinema-clarici");

        Assert.Equal(0, exit);
        Assert.Contains("cinema=clarici-foligno mode=fixtures films=3 showings=3 errors=0", output);
        Assert.Contains("cinema=multisala-supercinema-clarici mode=fixtures films=3 showings=4 errors=0", output);
        Assert.Equal(new DatasetInfo { Cinemas = 26, Films = 4, Showings = 7 }, await ReadInfoAsync());
    }

    [Fact]
    public async Task Run_WithOneCinema_LeavesTheDataOfTheOthersUnchanged()
    {
        await RunAsync("settings_valid");

        // UCI would fail with these responses: the run succeeds because it is not asked.
        (int exit, string output, _) = await RunAsync("settings_valid", "eight_day_window_http500", cinemas: "clarici-foligno");

        Assert.Equal(0, exit);
        Assert.Equal("clarici-foligno", Assert.Single(CinemasOf(output)));
        Assert.Equal(AllCinemas, await ReadInfoAsync());
    }

    [Theory]
    [InlineData(null, "SCRAPER_CINEMAS is required")]
    [InlineData("clarici-foligno,cinema-melies", "'cinema-melies', which has no connector")]
    public async Task Run_LiveWithoutAllowedCinemas_RefusesToStart(string? cinemas, string message)
    {
        StringWriter error = new();

        int exit = await ScraperApp.RunAsync(
            ScraperSettingsTests.Env(("SCRAPER_MODE", "live"), ("SCRAPER_CINEMAS", cinemas), ("CINEPOSTO_DB_PATH", DatabasePath)),
            new StringWriter(),
            error,
            TimeProvider.System,
            CancellationToken.None);

        Assert.Equal(ScraperApp.ExitConfiguration, exit);
        Assert.Contains(message, error.ToString());
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public async Task Run_WithoutAMode_RefusesToStart()
    {
        StringWriter error = new();

        int exit = await ScraperApp.RunAsync(ScraperSettingsTests.Env(("CINEPOSTO_DB_PATH", DatabasePath)), new StringWriter(), error, TimeProvider.System, CancellationToken.None);

        Assert.Equal(ScraperApp.ExitConfiguration, exit);
        Assert.Contains("SCRAPER_MODE", error.ToString());
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public async Task Run_WithAMissingFixturesFolder_ReturnsAConfigurationError()
    {
        StringWriter error = new();

        int exit = await ScraperApp.RunAsync(
            ScraperSettingsTests.Env(
                ("SCRAPER_MODE", "fixtures"),
                ("SCRAPER_CLARICI_FIXTURES_DIR", Path.Combine(_directory, "nope")),
                ("SCRAPER_UCI_FIXTURES_DIR", FixtureTests.UciFixtureDirectory("eight_day_window")),
                ("SCRAPER_THESPACE_FIXTURES_DIR", FixtureTests.TheSpaceFixtureDirectory("eight_day_window")),
                ("SCRAPER_PAGES_FIXTURES_DIR", FixtureTests.PageFixtureDirectory("window")),
                ("SCRAPER_TMDB_FIXTURES_DIR", FixtureTests.TmdbFixtureDirectory("window")),
                ("CINEPOSTO_DB_PATH", DatabasePath)),
            new StringWriter(),
            error,
            TimeProvider.System,
            CancellationToken.None);

        Assert.Equal(ScraperApp.ExitConfiguration, exit);
        Assert.Contains("fixtures", error.ToString());
    }

    [Fact]
    public async Task Run_WithAMissingUciFixturesFolder_ReturnsAConfigurationError()
    {
        StringWriter error = new();

        int exit = await ScraperApp.RunAsync(
            ScraperSettingsTests.Env(
                ("SCRAPER_MODE", "fixtures"),
                ("SCRAPER_CLARICI_FIXTURES_DIR", FixtureTests.FixtureDirectory("settings_valid")),
                ("SCRAPER_UCI_FIXTURES_DIR", Path.Combine(_directory, "nope")),
                ("SCRAPER_THESPACE_FIXTURES_DIR", FixtureTests.TheSpaceFixtureDirectory("eight_day_window")),
                ("SCRAPER_PAGES_FIXTURES_DIR", FixtureTests.PageFixtureDirectory("window")),
                ("SCRAPER_TMDB_FIXTURES_DIR", FixtureTests.TmdbFixtureDirectory("window")),
                ("CINEPOSTO_DB_PATH", DatabasePath)),
            new StringWriter(),
            error,
            TimeProvider.System,
            CancellationToken.None);

        Assert.Equal(ScraperApp.ExitConfiguration, exit);
        Assert.Contains("UCI", error.ToString());
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Registry_ListsEveryCatalogCinemaWithItsOwnConnector()
    {
        using HttpClient client = new();

        IReadOnlyList<ConnectorRegistration> registrations = ConnectorRegistry.Create(
            client, TimeProvider.System, new ClariciOptions(), new UciOptions(), TheSpaceOptions.Corciano, TheSpaceOptions.Terni, SchemaOrgOptions.All);

        string[] slugs = [.. registrations.Select(r => r.Connector.CinemaSlug)];
        Assert.Equal(new[] { "clarici-foligno", "multisala-supercinema-clarici", "uci-perugia", "the-space-corciano", "the-space-terni", "cinema-zenith", "cinema-esperia", "cinema-teatro-concordia", "nuovo-cinema-castello", "cinema-nido-dell-aquila", "cinema-ridotto-assisi", "cinema-metropolis", "cinema-astra-gubbio", "cinema-sala-frau", "postmodernissimo", "politeama-lucioli", "cinema-monicelli", "multisala-corso", "cinema-sala-pegasus", "cinema-ed-lewis", "cinema-teatro-astra-san-giustino", "cinema-don-bosco" }, slugs);
        Assert.Equal(slugs.Length, slugs.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(CinemaCatalog.WithConnector.Select(c => c.Slug).Order(StringComparer.Ordinal), slugs.Order(StringComparer.Ordinal));
        Assert.Empty(CinemaCatalog.ListedOnly.Select(c => c.Slug).Intersect(slugs));
        Assert.All(registrations, r => Assert.Same(CinemaCatalog.Find(r.Connector.CinemaSlug), r.Cinema));
    }

    [Fact]
    public async Task Run_WithAShare_PublishesTheDatabase_AndTheNextRunStartsFromIt()
    {
        string share = Path.Combine(_directory, "share", "cineposto.db");
        Directory.CreateDirectory(Path.GetDirectoryName(share)!);

        (int firstExit, string first, string firstError) = await RunAsync("settings_valid", share: share);
        SqliteConnection.ClearAllPools();
        File.Delete(DatabasePath); // the next run starts on a new machine
        (int secondExit, string second, _) = await RunAsync("settings_valid", share: share);

        Assert.Equal(0, firstExit);
        Assert.Equal(string.Empty, firstError);
        Assert.Contains("database share empty, starting a new database", first);
        Assert.Contains("database published to share bytes=", first);
        Assert.Equal(0, secondExit);
        Assert.Contains("database taken from share", second);
        Assert.Contains("backdrops films=0 found=0 not_found=0 failed=0", second); // what the first run found was kept
        Assert.Equal(AllCinemas, await ReadInfoAsync(CopyOf(share)));
        Assert.Equal(AllCinemas, await ReadInfoAsync(CopyOf(SharedDatabaseFile.PreviousOf(share))));
    }

    [Fact]
    public async Task Run_WithAShareThatIsNotMounted_StopsBeforeOpeningTheDatabase()
    {
        string share = Path.Combine(_directory, "not-mounted", "cineposto.db");

        (int exit, string output, string error) = await RunAsync("settings_valid", share: share);

        Assert.Equal(ScraperApp.ExitDatabase, exit);
        Assert.StartsWith("Database share error: DirectoryNotFoundException", error, StringComparison.Ordinal);
        Assert.DoesNotContain("cinema=", output);
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public async Task Run_WhenOnlyThePreviousFileIsOnTheShare_DoesNotPublishAnEmptyDatabase()
    {
        string share = Path.Combine(_directory, "share", "cineposto.db");
        Directory.CreateDirectory(Path.GetDirectoryName(share)!);
        await File.WriteAllTextAsync(SharedDatabaseFile.PreviousOf(share), "kept");

        (int exit, _, string error) = await RunAsync("settings_valid", share: share);

        Assert.Equal(ScraperApp.ExitDatabase, exit);
        Assert.StartsWith("Database share error: IOException", error, StringComparison.Ordinal);
        Assert.False(File.Exists(share));
        Assert.Equal("kept", await File.ReadAllTextAsync(SharedDatabaseFile.PreviousOf(share)));
    }

    // Reads a file of the share through a copy, so the file itself is not changed.
    private string CopyOf(string path)
    {
        string copy = Path.Combine(_directory, "check", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(path, copy);
        return copy;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(
        string fixture, string uciFixture = "eight_day_window", string theSpaceFixture = "eight_day_window", string? token = null, string? cinemas = null, string pagesFixture = "window", string? share = null)
    {
        StringWriter output = new();
        StringWriter error = new();
        int exit = await ScraperApp.RunAsync(
            ScraperSettingsTests.Env(
                ("SCRAPER_MODE", "fixtures"),
                ("SCRAPER_CINEMAS", cinemas),
                ("SCRAPER_CLARICI_FIXTURES_DIR", FixtureTests.FixtureDirectory(fixture)),
                ("SCRAPER_UCI_FIXTURES_DIR", FixtureTests.UciFixtureDirectory(uciFixture)),
                ("SCRAPER_THESPACE_FIXTURES_DIR", FixtureTests.TheSpaceFixtureDirectory(theSpaceFixture)),
                ("SCRAPER_PAGES_FIXTURES_DIR", FixtureTests.PageFixtureDirectory(pagesFixture)),
                ("SCRAPER_TMDB_FIXTURES_DIR", FixtureTests.TmdbFixtureDirectory("window")),
                ("TMDB_READ_TOKEN", token),
                ("CINEPOSTO_DB_PATH", DatabasePath),
                ("CINEPOSTO_DB_SHARE_PATH", share)),
            output,
            error,
            TimeProvider.System,
            CancellationToken.None);
        return (exit, output.ToString(), error.ToString());
    }

    private async Task<DatasetInfo> ReadInfoAsync(string? path = null)
    {
        await using CinePostoDbContext db = CinePostoDatabase.CreateContext(path ?? DatabasePath);
        await DatabaseInitializer.MigrateAsync(db, CancellationToken.None);
        return await new SqliteShowtimeStore(db).GetDatasetInfoAsync(CancellationToken.None);
    }
}
