using System.Net;
using System.Net.Sockets;
using CinePosto.Connectors.TheSpace;
using CinePosto.Domain.Models;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

/// <summary>
/// Checks the transport of the live mode against a server on this machine, never a real site. The guest session of
/// The Space is a cookie set by the first answer, so the handler has to send it back with the requests that follow.
/// </summary>
public sealed class LiveHandlerTests
{
    [Fact]
    public async Task LiveHandler_SendsBackTheSessionCookie()
    {
        // The port stays taken from the start to the end of the test, so no other test can be given it.
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        string root = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}";

        List<(string Method, string? Cookie)> received = [];
        Task serving = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                received.Add(await AnswerJsonAsync(server, """{"result": []}""", setCookie: i == 0 ? "guest=abc123; Path=/; HttpOnly" : null));
            }
        });

        TheSpaceOptions options = TheSpaceOptions.Corciano with
        {
            ApiBaseUrl = $"{root}/api",
            RequestDelay = TimeSpan.Zero,
        };
        using HttpClient client = new(ScraperApp.CreateLiveHandler(IPAddress.IsLoopback)) { Timeout = TimeSpan.FromSeconds(10) };
        DateOnly day = new(2026, 9, 22);

        ScrapeResult result = await new TheSpaceConnector(client, options).ScrapeAsync(day, [day, day.AddDays(1)], CancellationToken.None);
        await serving.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(result.Errors);
        Assert.Equal(
            [("POST", null), ("GET", "guest=abc123"), ("GET", "guest=abc123")],
            received);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task LiveHandler_DoesNotContactThisMachine_AndDoesNotTryAgain(string host)
    {
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        // The clock records the wait before a retry and ends it at once. No timeout of the client: on a busy machine
        // finding "localhost" alone can take more than a second.
        RecordingClock clock = new();
        Probe probe = new(ScraperApp.CreateLiveHandler());
        RetryHandler retries = new(probe, TimeSpan.FromSeconds(10), clock, []);
        using HttpClient client = new(retries) { Timeout = Timeout.InfiniteTimeSpan };

        HttpRequestException error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync($"http://{host}:{((IPEndPoint)server.LocalEndpoint).Port}/")).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(clock.Delays.Count == 0, string.Join(" || ", probe.Seen));
        Assert.IsType<AddressNotAllowedException>(error.InnerException);
        Assert.Empty(clock.Delays);
        Assert.False(server.Pending());
    }

    [Fact]
    public async Task LiveHandler_DoesNotFollowARedirectToAnAddressThatIsNotAllowed()
    {
        using TcpListener inside = new(IPAddress.Loopback, 0);
        inside.Start();
        using TcpListener site = new(IPAddress.Loopback, 0);
        site.Start();
        Task serving = AnswerAsync(site, $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.2:{((IPEndPoint)inside.LocalEndpoint).Port}/\r\nContent-Length: 0\r\n\r\n");
        using HttpClient client = new(ScraperApp.CreateLiveHandler(address => address.Equals(IPAddress.Loopback))) { Timeout = TimeSpan.FromSeconds(10) };

        HttpRequestException error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync($"http://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/"));
        await serving.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsType<AddressNotAllowedException>(error.InnerException);
        Assert.False(inside.Pending());
    }

    [Theory]
    [InlineData(HttpCompletionOption.ResponseContentRead)]
    [InlineData(HttpCompletionOption.ResponseHeadersRead)]
    public async Task ABodyThatStops_EndsAtTheTimeoutOfTheAttempt(HttpCompletionOption completion)
    {
        using TcpListener site = new(IPAddress.Loopback, 0);
        site.Start();
        Task<TcpClient> serving = AnswerAsync(site, "HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nhalf");
        RetryHandler retries = new(ScraperApp.CreateLiveHandler(IPAddress.IsLoopback), TimeSpan.FromMilliseconds(500), TimeProvider.System, []);
        using HttpClient client = new(retries) { Timeout = Timeout.InfiniteTimeSpan };

        Exception? error = await Record.ExceptionAsync(async () =>
        {
            using HttpResponseMessage response = await client.GetAsync($"http://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/", completion);
            await response.Content.ReadAsStringAsync();
        }).WaitAsync(TimeSpan.FromSeconds(10));
        using TcpClient open = await serving;

        Assert.IsType<HttpRequestException>(error);
        Assert.IsType<TimeoutException>(Assert.IsType<IOException>(error.InnerException).InnerException);
    }

    // Answers the first request of one connection, and leaves the connection open.
    private static async Task<TcpClient> AnswerAsync(TcpListener server, string answer)
    {
        TcpClient connection = await server.AcceptTcpClientAsync();
        NetworkStream stream = connection.GetStream();
        _ = await stream.ReadAsync(new byte[4096]);
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(answer));
        return connection;
    }

    private sealed class Probe(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<string> Seen { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            try { return await base.SendAsync(request, cancellationToken); }
            catch (Exception ex) { Seen.Add($"{w.ElapsedMilliseconds}ms {ex.GetType().Name}: {ex.Message} -> {ex.InnerException?.GetType().Name}: {ex.InnerException?.Message} -> {ex.InnerException?.InnerException?.GetType().Name}"); throw; }
        }
    }

    // Answers one request on one connection and closes it: returns the method and the Cookie header of the request.
    private static async Task<(string Method, string? Cookie)> AnswerJsonAsync(TcpListener server, string json, string? setCookie)
    {
        using TcpClient connection = await server.AcceptTcpClientAsync();
        NetworkStream stream = connection.GetStream();
        List<byte> read = [];
        byte[] buffer = new byte[4096];
        int headEnd;
        while ((headEnd = HeadEnd(read)) < 0)
        {
            int count = await stream.ReadAsync(buffer);
            if (count == 0)
            {
                throw new IOException("The connection closed before the end of the request.");
            }

            read.AddRange(buffer.AsSpan(0, count));
        }

        string[] head = System.Text.Encoding.ASCII.GetString([.. read], 0, headEnd).Split("\r\n");
        string? Header(string name) => head.Skip(1)
            .Where(line => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
            .Select(line => line[(name.Length + 1)..].Trim())
            .FirstOrDefault();

        int body = int.Parse(Header("Content-Length") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        while (read.Count < headEnd + 4 + body)
        {
            int count = await stream.ReadAsync(buffer);
            if (count == 0)
            {
                throw new IOException("The connection closed before the end of the body.");
            }

            read.AddRange(buffer.AsSpan(0, count));
        }

        byte[] content = System.Text.Encoding.UTF8.GetBytes(json);
        string answer = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n"
            + $"Content-Length: {content.Length}\r\nConnection: close\r\n"
            + (setCookie is null ? string.Empty : $"Set-Cookie: {setCookie}\r\n")
            + "\r\n";
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(answer));
        await stream.WriteAsync(content);
        return (head[0].Split(' ')[0], Header("Cookie"));
    }

    private static int HeadEnd(List<byte> read)
    {
        for (int i = 0; i + 3 < read.Count; i++)
        {
            if (read[i] == '\r' && read[i + 1] == '\n' && read[i + 2] == '\r' && read[i + 3] == '\n')
            {
                return i;
            }
        }

        return -1;
    }
}
