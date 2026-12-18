using CinePosto.Infrastructure.Catalog;
using CinePosto.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Tests;

/// <summary>
/// The database kept on a file share (ADR 0005): the Scraper takes and publishes the file
/// (<see cref="SharedDatabaseFile"/>), the Api reads a local copy (<see cref="DatabaseCopy"/>). The share is a folder of
/// the test; nothing is sent over a network.
/// </summary>
public sealed class SharedDatabaseTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));

    public SharedDatabaseTests()
    {
        Directory.CreateDirectory(ShareFolder);
    }

    private string ShareFolder => Path.Combine(_root, "share");

    private string SharePath => Path.Combine(ShareFolder, "cineposto.db");

    private string LocalPath(string name) => Path.Combine(_root, name, "cineposto.db");

    [Fact]
    public async Task APublishedDatabase_IsOneFile_AndTheNextRunTakesTheSameData()
    {
        string scraper = LocalPath("scraper");
        await WriteAsync(scraper, cinemas: 5);

        long bytes = await SharedDatabaseFile.PublishAsync(scraper, SharePath, CancellationToken.None);
        string next = LocalPath("next-run");
        bool taken = await SharedDatabaseFile.TakeAsync(SharePath, next, CancellationToken.None);

        Assert.True(taken);
        Assert.Equal(new FileInfo(SharePath).Length, bytes);
        Assert.Equal(["cineposto.db"], FilesOf(ShareFolder));
        Assert.Equal(5, await CinemasInAsync(next));
    }

    [Fact]
    public async Task APublish_KeepsTheFileItReplaces()
    {
        string scraper = LocalPath("scraper");
        await WriteAsync(scraper, cinemas: 3);
        await SharedDatabaseFile.PublishAsync(scraper, SharePath, CancellationToken.None);
        await WriteAsync(scraper, cinemas: 7);

        await SharedDatabaseFile.PublishAsync(scraper, SharePath, CancellationToken.None);

        Assert.Equal(["cineposto.db", "cineposto.db.previous"], FilesOf(ShareFolder));
        Assert.Equal(7, await CinemasOfCopyAsync(SharePath));
        Assert.Equal(3, await CinemasOfCopyAsync(SharedDatabaseFile.PreviousOf(SharePath)));
    }

    [Fact]
    public async Task TakingFromAnEmptyShare_GivesNothing_AndRemovesTheLocalDatabase()
    {
        string local = LocalPath("scraper");
        await WriteAsync(local, cinemas: 2);
        SqliteConnection.ClearAllPools();

        bool taken = await SharedDatabaseFile.TakeAsync(SharePath, local, CancellationToken.None);

        Assert.False(taken);
        Assert.False(File.Exists(local));
    }

    [Fact]
    public async Task TakingFromAShareThatIsNotMounted_Fails()
    {
        string missing = Path.Combine(_root, "not-mounted", "cineposto.db");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => SharedDatabaseFile.TakeAsync(missing, LocalPath("scraper"), CancellationToken.None));
    }

    [Fact]
    public async Task TakingWhenOnlyThePreviousFileIsThere_Fails()
    {
        await File.WriteAllTextAsync(SharedDatabaseFile.PreviousOf(SharePath), "kept");

        IOException error = await Assert.ThrowsAsync<IOException>(
            () => SharedDatabaseFile.TakeAsync(SharePath, LocalPath("scraper"), CancellationToken.None));

        Assert.Contains(".previous", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheApi_ServesAnEmptyDatabase_UntilTheShareGivesOne_ThenTakesEachNewFile()
    {
        DatabaseCopy copy = new(SharePath, LocalPath("api"));

        DatabaseCopyResult empty = await copy.RefreshAsync(CancellationToken.None);
        Assert.Equal(new DatabaseCopyResult(DatabaseCopyOutcome.NotOnShare, null, ServingEmpty: true), empty);
        Assert.Equal(0, await CinemasServedAsync(copy));

        await PublishAsync(cinemas: 4);
        Assert.Equal(DatabaseCopyOutcome.Taken, (await copy.RefreshAsync(CancellationToken.None)).Outcome);
        Assert.Equal(4, await CinemasServedAsync(copy));

        string connection = copy.ConnectionString;
        Assert.Equal(DatabaseCopyOutcome.Unchanged, (await copy.RefreshAsync(CancellationToken.None)).Outcome);
        Assert.Same(connection, copy.ConnectionString);

        await PublishAsync(cinemas: 9);
        Assert.Equal(DatabaseCopyOutcome.Taken, (await copy.RefreshAsync(CancellationToken.None)).Outcome);
        Assert.Equal(9, await CinemasServedAsync(copy));
    }

    [Fact]
    public async Task TheApi_KeepsItsCopy_WhenTheNewFileIsBroken_OrTheShareCannotBeRead()
    {
        DatabaseCopy copy = new(SharePath, LocalPath("api"));
        await PublishAsync(cinemas: 6);
        await copy.RefreshAsync(CancellationToken.None);

        await File.WriteAllTextAsync(SharePath, "this is not a database");
        File.SetLastWriteTimeUtc(SharePath, DateTime.UtcNow.AddMinutes(5));
        DatabaseCopyResult broken = await copy.RefreshAsync(CancellationToken.None);
        DatabaseCopyResult again = await copy.RefreshAsync(CancellationToken.None);

        Assert.Equal(DatabaseCopyOutcome.Failed, broken.Outcome);
        Assert.IsType<SqliteException>(broken.Error);
        Assert.False(broken.ServingEmpty);
        Assert.Equal(DatabaseCopyOutcome.Unchanged, again.Outcome);
        Assert.Equal(6, await CinemasServedAsync(copy));

        Directory.Delete(ShareFolder, recursive: true);
        DatabaseCopyResult unreachable = await copy.RefreshAsync(CancellationToken.None);

        Assert.Equal(DatabaseCopyOutcome.Unreachable, unreachable.Outcome);
        Assert.IsType<DirectoryNotFoundException>(unreachable.Error);
        Assert.Equal(6, await CinemasServedAsync(copy));
    }

    [Fact]
    public async Task TheApi_StartsOnAnEmptyDatabase_WhenTheFirstFileIsBroken()
    {
        await File.WriteAllTextAsync(SharePath, "this is not a database");
        DatabaseCopy copy = new(SharePath, LocalPath("api"));

        DatabaseCopyResult result = await copy.RefreshAsync(CancellationToken.None);

        Assert.Equal(DatabaseCopyOutcome.Failed, result.Outcome);
        Assert.True(result.ServingEmpty);
        Assert.Equal(0, await CinemasServedAsync(copy));
    }

    [Fact]
    public async Task TheCopyOfTheApi_CannotBeWritten()
    {
        await PublishAsync(cinemas: 2);
        DatabaseCopy copy = new(SharePath, LocalPath("api"));
        await copy.RefreshAsync(CancellationToken.None);

        await using CinePostoDbContext db = ContextOf(copy);
        Exception? error = await Record.ExceptionAsync(
            () => new SqliteShowtimeStore(db).ListCinemasAsync(CinemaCatalog.All, new HashSet<string>(), CancellationToken.None));

        Assert.NotNull(error);
        Assert.Contains("readonly", (error.InnerException ?? error).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheApi_KeepsAtMostTwoCopies_AndRemovesThoseOfAnEarlierStart()
    {
        string local = LocalPath("api");
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(local)!, "cineposto.copy-41.db"), "left by an earlier start");
        DatabaseCopy copy = new(SharePath, local);

        for (int cinemas = 1; cinemas <= 4; cinemas++)
        {
            await PublishAsync(cinemas);
            await copy.RefreshAsync(CancellationToken.None);
            SqliteConnection.ClearAllPools();
        }

        string[] copies = FilesOf(Path.GetDirectoryName(local)!);
        Assert.DoesNotContain("cineposto.copy-41.db", copies);
        Assert.InRange(copies.Length, 1, 2);
        Assert.Equal(4, await CinemasServedAsync(copy));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // A run of the Scraper that leaves the given number of cinemas, published to the share with a newer time.
    private async Task PublishAsync(int cinemas)
    {
        string scraper = LocalPath("scraper");
        await WriteAsync(scraper, cinemas);
        await SharedDatabaseFile.PublishAsync(scraper, SharePath, CancellationToken.None);
        File.SetLastWriteTimeUtc(SharePath, DateTime.UtcNow.AddSeconds(cinemas));
    }

    // A database with only the first cinemas of the catalog.
    private static async Task WriteAsync(string path, int cinemas)
    {
        SqliteConnection.ClearAllPools();
        SharedDatabaseFile.DeleteDatabase(path);
        await using CinePostoDbContext db = CinePostoDatabase.CreateContext(path);
        await DatabaseInitializer.MigrateAsync(db, CancellationToken.None);
        await new SqliteShowtimeStore(db).ListCinemasAsync([.. CinemaCatalog.All.Take(cinemas)], new HashSet<string>(), CancellationToken.None);
    }

    private static async Task<int> CinemasInAsync(string path)
    {
        await using CinePostoDbContext db = CinePostoDatabase.CreateContext(path);
        return (await new SqliteShowtimeStore(db).GetDatasetInfoAsync(CancellationToken.None)).Cinemas;
    }

    // Reads a file of the share through a copy, so the file itself is not changed.
    private async Task<int> CinemasOfCopyAsync(string path)
    {
        string check = Path.Combine(_root, "check", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(check)!);
        File.Copy(path, check);
        return await CinemasInAsync(check);
    }

    private static async Task<int> CinemasServedAsync(DatabaseCopy copy)
    {
        await using CinePostoDbContext db = ContextOf(copy);
        return (await new SqliteShowtimeStore(db).GetDatasetInfoAsync(CancellationToken.None)).Cinemas;
    }

    private static CinePostoDbContext ContextOf(DatabaseCopy copy) =>
        new(new DbContextOptionsBuilder<CinePostoDbContext>().UseSqlite(copy.ConnectionString).Options);

    private static string[] FilesOf(string folder) =>
        [.. Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
}
