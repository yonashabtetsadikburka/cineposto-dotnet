using CinePosto.Web;

// The runtime image has no curl, so the container healthcheck probes the app through the app itself.
if (args.Contains(HealthProbe.Flag))
{
    return await HealthProbe.RunAsync();
}

// The pages are drawn on the server, with real addresses. The data comes from the Api (CINEPOSTO_API_BASE_URL).
WebApplication? app = WebApp.Create(args, settings: null, out string? error);
if (app is null)
{
    Console.Error.WriteLine(error);
    return 1;
}

await app.RunAsync();
return 0;
