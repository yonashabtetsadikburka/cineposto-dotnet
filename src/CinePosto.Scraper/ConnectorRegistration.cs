using CinePosto.Connectors;
using CinePosto.Connectors.AstraGubbio;
using CinePosto.Connectors.Clarici;
using CinePosto.Connectors.AstraSanGiustino;
using CinePosto.Connectors.DonBosco;
using CinePosto.Connectors.EdLewis;
using CinePosto.Connectors.Metropolis;
using CinePosto.Connectors.Monicelli;
using CinePosto.Connectors.MultisalaCorso;
using CinePosto.Connectors.Pegasus;
using CinePosto.Connectors.PoliteamaLucioli;
using CinePosto.Connectors.PostModernissimo;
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
    /// Cinemas whose terms do not clear the use (requirements, section 9). The owner decided on 2026-12-16 to publish
    /// their showings anyway, with facts only: their descriptions, posters and backdrops are not stored (see
    /// <see cref="SourceContent.FactsOnly"/>), and the posters and backdrops shown come from TMDB.
    /// </summary>
    public static IReadOnlySet<string> FactsOnly { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            CinemaCatalog.UciPerugia.Slug,
            CinemaCatalog.TheSpaceCorciano.Slug,
            CinemaCatalog.TheSpaceTerni.Slug,
            CinemaCatalog.DonBosco.Slug,
        };

    /// <summary>
    /// Where the images of the <see cref="FactsOnly"/> sources are: none of them is kept, also when an address stored
    /// before the decision of 2026-12-16 is still in the database (<see cref="ImageEnricher"/>). A site with or without
    /// <c>www.</c> is the same.
    /// </summary>
    public static IReadOnlyList<Uri> FactsOnlyImageSources { get; } =
    [
        new("https://www.thespacecinema.it/"),
        new("https://ucicinemas.it/"),
        new("https://storage.googleapis.com/uci-infrastructure-bucket/"),
        new("https://www.cinemap.it/"),
    ];

    /// <summary>
    /// Cinemas whose requests are never retried and that have no second pass: the owner's decision of 2026-11-27 on The
    /// Space allows no retries (requirements, section 9).
    /// </summary>
    public static IReadOnlySet<string> NoRetry { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            CinemaCatalog.TheSpaceCorciano.Slug,
            CinemaCatalog.TheSpaceTerni.Slug,
        };

    /// <summary>
    /// The cinemas that must have no stored showtimes after a run: those only listed. A cinema that asks to be removed
    /// loses its connector and joins them, and the next run deletes what was stored for it.
    /// </summary>
    public static IReadOnlySet<string> WithoutShowtimes { get; } =
        CinemaCatalog.ListedOnly.Select(c => c.Slug).ToHashSet(StringComparer.Ordinal);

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
            Register(CinemaCatalog.PostModernissimo, new PostModernissimoConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.PoliteamaLucioli, new PoliteamaLucioliConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.Monicelli, new MonicelliConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.MultisalaCorso, new MultisalaCorsoConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.Pegasus, new PegasusConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.EdLewis, new EdLewisConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.AstraSanGiustino, new AstraSanGiustinoConnector(httpClient, clock, pageDelay)),
            Register(CinemaCatalog.DonBosco, new DonBoscoConnector(httpClient, clock, pageDelay)),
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
