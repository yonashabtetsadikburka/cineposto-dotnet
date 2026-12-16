using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;

namespace CinePosto.Scraper;

/// <summary>Runs every connector, stores what it found and reports one line per cinema.</summary>
internal sealed class ScraperRunner
{
    private readonly IScrapeResultWriter _writer;
    private readonly TimeProvider _clock;
    private readonly TextWriter _output;
    private readonly PosterSizeEnricher? _posters;
    private readonly IScrapeFailureLog? _failures;
    private readonly TimeSpan _secondPassDelay;

    public ScraperRunner(
        IScrapeResultWriter writer,
        TimeProvider clock,
        TextWriter output,
        PosterSizeEnricher? posters = null,
        IScrapeFailureLog? failures = null,
        TimeSpan secondPassDelay = default)
    {
        _writer = writer;
        _clock = clock;
        _output = output;
        _posters = posters;
        _failures = failures;
        _secondPassDelay = secondPassDelay;
    }

    /// <summary>
    /// Returns 0 when every cinema produced data and 1 when at least one failed without producing any film.
    /// A failing connector never stops the others. The cinemas that failed without producing any film are run once
    /// more, after the delay of the second pass (NFR-04), except those of <see cref="ConnectorRegistry.NoRetry"/>.
    /// Every failure is recorded in the failure log (FR-11), and so is the final outcome of each cinema: a line
    /// <c>alert</c> is written for a cinema that failed <see cref="FailureReport.AlertThreshold"/> runs in a row or more
    /// (FR-13). Cancelling the token stops the run.
    /// </summary>
    public async Task<int> RunAsync(IReadOnlyList<ConnectorRegistration> registrations, ScrapeWindow window, ScraperMode mode, CancellationToken cancellationToken)
    {
        List<ConnectorRegistration> failed = await RunPassAsync(registrations, window, mode, 1, cancellationToken).ConfigureAwait(false);

        List<ConnectorRegistration> again = [.. failed.Where(r => !ConnectorRegistry.NoRetry.Contains(r.Cinema.Slug))];
        if (again.Count > 0)
        {
            _output.WriteLine(
                $"second_pass cinemas={again.Count} delay_seconds={_secondPassDelay.TotalSeconds:0} slugs={string.Join(',', again.Select(r => r.Cinema.Slug))}");
            if (_secondPassDelay > TimeSpan.Zero)
            {
                await Task.Delay(_secondPassDelay, _clock, cancellationToken).ConfigureAwait(false);
            }

            List<ConnectorRegistration> stillFailed = await RunPassAsync(again, window, mode, 2, cancellationToken).ConfigureAwait(false);
            failed = [.. failed.Except(again), .. stillFailed];
        }

        if (_failures is not null)
        {
            foreach (ConnectorRegistration registration in registrations)
            {
                bool cinemaFailed = failed.Contains(registration);
                int inARow = await _failures.RecordOutcomeAsync(registration.Cinema.Slug, cinemaFailed, cancellationToken).ConfigureAwait(false);
                if (inARow >= FailureReport.AlertThreshold)
                {
                    _output.WriteLine($"alert cinema={registration.Cinema.Slug} consecutive_failures={inARow}");
                }
            }
        }

        return failed.Count > 0 ? 1 : 0;
    }

    // Runs the cinemas once and returns those that failed without producing any film.
    private async Task<List<ConnectorRegistration>> RunPassAsync(
        IReadOnlyList<ConnectorRegistration> registrations, ScrapeWindow window, ScraperMode mode, int pass, CancellationToken cancellationToken)
    {
        List<ConnectorRegistration> failed = [];
        foreach (ConnectorRegistration registration in registrations)
        {
            ScrapeResult result = await ScrapeSafelyAsync(registration, window, cancellationToken).ConfigureAwait(false);
            if (ConnectorRegistry.FactsOnly.Contains(registration.Cinema.Slug))
            {
                result = SourceContent.FactsOnly(result);
            }

            // The sizes are needed when the films are stored: of two posters of one film the better one is kept.
            if (_posters is not null)
            {
                await _posters.MeasureAsync(result, cancellationToken).ConfigureAwait(false);
            }

            SaveOutcome outcome = await _writer.SaveAsync(registration.Cinema, result, cancellationToken).ConfigureAwait(false);

            string modeName = mode.ToString().ToLowerInvariant();
            string passText = pass > 1 ? $" pass={pass}" : string.Empty;
            _output.WriteLine(
                $"cinema={registration.Cinema.Slug}{passText} mode={modeName} films={result.Films.Count} showings={outcome.Showings} errors={result.Errors.Count} showings_replaced={outcome.ShowingsReplaced.ToString().ToLowerInvariant()}");
            foreach (ConnectorError error in result.Errors)
            {
                _output.WriteLine($"error cinema={error.CinemaSlug} phase={error.Phase} type={error.ExceptionType}");
            }

            if (_failures is not null && result.Errors.Count > 0)
            {
                await _failures.RecordFailuresAsync(result.Errors, pass, cancellationToken).ConfigureAwait(false);
            }

            if (result.Errors.Count > 0 && result.Films.Count == 0)
            {
                failed.Add(registration);
            }
        }

        return failed;
    }

    private async Task<ScrapeResult> ScrapeSafelyAsync(ConnectorRegistration registration, ScrapeWindow window, CancellationToken cancellationToken)
    {
        try
        {
            return await registration.Connector.ScrapeAsync(window.Today, window.Dates, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // An HTTP timeout surfaces as a TaskCanceledException while the run itself is not being cancelled.
            // The connectors let it through, so it is recorded here as a failure of that cinema only.
            return new ScrapeResult
            {
                Errors =
                [
                    new ConnectorError
                    {
                        CinemaSlug = registration.Cinema.Slug,
                        Timestamp = _clock.GetUtcNow(),
                        ExceptionType = ex.GetType().Name,
                        Phase = ex is OperationCanceledException ? "timeout" : "scrape",
                        Detail = ex.Message,
                    },
                ],
            };
        }
    }
}
