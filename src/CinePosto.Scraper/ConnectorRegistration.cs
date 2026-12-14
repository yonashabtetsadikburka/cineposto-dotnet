using CinePosto.Connectors;
using CinePosto.Connectors.AstraGubbio;
using CinePosto.Connectors.Clarici;
using CinePosto.Connectors.Metropolis;
using CinePosto.Connectors.SalaFrau;
using CinePosto.Connectors.SchemaOrg;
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
    /// Cinemas that never run in live mode, whatever the configuration says: the site is public, the terms of The Space
    /// do not allow republishing its data, and UCI is not cleared (requirements, section 9). The site lists them with a
    /// link to their own website.
    /// </summary>
    public static IReadOnlySet<string> FixturesOnly { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            CinemaCatalog.UciPerugia.Slug,
            CinemaCatalog.TheSpaceCorciano.Slug,
            CinemaCatalog.TheSpaceTerni.Slug,
        };

    /// <summary>
    /// The cinemas that must have no stored showtimes after a run. In live mode what is stored for a cinema of
    /// <see cref="FixturesOnly"/> can only be left from saved responses, so it goes.
    /// </summary>
    public static IReadOnlySet<string> WithoutShowtimes(ScraperMode mode) =>
        mode == ScraperMode.Live ? FixturesOnly : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The connectors of the chosen cinemas, in the order of the list below. Null means all of them.</summary>
    public static IReadOnlyList<ConnectorRegistration> Create(
        HttpClient httpClient,
        TimeProvider clock,
        ClariciOptions clariciOptions,
        UciOptions uciOptions,
        TheSpaceOptions theSpaceCorciano,
        TheSpaceOptions theSpaceTerni,
        IReadOnlyList<SchemaOrgOptions> schemaOrgCinemas,
        TimeSpan? pageDelay = null,
        IReadOnlySet<string>? cinemas = null)
    {
        ConnectorRegistration[] all =
        [
            Register(CinemaCatalog.Clarici, new ClariciConnector(httpClient, clock, clariciOptions)),
            Register(CinemaCatalog.ClariciSupercinema, new ClariciConnector(httpClient, clock, clariciOptions.AtSupercinema())),
            Register(CinemaCatalog.UciPerugia, new UciConnector(httpClient, clock, uciOptions)),
            Register(CinemaCatalog.TheSpaceCorciano, new TheSpaceConnector(httpClient, theSpaceCorciano, clock)),
            Register(CinemaCatalog.TheSpaceTerni, new TheSpaceConnector(httpClient, theSpaceTerni, clock)),
            .. schemaOrgCinemas.Select(options => Register(
                CinemaCatalog.Find(options.CinemaSlug) ?? throw new InvalidOperationException($"Cinema '{options.CinemaSlug}' is not in the catalog."),
                new SchemaOrgConnector(httpClient, options, clock))),
            Register(CinemaCatalog.Metropolis, new MetropolisConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.AstraGubbio, new AstraGubbioConnector(httpClient, clock)),
            Register(CinemaCatalog.SalaFrau, new SalaFrauConnector(httpClient, clock, pageDelay)),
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
