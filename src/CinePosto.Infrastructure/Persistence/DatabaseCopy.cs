using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>
/// The local copy of the shared database that the Api reads (ADR 0005). <see cref="RefreshAsync"/> takes the file of the
/// share when it changed, applies the pending migrations to the copy and only then moves new requests to it. A file that
/// cannot be copied or opened is not used: the copy taken before stays in use. The copy is opened read-only.
/// </summary>
public sealed class DatabaseCopy
{
    private readonly string _sharePath;
    private readonly string _folder;
    private readonly string _name;
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private (DateTime Written, long Length)? _seen;
    private string? _current;
    private string? _previous;
    private volatile string? _connectionString;
    private int _number;

    /// <param name="sharePath">The database file on the share.</param>
    /// <param name="localPath">
    /// Where the copies go: each copy is a new file next to this path (<c>cineposto.db</c> gives <c>cineposto.copy-1.db</c>,
    /// then <c>cineposto.copy-2.db</c>), so the requests still reading a copy are not disturbed by the next one.
    /// </param>
    public DatabaseCopy(string sharePath, string localPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);

        _sharePath = sharePath;
        string full = Path.GetFullPath(localPath);
        _folder = Path.GetDirectoryName(full) ?? Path.GetPathRoot(full)!;
        _name = Path.GetFileNameWithoutExtension(full);
    }

    /// <summary>The read-only connection string of the copy in use.</summary>
    /// <exception cref="InvalidOperationException">No copy yet: <see cref="RefreshAsync"/> has not run.</exception>
    public string ConnectionString => _connectionString ?? throw new InvalidOperationException("No copy of the database yet.");

    /// <summary>
    /// Takes the file of the share when it changed since the last time. When there is no copy yet and the share gives
    /// none, an empty database is served, so the Api starts before the first run of the Scraper.
    /// </summary>
    public async Task<DatabaseCopyResult> RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_current is null)
            {
                RemoveOldCopies();
            }

            (DateTime, long)? stamp;
            try
            {
                stamp = StampOfShare();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return await KeepOrStartEmptyAsync(DatabaseCopyOutcome.Unreachable, ex, cancellationToken).ConfigureAwait(false);
            }

            if (stamp is null)
            {
                return await KeepOrStartEmptyAsync(DatabaseCopyOutcome.NotOnShare, null, cancellationToken).ConfigureAwait(false);
            }

            if (stamp == _seen && _current is not null)
            {
                return new DatabaseCopyResult(DatabaseCopyOutcome.Unchanged);
            }

            string next = NextPath();
            try
            {
                await SharedDatabaseFile.CopyAsync(_sharePath, next, cancellationToken).ConfigureAwait(false);
                await PrepareAsync(next, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The same file is not tried again; a new file on the share is.
                Discard(next);
                _seen = stamp;
                return await KeepOrStartEmptyAsync(DatabaseCopyOutcome.Failed, ex, cancellationToken).ConfigureAwait(false);
            }

            _seen = stamp;
            Use(next);
            return new DatabaseCopyResult(DatabaseCopyOutcome.Taken);
        }
        finally
        {
            _refreshing.Release();
        }
    }

    // The folder of the share is checked too: a missing folder is a share that is not mounted, not an empty share.
    private (DateTime, long)? StampOfShare()
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(_sharePath));
        if (folder is not null && !Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The folder of the database share, {folder}, does not exist.");
        }

        FileInfo shared = new(_sharePath);
        return shared.Exists ? (shared.LastWriteTimeUtc, shared.Length) : null;
    }

    private async Task<DatabaseCopyResult> KeepOrStartEmptyAsync(DatabaseCopyOutcome outcome, Exception? error, CancellationToken cancellationToken)
    {
        if (_current is null)
        {
            string empty = NextPath();
            await PrepareAsync(empty, cancellationToken).ConfigureAwait(false);
            Use(empty);
            return new DatabaseCopyResult(outcome, error, ServingEmpty: true);
        }

        return new DatabaseCopyResult(outcome, error);
    }

    // Migrated with a writable connection, then left in rollback journal mode, so that read-only connections need no
    // -wal or -shm file. The pool of the writable connection is emptied, so the file is not kept open for writing.
    private static async Task PrepareAsync(string path, CancellationToken cancellationToken)
    {
        string writable = CinePostoDatabase.BuildConnectionString(path);
        try
        {
            CinePostoDbContext db = CinePostoDatabase.CreateContext(path);
            await using (db.ConfigureAwait(false))
            {
                await DatabaseInitializer.MigrateAsync(db, cancellationToken).ConfigureAwait(false);
                await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;", cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ClearPool(writable);
        }
    }

    private void Use(string path)
    {
        string? older = _previous;
        _previous = _current;
        _current = path;
        _connectionString = CinePostoDatabase.BuildReadOnlyConnectionString(path);

        // The copy before the one just replaced: no request has read it for a whole refresh.
        if (older is not null)
        {
            Discard(older);
        }
    }

    private string NextPath() => Path.Combine(_folder, $"{_name}.copy-{Interlocked.Increment(ref _number)}.db");

    // Copies left by an earlier start of the Api in the same folder.
    private void RemoveOldCopies()
    {
        if (!Directory.Exists(_folder))
        {
            Directory.CreateDirectory(_folder);
            return;
        }

        foreach (string file in Directory.EnumerateFiles(_folder, $"{_name}.copy-*.db*"))
        {
            SharedDatabaseFile.TryDelete(file);
        }
    }

    private static void Discard(string path)
    {
        ClearPool(CinePostoDatabase.BuildReadOnlyConnectionString(path));
        ClearPool(CinePostoDatabase.BuildConnectionString(path));
        foreach (string file in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            SharedDatabaseFile.TryDelete(file);
        }
    }

    private static void ClearPool(string connectionString)
    {
        using SqliteConnection connection = new(connectionString);
        SqliteConnection.ClearPool(connection);
    }
}

/// <summary>What <see cref="DatabaseCopy.RefreshAsync"/> did.</summary>
public enum DatabaseCopyOutcome
{
    /// <summary>A new file of the share is now in use.</summary>
    Taken,

    /// <summary>The file of the share did not change.</summary>
    Unchanged,

    /// <summary>The share holds no database file.</summary>
    NotOnShare,

    /// <summary>The share could not be read.</summary>
    Unreachable,

    /// <summary>The file of the share could not be copied or opened: it is not used.</summary>
    Failed,
}

/// <summary>The outcome of a refresh, the error behind it, and whether an empty database is served for lack of a copy.</summary>
public sealed record DatabaseCopyResult(DatabaseCopyOutcome Outcome, Exception? Error = null, bool ServingEmpty = false);
