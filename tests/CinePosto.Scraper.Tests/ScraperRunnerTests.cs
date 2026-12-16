using CinePosto.Connectors;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

public sealed class ScraperRunnerTests
{
    private static readonly ScrapeWindow Window = ScrapeWindow.FromToday(new DateOnly(2026, 9, 22));

    [Fact]
    public async Task RunAsync_StoresEveryCinema_AndReturnsZero()
    {
        RecordingWriter writer = new();
        StringWriter output = new();
        ScraperRunner runner = new(writer, TimeProvider.System, output);

        int exit = await runner.RunAsync(
            [Registration("one", _ => Task.FromResult(WithOneFilm())), Registration("two", _ => Task.FromResult(WithOneFilm()))],
            Window,
            ScraperMode.Fixtures,
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Equal(["one", "two"], writer.Saved.Select(s => s.Cinema.Slug).ToList());
        Assert.Contains("cinema=one mode=fixtures films=1", output.ToString());
    }

    [Fact]
    public async Task RunAsync_AFailingCinemaDoesNotStopTheOthers_AndReturnsOne()
    {
        RecordingWriter writer = new();
        ScraperRunner runner = new(writer, TimeProvider.System, new StringWriter());

        int exit = await runner.RunAsync(
            [Registration("broken", _ => throw new HttpRequestException("boom")), Registration("fine", _ => Task.FromResult(WithOneFilm()))],
            Window,
            ScraperMode.Fixtures,
            CancellationToken.None);

        Assert.Equal(1, exit);

        // The broken cinema is run once more, after the other one.
        Assert.Equal(["broken", "fine", "broken"], writer.Saved.Select(s => s.Cinema.Slug));
        ConnectorError error = Assert.Single(writer.Saved[0].Result.Errors);
        Assert.Equal("scrape", error.Phase);
        Assert.Equal("HttpRequestException", error.ExceptionType);
        Assert.Single(writer.Saved[1].Result.Films);
    }

    [Fact]
    public async Task RunAsync_AnHttpTimeoutIsRecordedAsAFailure_NotAsACancellation()
    {
        RecordingWriter writer = new();
        ScraperRunner runner = new(writer, TimeProvider.System, new StringWriter());

        // HttpClient reports a timeout as a TaskCanceledException while the run itself is still active.
        int exit = await runner.RunAsync(
            [Registration("slow", _ => throw new TaskCanceledException("timeout"))],
            Window,
            ScraperMode.Live,
            CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal("timeout", Assert.Single(writer.Saved[0].Result.Errors).Phase);
    }

    [Fact]
    public async Task RunAsync_CancellationStopsTheRun()
    {
        RecordingWriter writer = new();
        ScraperRunner runner = new(writer, TimeProvider.System, new StringWriter());
        using CancellationTokenSource cancellation = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(
            [Registration("one", _ =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            })],
            Window,
            ScraperMode.Live,
            cancellation.Token));

        Assert.Empty(writer.Saved);
    }

    [Fact]
    public async Task RunAsync_PassesTheWindowToTheConnector()
    {
        DateOnly? seenToday = null;
        IReadOnlyList<DateOnly>? seenDates = null;
        ScraperRunner runner = new(new RecordingWriter(), TimeProvider.System, new StringWriter());

        await runner.RunAsync(
            [Registration("one", (today, dates) =>
            {
                seenToday = today;
                seenDates = dates;
                return Task.FromResult(WithOneFilm());
            })],
            Window,
            ScraperMode.Fixtures,
            CancellationToken.None);

        Assert.Equal(new DateOnly(2026, 9, 22), seenToday);
        Assert.Equal(8, seenDates!.Count);
    }

