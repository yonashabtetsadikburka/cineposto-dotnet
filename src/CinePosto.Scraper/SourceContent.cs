using CinePosto.Domain.Models;

namespace CinePosto.Scraper;

/// <summary>What is kept of the content of a source.</summary>
internal static class SourceContent
{
    /// <summary>
    /// Keeps the facts of a result: titles, days, times, screens, languages, durations, directors, genres and the links
    /// to the pages of the source. Descriptions, posters and backdrops, which are protected by copyright, are dropped.
    /// What other cinemas give for the same film is not touched: the store never blanks out a stored value.
    /// </summary>
    public static ScrapeResult FactsOnly(ScrapeResult result) => result with
    {
        Films = [.. result.Films.Select(film => film with { Description = null, Poster = null, Backdrop = null })],
    };
}
