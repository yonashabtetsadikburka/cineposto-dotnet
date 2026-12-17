using System.Net;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

public sealed class RetryHandlerTests
{
    private const string Url = "https://cinema.example.test/programma";

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task APassingFailure_IsRetried_AfterAWait(HttpStatusCode status)
    {
        ScriptedHandler inner = new(_ => Status(status), _ => Status(HttpStatusCode.OK));
        (HttpClient http, RecordingClock clock) = Client(inner);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, inner.Sent);
        Assert.Equal([TimeSpan.FromSeconds(2)], clock.Delays);
    }

    [Fact]
    public async Task AFailureThatLasts_IsTriedThreeTimes_WaitingLongerEachTime_AndReturned()
    {
        ScriptedHandler inner = new(_ => Status(HttpStatusCode.ServiceUnavailable));
        (HttpClient http, RecordingClock clock) = Client(inner);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, inner.Sent);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], clock.Delays);
    }

    [Fact]
    public async Task ANetworkError_IsRetried_AndTheLastOneIsThrown()
    {
        ScriptedHandler inner = new(_ => throw new HttpRequestException("reset"));
        (HttpClient http, _) = Client(inner);

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(Url));
        Assert.Equal(3, inner.Sent);
    }

    [Fact]
    public async Task ANetworkErrorThenAnAnswer_GivesTheAnswer()
    {
        ScriptedHandler inner = new(_ => throw new HttpRequestException("reset"), _ => Status(HttpStatusCode.OK));
        (HttpClient http, _) = Client(inner);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnAttemptThatTimesOut_IsRetried_AndTheLastTimeoutIsNotACancellation()
    {
        ScriptedHandler inner = ScriptedHandler.Async(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Status(HttpStatusCode.OK);
        });
        (HttpClient http, _) = Client(inner, attemptTimeout: TimeSpan.FromMilliseconds(30));

        TaskCanceledException error = await Assert.ThrowsAsync<TaskCanceledException>(() => http.GetAsync(Url));

        Assert.IsType<TimeoutException>(error.InnerException);
        Assert.Equal(3, inner.Sent);
    }

    [Fact]
    public async Task ACancelledRun_IsNotRetried()
    {
        using CancellationTokenSource run = new();
        ScriptedHandler inner = ScriptedHandler.Async(async token =>
        {
            await run.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Status(HttpStatusCode.OK);
        });
        (HttpClient http, RecordingClock clock) = Client(inner);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.GetAsync(Url, run.Token));
        Assert.Equal(1, inner.Sent);
        Assert.Empty(clock.Delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task OtherFailures_AreNotRetried(HttpStatusCode status)
    {
        ScriptedHandler inner = new(_ => Status(status));
        (HttpClient http, _) = Client(inner);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(1, inner.Sent);
    }

    [Fact]
    public async Task AWrite_IsNotRetried()
    {
        ScriptedHandler inner = new(_ => Status(HttpStatusCode.ServiceUnavailable));
        (HttpClient http, _) = Client(inner);

        using HttpResponseMessage response = await http.PostAsync(Url, new StringContent("{}"));

        Assert.Equal(1, inner.Sent);
    }

    [Fact]
    public async Task AHostThatAllowsNoRetries_IsAskedOnce()
    {
        ScriptedHandler inner = new(_ => Status(HttpStatusCode.ServiceUnavailable));
        (HttpClient http, _) = Client(inner, noRetryHosts: ["cinema.example.test"]);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal(1, inner.Sent);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ARefusal_IsNotRetried_AndTheHostIsNotAskedAgainInTheRun(HttpStatusCode status)
    {
        ScriptedHandler inner = new(_ => Status(status), _ => Status(HttpStatusCode.OK));
        (HttpClient http, RecordingClock clock) = Client(inner, out RetryHandler retries);

        using HttpResponseMessage refused = await http.GetAsync(Url);
        HttpRequestException later = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("https://CINEMA.example.test/altro"));
        using HttpResponseMessage other = await http.GetAsync("https://other.example.test/");

        Assert.Equal(status, refused.StatusCode);
        Assert.Equal(status, later.StatusCode);
        Assert.Equal(2, inner.Sent);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal(["cinema.example.test"], retries.RefusingHosts);
        Assert.Empty(clock.Delays);
    }

    [Fact]
    public async Task TheBodyAndItsHeaders_ArriveAsTheyWere()
    {
        ScriptedHandler inner = new(_ => new HttpResponseMessage { Content = new StringContent("{\"città\":1}", System.Text.Encoding.UTF8, "application/json") });
        (HttpClient http, _) = Client(inner);

        using HttpResponseMessage response = await http.GetAsync(Url);

        Assert.Equal("{\"città\":1}", await response.Content.ReadAsStringAsync());
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal(12, response.Content.Headers.ContentLength);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerOverTheLimit_IsAFailedRequest_WhateverLengthItSays(bool saysItsLength)
    {
        ScriptedHandler inner = new(_ =>
        {
            HttpResponseMessage response = new() { Content = new StreamContent(new MemoryStream(new byte[101])) };
            response.Content.Headers.ContentLength = saysItsLength ? 101 : null;
            return response;
        });
        (HttpClient http, _) = Client(inner);
        http.MaxResponseContentBufferSize = 100;

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(Url));
    }

    private static (HttpClient Http, RecordingClock Clock) Client(
        ScriptedHandler inner, TimeSpan? attemptTimeout = null, string[]? noRetryHosts = null) =>
        Client(inner, out _, attemptTimeout, noRetryHosts);

    private static (HttpClient Http, RecordingClock Clock) Client(
        ScriptedHandler inner, out RetryHandler retries, TimeSpan? attemptTimeout = null, string[]? noRetryHosts = null)
    {
        RecordingClock clock = new();
        retries = new RetryHandler(inner, attemptTimeout ?? TimeSpan.FromSeconds(30), clock, noRetryHosts ?? []);
        return (new HttpClient(retries) { Timeout = Timeout.InfiniteTimeSpan }, clock);
    }

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    /// <summary>Answers each request with the next step of the script; the last step repeats.</summary>
    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<CancellationToken, Task<HttpResponseMessage>>[] _steps;

        public ScriptedHandler(params Func<CancellationToken, HttpResponseMessage>[] steps) =>
            _steps = [.. steps.Select(step => (Func<CancellationToken, Task<HttpResponseMessage>>)(token => Task.FromResult(step(token))))];

        private ScriptedHandler(Func<CancellationToken, Task<HttpResponseMessage>>[] steps) => _steps = steps;

        public static ScriptedHandler Async(Func<CancellationToken, Task<HttpResponseMessage>> step) => new([step]);

        public int Sent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Func<CancellationToken, Task<HttpResponseMessage>> step = _steps[Math.Min(Sent, _steps.Length - 1)];
            Sent++;
            return step(cancellationToken);
        }
    }

    /// <summary>Records the waits and ends them at once.</summary>
    private sealed class RecordingClock : TimeProvider
    {
        public List<TimeSpan> Delays { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime);
            return System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