    [Theory]
    [InlineData("the-space-corciano", true)]
    [InlineData("the-space-terni", true)]
    [InlineData("uci-perugia", true)]
    [InlineData("cinema-don-bosco", true)]
    [InlineData("clarici-foligno", false)]
    public async Task RunAsync_OfACinemaNotCleared_StoresTheFactsOnly(string slug, bool factsOnly)
    {
        ScrapedShowing showing = new()
        {
            CinemaSlug = slug, Date = new DateOnly(2026, 9, 22), Times = [new TimeOnly(21, 0)], Screen = "Sala 1", Language = "VOS",
            SourceUrl = "https://example.test/film/nebbia",
        };
        ScrapedFilm film = new()
        {
            Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago", OriginalTitle = "Fog on the Lake", Director = "Anna Rossi",
            DurationMinutes = 104, Genres = ["Giallo"], Description = "Una trama.", Poster = "https://example.test/poster.jpg",
            Backdrop = "https://example.test/backdrop.jpg", Showings = [showing],
        };
        RecordingWriter writer = new();

        await new ScraperRunner(writer, TimeProvider.System, new StringWriter()).RunAsync(
            [Registration(slug, _ => Task.FromResult(new ScrapeResult { Films = [film] }))], Window, ScraperMode.Live, CancellationToken.None);

        ScrapedFilm saved = Assert.Single(Assert.Single(writer.Saved).Result.Films);
        Assert.Equal(factsOnly ? film with { Description = null, Poster = null, Backdrop = null } : film, saved);
        Assert.Same(showing, Assert.Single(saved.Showings));
    }

