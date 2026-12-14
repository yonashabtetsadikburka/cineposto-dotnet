using System.Net;

namespace CinePosto.Connectors.Tests.Pages;

/// <summary>Answers from memory and records what was asked. An unknown address is a 404.</summary>
internal sealed class PageHandler(Dictionary<string, (HttpStatusCode Status, string Body)> pages) : HttpMessageHandler
{
    public List<string> Asked { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri!.AbsoluteUri;
        Asked.Add(url);
        (HttpStatusCode status, string body) = pages.GetValueOrDefault(url, (HttpStatusCode.NotFound, string.Empty));
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
