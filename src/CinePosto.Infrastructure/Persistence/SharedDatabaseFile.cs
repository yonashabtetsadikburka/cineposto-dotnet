using Microsoft.Data.Sqlite;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>
/// The database file kept on a file share, for the Scraper (ADR 0005). The share only stores the file: SQLite must not
/// be opened on a network share, so the file is copied to a local disk before the run and put back whole after it.
/// </summary>
public static class SharedDatabaseFile
{
    private const int BufferSize = 81920;

    /// <summary>The file that keeps the database the last publish replaced, next to the shared file.</summary>
    public static string PreviousOf(string sharePath) => sharePath + ".previous";

    /// <summary>
    /// Copies the shared file to <paramref name="localPath"/>, replacing the database there. False when the share holds
    /// no database yet, which happens on the first run only.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The folder of the share does not exist: the share is not mounted.</exception>
    /// <exception cref="IOException">
    /// Only the previous file is on the share. Starting from an empty database would then replace the data of the share,
    /// so the run must stop.
    /// </exception>
    public static async Task<bool> TakeAsync(string sharePath, string localPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);

        string folder = FolderOf(sharePath);
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"The folder of the database share, {folder}, does not exist.");
        }

        Directory.CreateDirectory(FolderOf(localPath));
        DeleteDatabase(localPath);
        if (!File.Exists(sharePath))
        {
            if (File.Exists(PreviousOf(sharePath)))
            {
                throw new IOException($"{sharePath} is missing but {PreviousOf(sharePath)} is there: the share is not as the last run left it.");
            }

            return false;
        }

        await CopyAsync(sharePath, localPath, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Writes the database at <paramref name="localPath"/> to the share as one file, without a write-ahead log, and keeps
    /// the file it replaces as <see cref="PreviousOf"/>. The new file is written under a temporary name and renamed once
    /// complete, so a reader of the share finds either the old file or the new one, never half a file.
    /// Returns the size of the file, in bytes.
    /// </summary>
    public static async Task<long> PublishAsync(string localPath, string sharePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sharePath);

        string snapshot = localPath + ".publish";
        string incoming = $"{sharePath}.{Guid.NewGuid():N}.tmp";
        File.Delete(snapshot);
        try
        {
            // A consistent copy of everything committed, in one file, whatever the journal mode of the source.
            SqliteConnection connection = new(CinePostoDatabase.BuildConnectionString(localPath));
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                SqliteCommand vacuum = connection.CreateCommand();
                await using (vacuum.ConfigureAwait(false))
                {
                    vacuum.CommandText = "VACUUM INTO $path;";
                    vacuum.Parameters.AddWithValue("$path", snapshot);
                    await vacuum.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            await CopyAsync(snapshot, incoming, cancellationToken).ConfigureAwait(false);
            if (File.Exists(sharePath))
            {
                File.Copy(sharePath, PreviousOf(sharePath), overwrite: true);
            }

            File.Move(incoming, sharePath, overwrite: true);
            return new FileInfo(sharePath).Length;
        }
        finally
        {
            TryDelete(incoming);
            TryDelete(snapshot);
        }
    }

    /// <summary>Copies a file to a path that must not exist yet.</summary>
    internal static async Task CopyAsync(string from, string to, CancellationToken cancellationToken)
    {
        FileStream source = new(from, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        await using (source.ConfigureAwait(false))
        {
            FileStream target = new(to, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
            await using (target.ConfigureAwait(false))
            {
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Deletes a database file and the journal files SQLite keeps next to it.</summary>
    internal static void DeleteDatabase(string path)
    {
        if (!Directory.Exists(FolderOf(path)))
        {
            return;
        }

        File.Delete(path);
        File.Delete(path + "-wal");
        File.Delete(path + "-shm");
        File.Delete(path + "-journal");
    }

    /// <summary>Deletes a file, leaving it when it cannot be deleted now (on Windows, while it is open).</summary>
    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next time.
        }
    }

    private static string FolderOf(string path) =>
        Path.GetDirectoryName(Path.GetFullPath(path)) ?? Path.GetPathRoot(Path.GetFullPath(path))!;
}
