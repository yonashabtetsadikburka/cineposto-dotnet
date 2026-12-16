using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Tests;

public sealed class ScrapeFailureLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public async Task RecordFailures_KeepsWhichCinemaFailedWhenAndWhy()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.RecordFailuresAsync(
            [Error("cinema-zenith", Now, url: "https://example.test/programma", detail: "GET failed with status 503.")], 2, CancellationToken.None);

        ScrapeFailureEntity failure = await db.Context.ScrapeFailures.AsNoTracking().SingleAsync();
        Assert.Equal(
            ("cinema-zenith", new DateTime(2026, 12, 16, 8, 0, 0), 2, "scrape", "HttpRequestException", "https://example.test/programma", "GET failed with status 503."),
            (failure.CinemaSlug, failure.OccurredAtUtc, failure.Pass, failure.Phase, failure.ExceptionType, failure.Url, failure.Detail));
    }

    [Fact]
    public async Task RecordFailures_CutsALongDetail()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await db.Store.RecordFailuresAsync([Error("cinema-zenith", Now, detail: new string('x', 5000))], 1, CancellationToken.None);

        Assert.Equal(1000, (await db.Context.ScrapeFailures.AsNoTracking().SingleAsync()).Detail!.Length);
    }

    [Fact]
    public async Task PruneFailures_DeletesOnlyTheOldOnes()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.RecordFailuresAsync(
            [Error("old", Now.AddDays(-91)), Error("recent", Now.AddDays(-89))], 1, CancellationToken.None);

        int deleted = await db.Store.PruneFailuresAsync(Now.AddDays(-90), CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.Equal("recent", (await db.Context.ScrapeFailures.AsNoTracking().SingleAsync()).CinemaSlug);
    }

    [Fact]
    public async Task RecordOutcome_CountsTheFailedRunsInARow_AndASuccessResetsThem()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);
        string slug = CinemaCatalog.Zenith.Slug;

        List<int> counts = [];
        foreach (bool failed in new[] { true, true, true, false, true })
        {
            counts.Add(await db.Store.RecordOutcomeAsync(slug, failed, CancellationToken.None));
        }

        Assert.Equal([1, 2, 3, 0, 1], counts);
        CinemaEntity row = await db.Context.Cinemas.AsNoTracking().SingleAsync(c => c.Slug == slug);
        Assert.NotNull(row.LastFailureAtUtc);
    }

    [Fact]
    public async Task ListingTheCinemasAgain_KeepsTheirFailedRuns()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);
        await db.Store.RecordOutcomeAsync(CinemaCatalog.Zenith.Slug, true, CancellationToken.None);

        await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);

        Assert.Equal(2, await db.Store.RecordOutcomeAsync(CinemaCatalog.Zenith.Slug, true, CancellationToken.None));
    }

    [Fact]
    public async Task RecordOutcome_OfACinemaNotStored_Fails()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Store.RecordOutcomeAsync("nowhere", true, CancellationToken.None));
    }

    [Fact]
    public async Task GetFailureReport_ListsTheCinemasFailingThreeRunsInARow_AndTheRecentFailuresNewestFirst()
    {
        await using TestDatabase db = await TestDatabase.CreateAsync();
        await db.Store.ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None);
        foreach ((string slug, int runs) in new[] { (CinemaCatalog.Zenith.Slug, 3), (CinemaCatalog.Metropolis.Slug, 5), (CinemaCatalog.Castello.Slug, 2) })
        {
            for (int run = 0; run < runs; run++)
            {
                await db.Store.RecordOutcomeAsync(slug, true, CancellationToken.None);
            }
        }

        await db.Store.RecordFailuresAsync(
            [Error("old", Now.AddDays(-8)), Error("first", Now.AddDays(-2)), Error("second", Now.AddDays(-1)), Error("third", Now.AddHours(-1))],
            1,
            CancellationToken.None);

        FailureReport report = await db.Store.GetFailureReportAsync(Now.AddDays(-7), 2, CancellationToken.None);

        Assert.Equal(
            [(CinemaCatalog.Metropolis.Slug, 5), (CinemaCatalog.Zenith.Slug, 3)],
            report.Alerts.Select(a => (a.CinemaSlug, a.ConsecutiveFailures)));
        Assert.Equal(CinemaCatalog.Metropolis.Name, report.Alerts[0].CinemaName);
        Assert.Equal(["third", "second"], report.Recent.Select(f => f.CinemaSlug));
        Assert.Equal(Now.AddHours(-1), report.Recent[0].OccurredAt);
    }

    private static ConnectorError Error(string slug, DateTimeOffset at, string? url = null, string? detail = null) => new()
    {
        CinemaSlug = slug,
        Timestamp = at,
        ExceptionType = "HttpRequestException",
        Phase = "scrape",
        Url = url,
        Detail = detail,
    };
}
