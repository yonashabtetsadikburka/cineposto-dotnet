using CinePosto.Connectors;
using CinePosto.Connectors.Clarici;
using CinePosto.Connectors.TheSpace;
using CinePosto.Connectors.Uci;
using CinePosto.Domain.Models;
using CinePosto.Infrastructure.Catalog;

namespace CinePosto.Scraper;

/// <summary>A connector together with the cinema it scrapes.</summary>
internal sealed record ConnectorRegistration(Cinema Cinema, ICinemaConnector Connector);

/// <summary>The single place that lists the connectors. New cinemas are added here and in the cinema catalog.</summary>
internal static class ConnectorRegistry
{
    /// <summary>
    /// Cinemas that never run in live mode, whatever the configuration says. UCI is not cleared: see section 9 of the
    /// requirements.
    /// </summary>
    public static IReadOnlySet<string> FixturesOnly { get; } =
        new HashSet<string>(StringComparer.Ordinal) { CinemaCatalog.UciPerugia.Slug };

    /// <summary>The connectors of the chosen cinemas, in the order of the list below. Null means all of them.</summary>
    public static IReadOnlyList<ConnectorRegistration> Create(
        HttpClient httpClient,
        TimeProvider clock,
        ClariciOptions clariciOptions,
        UciOptions uciOptions,
        TheSpaceOptions theSpaceCorciano,
        TheSpaceOptions theSpaceTerni,
        IReadOnlySet<string>? cinemas = null)
    {
        ConnectorRegistration[] all =
        [
            Register(CinemaCatalog.Clarici, new ClariciConnector(httpClient, clock, clariciOptions)),
            Register(CinemaCatalog.UciPerugia, new UciConnector(httpClient, clock, uciOptions)),
            Register(CinemaCatalog.TheSpaceCorciano, new TheSpaceConnector(httpClient, theSpaceCorciano, clock)),
            Register(CinemaCatalog.TheSpaceTerni, new TheSpaceConnector(httpClient, theSpaceTerni, clock)),
        ];
        return cinemas is null ? all : [.. all.Where(r => cinemas.Contains(r.Cinema.Slug))];
    }

    private static ConnectorRegistration Register(Cinema cinema, ICinemaConnector connector)
    {
        if (!string.Equals(cinema.Slug, connector.CinemaSlug, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Connector '{connector.CinemaSlug}' does not match catalog cinema '{cinema.Slug}'.");
        }

        return new ConnectorRegistration(cinema, connector);
    }
}
