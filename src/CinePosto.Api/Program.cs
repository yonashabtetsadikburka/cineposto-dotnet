using CinePosto.Api;
using CinePosto.Api.Endpoints;
using CinePosto.Infrastructure;
using CinePosto.Infrastructure.Persistence;

// The runtime image has no curl, so the container healthcheck probes the app through the app itself.
if (args.Contains(HealthProbe.Flag))
{
    return await HealthProbe.RunAsync();
}

// The Api serves JSON only. The pages are served by CinePosto.Web, which reads the catalog through this Api.
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// There is deliberately no default token: without a usable one the app refuses to start.
string? adminToken = builder.Configuration["ADMIN_TOKEN"];
if (!AdminOptions.IsValidToken(adminToken))
{
    Console.Error.WriteLine($"ADMIN_TOKEN is missing or shorter than {AdminOptions.MinimumTokenLength} characters. Refusing to start.");
    return 1;
}

string databasePath = builder.Configuration["CINEPOSTO_DB_PATH"] ?? "cineposto.db";
string? sharePath = builder.Configuration[DatabaseShare.SharePathKey];

builder.Services.AddSingleton(new AdminOptions(adminToken!));

// ADR 0005: with a share, the Api reads a local copy of the shared file and checks the share for a newer one.
DatabaseCopyResult? firstCopy = null;
if (string.IsNullOrWhiteSpace(sharePath))
{
    builder.Services.AddCinePostoPersistence(databasePath);
}
else
{
    if (DatabaseShare.ReadCheckInterval(builder.Configuration[DatabaseShare.CheckSecondsKey], out string? intervalError) is not TimeSpan interval)
    {
        Console.Error.WriteLine(intervalError);
        return 1;
    }

    DatabaseCopy copy = new(sharePath.Trim(), databasePath);
    firstCopy = await copy.RefreshAsync(CancellationToken.None);
    builder.Services.AddCinePostoPersistence(copy);
    builder.Services.AddHostedService(provider =>
        new DatabaseShareRefresher(copy, interval, provider.GetRequiredService<ILogger<DatabaseShareRefresher>>()));
}
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

WebApplication app = builder.Build();

// Create the database or apply pending migrations before serving traffic.
if (firstCopy is null)
{
    using IServiceScope scope = app.Services.CreateScope();
    CinePostoDbContext db = scope.ServiceProvider.GetRequiredService<CinePostoDbContext>();
    await DatabaseInitializer.MigrateAsync(db, app.Lifetime.ApplicationStopping);
}
else
{
    // The copy is migrated when it is taken.
    DatabaseShare.Log(app.Logger, firstCopy);
}

app.MapHealthChecks("/health");
app.MapCatalogEndpoints();

await app.RunAsync();
return 0;
