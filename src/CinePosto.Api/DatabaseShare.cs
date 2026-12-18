using System.Globalization;
using CinePosto.Infrastructure.Persistence;

namespace CinePosto.Api;

/// <summary>
/// The settings of the shared database (ADR 0005). Without <see cref="SharePathKey"/> the Api opens
/// <c>CINEPOSTO_DB_PATH</c> directly, as on a local run.
/// </summary>
internal static class DatabaseShare
{
    /// <summary>The database file on the share.</summary>
    public const string SharePathKey = "CINEPOSTO_DB_SHARE_PATH";

    /// <summary>How often the share is checked for a newer file, in seconds.</summary>
    public const string CheckSecondsKey = "CINEPOSTO_DB_SHARE_CHECK_SECONDS";

    public const int DefaultCheckSeconds = 300;
    public const int MinCheckSeconds = 10;
    public const int MaxCheckSeconds = 86400;

    /// <summary>Reads the interval of the checks; null with an error when the value is not usable.</summary>
    public static TimeSpan? ReadCheckInterval(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return TimeSpan.FromSeconds(DefaultCheckSeconds);
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) && seconds is >= MinCheckSeconds and <= MaxCheckSeconds)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        error = $"{CheckSecondsKey} must be a whole number from {MinCheckSeconds} to {MaxCheckSeconds}.";
        return null;
    }

    /// <summary>Writes what a refresh did to the log; a refresh that changed nothing is not written.</summary>
    public static void Log(ILogger logger, DatabaseCopyResult result)
    {
        string serving = result.ServingEmpty ? " An empty database is served until the share gives one." : string.Empty;
        switch (result.Outcome)
        {
            case DatabaseCopyOutcome.Taken:
                logger.LogInformation("The database of the share is now in use.");
                break;
            case DatabaseCopyOutcome.NotOnShare:
                logger.LogWarning("The share holds no database file.{Serving}", serving);
                break;
            case DatabaseCopyOutcome.Unreachable:
                logger.LogWarning(result.Error, "The share of the database cannot be read.{Serving}", serving);
                break;
            case DatabaseCopyOutcome.Failed:
                logger.LogError(result.Error, "The database file of the share cannot be used; the copy taken before stays in use.{Serving}", serving);
                break;
        }
    }
}

/// <summary>Checks the share for a newer database file at a fixed interval, for as long as the Api runs.</summary>
internal sealed class DatabaseShareRefresher(DatabaseCopy copy, TimeSpan interval, ILogger<DatabaseShareRefresher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                DatabaseShare.Log(logger, await copy.RefreshAsync(stoppingToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The next check may work: the copy in use stays.
                logger.LogError(ex, "The check of the database share failed.");
            }
        }
    }
}
