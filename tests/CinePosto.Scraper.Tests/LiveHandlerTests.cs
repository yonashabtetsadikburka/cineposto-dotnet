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
        using HttpListener server = new();
        string root = $"http://localhost:{FreePort()}";
        server.Prefixes.Add($"{root}/");
        server.Start();

        List<(string Method, string? Cookie)> received = [];
        Task serving = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                HttpListenerContext context = await server.GetContextAsync();
                received.Add((context.Request.HttpMethod, context.Request.Headers["Cookie"]));
                if (context.Request.HttpMethod == "POST")
                {
                    context.Response.Headers.Add("Set-Cookie", "guest=abc123; Path=/; HttpOnly");
                }

                await using (StreamWriter writer = new(context.Response.OutputStream))
                {
                    await writer.WriteAsync("""{"result": []}""");
                }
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
        RetryHandler retries = new(ScraperApp.CreateLiveHandler(), TimeSpan.FromSeconds(10), TimeProvider.System, []);
        using HttpClient client = new(retries) { Timeout = TimeSpan.FromSeconds(1.5) };

        // A retry would wait 2 seconds, longer than the timeout of the client.
        HttpRequestException error = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync($"http://{host}:{((IPEndPoint)server.LocalEndpoint).Port}/"));

        Assert.IsType<AddressNotAllowedException>(error.InnerException);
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

    private static int FreePort()
    {
        using TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