    [Fact]
    public void FactsOnly_HasTheCinemasWhoseTermsDoNotClearTheUse()
    {
        Assert.Equal(
            ["cinema-don-bosco", "the-space-corciano", "the-space-terni", "uci-perugia"],
            ConnectorRegistry.FactsOnly.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task RunAsync_RunsTheFailedCinemasOnceMore_AfterTheDelay_AndRecordsEveryFailure()
    {
        RecordingWriter writer = new();
        RecordingFailureLog log = new();
        RecordingClock clock = new();
        StringWriter output = new();
        int calls = 0;
        ScraperRunner runner = new(writer, clock, output, failures: log, secondPassDelay: TimeSpan.FromMinutes(5));

        int exit = await runner.RunAsync(
            [
                Registration("flaky", _ => ++calls == 1 ? throw new HttpRequestException("boom") : Task.FromResult(WithOneFilm())),
                Registration("broken", _ => throw new HttpRequestException("boom")),
                Registration("fine", _ => Task.FromResult(WithOneFilm())),
            ],
            Window,
            ScraperMode.Live,
            CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal(["flaky", "broken", "fine", "flaky", "broken"], writer.Saved.Select(s => s.Cinema.Slug));
        Assert.Equal([TimeSpan.FromMinutes(5)], clock.Delays);
        Assert.Contains("second_pass cinemas=2 delay_seconds=300 slugs=flaky,broken", output.ToString());
        Assert.Contains("cinema=flaky pass=2 mode=live films=1", output.ToString());
        Assert.Equal([("flaky", 1), ("broken", 1), ("broken", 2)], log.Recorded);
        Assert.Equal(new Dictionary<string, int> { ["flaky"] = 0, ["broken"] = 1, ["fine"] = 0 }, log.InARow);
    }

    [Fact]
    public async Task RunAsync_WritesAnAlert_WhenACinemaFailsThreeRunsInARow()
    {
        RecordingFailureLog log = new();
        ConnectorRegistration broken = Registration("broken", _ => throw new HttpRequestException("boom"));
        List<string> outputs = [];
        for (int run = 1; run <= 4; run++)
        {
            StringWriter output = new();
            await new ScraperRunner(new RecordingWriter(), TimeProvider.System, output, failures: log).RunAsync(
                [broken, Registration("fine", _ => Task.FromResult(WithOneFilm()))], Window, ScraperMode.Live, CancellationToken.None);
            outputs.Add(output.ToString());
        }

        Assert.DoesNotContain("alert", outputs[1]);
        Assert.Contains("alert cinema=broken consecutive_failures=3", outputs[2]);
        Assert.Contains("alert cinema=broken consecutive_failures=4", outputs[3]);
        Assert.DoesNotContain("alert cinema=fine", outputs[3]);
    }

    [Fact]
    public async Task RunAsync_WhenTheSecondPassSucceeds_ReturnsZero()
    {
        int calls = 0;
        ScraperRunner runner = new(new RecordingWriter(), TimeProvider.System, new StringWriter());

        int exit = await runner.RunAsync(
            [Registration("flaky", _ => ++calls == 1 ? throw new HttpRequestException("boom") : Task.FromResult(WithOneFilm()))],
            Window,
            ScraperMode.Live,
            CancellationToken.None);

        Assert.Equal(0, exit);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task RunAsync_NeverRunsTheSpaceTwice()
    {
        RecordingWriter writer = new();
        StringWriter output = new();
        ScraperRunner runner = new(writer, TimeProvider.System, output);

        int exit = await runner.RunAsync(
            [Registration("the-space-corciano", _ => throw new HttpRequestException("refused")), Registration("the-space-terni", _ => throw new HttpRequestException("refused"))],
            Window,
            ScraperMode.Live,
            CancellationToken.None);

        Assert.Equal(1, exit);
        Assert.Equal(["the-space-corciano", "the-space-terni"], writer.Saved.Select(s => s.Cinema.Slug));
        Assert.DoesNotContain("second_pass", output.ToString());
        Assert.Equal(["the-space-corciano", "the-space-terni"], ConnectorRegistry.NoRetry.Order(StringComparer.Ordinal));
    }

    private static ScrapeResult WithOneFilm() => new() { Films = [new ScrapedFilm { Title = "Film", TitleNormalized = "Film" }] };

    private static ConnectorRegistration Registration(string slug, Func<CancellationToken, Task<ScrapeResult>> scrape) =>
        Registration(slug, (_, _) => scrape(CancellationToken.None));

    private static ConnectorRegistration Registration(string slug, Func<DateOnly, IReadOnlyList<DateOnly>?, Task<ScrapeResult>> scrape)
    {
        Cinema cinema = new() { Slug = slug, Name = slug, City = "Foligno", Address = "Via Esempio 1", Latitude = 0, Longitude = 0 };
        return new ConnectorRegistration(cinema, new DelegateConnector(slug, scrape));
    }

    private sealed class DelegateConnector : ICinemaConnector
    {
        private readonly Func<DateOnly, IReadOnlyList<DateOnly>?, Task<ScrapeResult>> _scrape;

        public DelegateConnector(string slug, Func<DateOnly, IReadOnlyList<DateOnly>?, Task<ScrapeResult>> scrape)
        {
            CinemaSlug = slug;
            _scrape = scrape;
        }

        public string CinemaSlug { get; }

        public string CinemaName => CinemaSlug;

        public Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken) => _scrape(today, dates);
    }

    private sealed class RecordingFailureLog : IScrapeFailureLog
    {
        public List<(string Slug, int Pass)> Recorded { get; } = [];

        public Dictionary<string, int> InARow { get; } = [];

        public Task<int> RecordOutcomeAsync(string cinemaSlug, bool failed, CancellationToken cancellationToken)
        {
            InARow[cinemaSlug] = failed ? InARow.GetValueOrDefault(cinemaSlug) + 1 : 0;
            return Task.FromResult(InARow[cinemaSlug]);
        }

        public Task RecordFailuresAsync(IReadOnlyList<ConnectorError> errors, int pass, CancellationToken cancellationToken)
        {
            Recorded.AddRange(errors.Select(e => (e.CinemaSlug, pass)));
            return Task.CompletedTask;
        }

        public Task<int> PruneFailuresAsync(DateTimeOffset recordedBefore, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed class RecordingClock : TimeProvider
    {
        public List<TimeSpan> Delays { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime);
            return System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private sealed class RecordingWriter : IScrapeResultWriter
    {
        public List<(Cinema Cinema, ScrapeResult Result)> Saved { get; } = [];

        public Task<SaveOutcome> SaveAsync(Cinema cinema, ScrapeResult result, CancellationToken cancellationToken)
        {
            Saved.Add((cinema, result));
            return Task.FromResult(new SaveOutcome { Films = result.Films.Count, Showings = 0, ShowingsReplaced = true });
        }

        public Task<int> ListCinemasAsync(IReadOnlyList<Cinema> cinemas, IReadOnlySet<string> withoutShowtimes, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The runner does not list the cinemas.");
    }
}
