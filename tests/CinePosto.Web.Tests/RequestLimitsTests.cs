using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace CinePosto.Web.Tests;

/// <summary>
/// The limits of <see cref="RequestLimits"/>: a site started with 10 pages a minute, so that a test reaches them in a
/// few requests. Each test has its own site, so its buckets start full.
/// </summary>
public sealed class RequestLimitsTests
{
    private static Task<TestSite> StartAsync() =>
        TestSite.StartAsync(settings: new Dictionary<string, string?> { [WebSettings.PageRequestsPerMinuteKey] = "10" });

    [Theory]
    [InlineData("GET", "/", RequestLimits.Kind.Page)]
    [InlineData("GET", "/film/nebbia-sul-lago", RequestLimits.Kind.Page)]
    [InlineData("GET", "/cerca", RequestLimits.Kind.Page)]
    [InlineData("GET", "/cerca?handler=suggest&q=ne", RequestLimits.Kind.Data)]
    [InlineData("GET", "/api/v1/cinemas/search", RequestLimits.Kind.Data)]
    [InlineData("GET", "/immagini/abc", RequestLimits.Kind.Image)]
    [InlineData("POST", "/preferenze", RequestLimits.Kind.Form)]
    [InlineData("GET", "/health", null)]
    [InlineData("GET", "/errore/429", null)]
    [InlineData("GET", "/manifest.webmanifest", null)]
    public void EveryRequest_HasItsKind(string method, string address, RequestLimits.Kind? expected)
    {
        DefaultHttpContext context = new();
        string[] parts = address.Split('?');
        context.Request.Method = method;
        context.Request.Path = parts[0];
        context.Request.QueryString = parts.Length > 1 ? new QueryString("?" + parts[1]) : QueryString.Empty;

        Assert.Equal(expected, RequestLimits.KindOf(context.Request));
    }

    [Theory]
    [InlineData(RequestLimits.Kind.Page, 60, 1)]
    [InlineData(RequestLimits.Kind.Data, 30, 1)]
    [InlineData(RequestLimits.Kind.Image, 300, 0.2)]
    [InlineData(RequestLimits.Kind.Form, 20, 3)]
    public void TheBuckets_FollowThePagesPerMinute(RequestLimits.Kind kind, int burst, double secondsPerRequest)
    {
        System.Threading.RateLimiting.TokenBucketRateLimiterOptions bucket = RequestLimits.BucketOf(kind, 60);

        Assert.Equal(burst, bucket.TokenLimit);
        Assert.Equal(1, bucket.TokensPerPeriod);
        Assert.Equal(TimeSpan.FromSeconds(secondsPerRequest), bucket.ReplenishmentPeriod);
        Assert.Equal(0, bucket.QueueLimit);
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData("", 60)]
    [InlineData("120", 120)]
    [InlineData("9", null)]
    [InlineData("many", null)]
    [InlineData("-60", null)]
    public void TheSetting_IsAWholeNumber_FromTen(string? value, int? expected)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [WebSettings.ApiBaseUrlKey] = "http://api:8080",
            [WebSettings.PageRequestsPerMinuteKey] = value,
        }).Build();

        WebSettings? settings = WebSettings.Read(configuration, out string? error);

        Assert.Equal(expected, settings?.PageRequestsPerMinute);
        Assert.Equal(expected is null, error is not null);
    }

    [Fact]
    public async Task APageAskedTooOften_GetsTheErrorPage_WithRetryAfter_ButFilesAndHealthStillAnswer()
    {
        await using TestSite site = await StartAsync();

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await site.GetAsync("/privacy-e-cookie")).Status);
        }

        (HttpStatusCode status, string body, HttpResponseMessage response) = await site.GetAsync("/film");
        (HttpStatusCode english, string englishBody, _) = await site.GetAsync("/film", "cp_lang=en");

        Assert.Equal(HttpStatusCode.TooManyRequests, status);
        Assert.Contains(">Troppe richieste</h1>", body);
        Assert.Contains("Riprova tra un minuto.", body);
        Assert.InRange(response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 0, 1, 6);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.TooManyRequests, english);
        Assert.Contains("Too many requests", englishBody);
        Assert.Equal(HttpStatusCode.OK, (await site.GetAsync("/css/base.css")).Status);
        Assert.Equal(HttpStatusCode.OK, (await site.GetAsync("/health")).Status);
    }

    [Fact]
    public async Task TheSuggestionsOfTheSearch_HaveTheirOwnBucket()
    {
        await using TestSite site = await StartAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await site.GetAsync("/cerca?handler=suggest&q=ne")).Status);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await site.GetAsync("/cerca?handler=suggest&q=ne")).Status);
        Assert.Equal(HttpStatusCode.OK, (await site.GetAsync("/cerca?q=nebbia")).Status);
    }

    [Fact]
    public async Task AFormSentTooOften_GetsATextInTheLanguageOfTheVisitor()
    {
        await using TestSite site = await StartAsync();

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(site, [new("tema", "light")])).StatusCode);
        }

        HttpResponseMessage refused = await PostAsync(site, [new("tema", "light")], "cp_lang=en");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("Many requests came from this connection in a short time. Try again in a minute.", await refused.Content.ReadAsStringAsync());
        Assert.NotNull(refused.Headers.RetryAfter);
    }

    [Fact]
    public async Task AFormLargerThanAnyOfTheSite_IsRefused()
    {
        await using TestSite site = await StartAsync();

        HttpResponseMessage large = await PostAsync(site, [new("ritorno", new string('a', 20 * 1024))]);
        HttpResponseMessage many = await PostAsync(site, [.. Enumerable.Range(0, 40).Select(i => new KeyValuePair<string, string>($"k{i}", "v"))]);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, many.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(TestSite site, KeyValuePair<string, string>[] fields, string? cookie = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/preferenze") { Content = new FormUrlEncodedContent(fields) };
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await site.Client.SendAsync(request);
    }
}
