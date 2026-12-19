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

        // Each connection is served on its own, and one that closes without a request is left alone: the pool of the
        // client may open a connection it never uses, and a server that took exactly three connections in a row then
        // stopped, so the next request waited until the timeout of the client.
        List<(string Method, string? Cookie)> received = [];
        using CancellationTokenSource stop = new();
        Task serving = ServeJsonAsync(server, """{"result": []}""", "guest=abc123; Path=/; HttpOnly", received, stop.Token);

        TheSpaceOptions options = TheSpaceOptions.Corciano with
        {
            ApiBaseUrl = $"{root}/api",
            RequestDelay = TimeSpan.Zero,
        };
        using HttpClient client = new(ScraperApp.CreateLiveHandler(IPAddress.IsLoopback)) { Timeout = TimeSpan.FromSeconds(10) };
        DateOnly day = new(2026, 9, 22);

        ScrapeResult result = await new TheSpaceConnector(client, options).ScrapeAsync(day, [day, day.AddDays(1)], CancellationToken.None);
        await stop.CancelAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(result.Errors);
        Assert.Equal(
            [("POST", null), ("GET", "guest=abc123"), ("GET", "guest=abc123")],
            received);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("site.localhost")]
    public async Task LiveHandler_DoesNotContactThisMachine_AndDoesNotTryAgain(string host)
    {
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        // The clock records the wait before a retry and ends it at once. The names under localhost are never looked up
        // (PublicAddress), so no failing lookup can be tried again.
        RecordingClock clock = new();
        RetryHandler retries = new(ScraperApp.CreateLiveHandler(), TimeSpan.FromSeconds(10), clock, []);
        using HttpClient client = new(retries) { Timeout = Timeout.InfiniteTimeSpan };

        HttpRequestException error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync($"http://{host}:{((IPEndPoint)server.LocalEndpoint).Port}/")).WaitAsync(TimeSpan.FromSeconds(30));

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
        // The timeout of the attempt starts before the connection. On a busy runner the connection and the head took more
        // than half a second: the attempt ended before the body and was tried again. Three seconds leave the body to end it.
        RetryHandler retries = new(ScraperApp.CreateLiveHandler(IPAddress.IsLoopback), TimeSpan.FromSeconds(3), TimeProvider.System, []);
        using HttpClient client = new(retries) { Timeout = Timeout.InfiniteTimeSpan };

        Exception? error = await Record.ExceptionAsync(async () =>
        {
            using HttpResponseMessage response = await client.GetAsync($"http://127.0.0.1:{((IPEndPoint)site.LocalEndpoint).Port}/", completion);
            await response.Content.ReadAsStringAsync();
        }).WaitAsync(TimeSpan.FromSeconds(30));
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

    // Answers every connection until stopped, each with the JSON and Connection: close, the first answer also with the
    // cookie. Adds the method and the Cookie header of each request to received, in the order they came.
    private static async Task ServeJsonAsync(
        TcpListener server, string json, string setCookie, List<(string Method, string? Cookie)> received, CancellationToken stop)
    {
        List<Task> connections = [];
        try
        {
            while (true)
            {
                TcpClient connection = await server.AcceptTcpClientAsync(stop);
                connections.Add(Task.Run(async () =>
                {
                    using (connection)
                    {
                        try
                        {
                            await AnswerJsonAsync(connection, json, setCookie, received);
                        }
                        catch (IOException)
                        {
                            // A connection closed without a request.
                        }
                    }
                }, CancellationToken.None));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            await Task.WhenAll(connections);
        }
    }

    private static async Task AnswerJsonAsync(TcpClient connection, string json, string setCookie, List<(string Method, string? Cookie)> received)
    {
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

        bool first;
        lock (received)
        {
            first = received.Count == 0;
            received.Add((head[0].Split(' ')[0], Header("Cookie")));
        }

        byte[] content = System.Text.Encoding.UTF8.GetBytes(json);
        string answer = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n"
            + $"Content-Length: {content.Length}\r\nConnection: close\r\n"
            + (first ? $"Set-Cookie: {setCookie}\r\n" : string.Empty)
            + "\r\n";
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(answer));
        await stream.WriteAsync(content);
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
