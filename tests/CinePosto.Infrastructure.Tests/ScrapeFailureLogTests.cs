using CinePosto.Domain.Models;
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
