using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Cinemas;
using CinePosto.Web.Filters;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>A place of the "Explore" menu, or a step of the breadcrumbs.</summary>
public sealed record PlaceLink(string Name, string Url, int Count, bool Current);

/// <summary>
/// The cinemas: near the visitor (<c>/cinema</c>), or of a place (<c>/cinema/umbria/perugia/corciano</c>). The list is
/// drawn here; the filters, the order and the page are in the address. With <c>?vista=mappa</c> the same
/// cinemas are beside a map, which /js/mappa.js draws: without it the list still works.
/// </summary>
public sealed class CinemasModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>The value of <c>vista</c> that shows the map. Any other value shows the list.</summary>
    public const string MapView = "mappa";

    /// <summary>How many cinemas a page of the list has.</summary>
    public const int PageSize = 24;

    /// <summary>How many cinemas the map shows at once. Beyond it, the page asks to look at a smaller area.</summary>
    public const int MapPageSize = 200;

    private const string ListPath = "/cinema";

    [BindProperty(SupportsGet = true, Name = "vista")]
    public string? View { get; set; }

    /// <summary>The slug of the cinema to show on the map.</summary>
    [BindProperty(SupportsGet = true, Name = "cinema")]
    public string? Wanted { get; set; }

    public bool IsMap => View == MapView;

    /// <summary>Where the images of the map come from.</summary>
    public string TileUrl { get; } = settings.MapTileUrl;

    public override string PageName => IsMap ? "map" : "cinemas";

    public override string? Section => "cinema";

    protected override string CanonicalPath => Address(new CinemaListQuery(Page: Query.Page));

    /// <summary>The filters asked for.</summary>
    public CinemaListQuery Query { get; private set; } = new();

    /// <summary>The cinemas of the page.</summary>
    public CinemaSearchInfo Result { get; private set; } = new(0, 0, []);

    /// <summary>True when the list is the area of the visitor, not a place or a part of the map.</summary>
    public bool ShowsArea { get; private set; }

    /// <summary>How far the list looks, or null when it has no limit of distance.</summary>
    public int? Radius => ShowsArea ? Area.LimitKm : null;

    /// <summary>The path of the place, or of the whole list.</summary>
    public string PlacePath { get; private set; } = ListPath;

    /// <summary>The title of the page.</summary>
    public string Heading { get; private set; } = string.Empty;

    /// <summary>Where the page is: Italy, the region, the province, the city. The last one is the current page.</summary>
    public IReadOnlyList<PlaceLink> Crumbs { get; private set; } = [];

    /// <summary>The region whose provinces are listed, or null.</summary>
    public PlaceLink? OpenRegion { get; private set; }

    /// <summary>The provinces of <see cref="OpenRegion"/>.</summary>
    public IReadOnlyList<PlaceLink> Provinces { get; private set; } = [];

    /// <summary>The other regions that have cinemas.</summary>
    public IReadOnlyList<PlaceLink> OtherRegions { get; private set; } = [];

    /// <summary>The address of the list of every cinema, wherever the visitor is.</summary>
    public string EverywhereUrl => ReferencePoint is null ? ListPath : $"{ListPath}?raggio=tutti";

    /// <summary>The orders offered: by distance only when the distances are known.</summary>
    public IReadOnlyList<string> Sorts => ReferencePoint is null
        ? [CinemaListQuery.ByName, CinemaListQuery.ByFilms]
        : [CinemaListQuery.ByDistance, CinemaListQuery.ByName, CinemaListQuery.ByFilms];

    /// <summary>The order in use.</summary>
    public string Sort => Query.Sort is string asked && Sorts.Contains(asked) ? asked : Sorts[0];

    /// <summary>How many pages the list has.</summary>
    public int PageCount => Math.Max(1, (Result.Total + PageSize - 1) / PageSize);

    public async Task<IActionResult> OnGetAsync(
        string? regione,
        string? provincia,
        string? citta,
        string? q,
        string[]? catena,
        string? oggi,
        string? ordina,
        string? raggio,
        string? pagina,
        string? area,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(q))
        {
            // This page had its own search: an old address goes to the search of the site, which finds the same cinemas.
            return Redirect($"/cerca?q={Uri.EscapeDataString(q.Trim())}");
        }

        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Query = CinemaListQuery.Read(catena, oggi, ordina, raggio, IsMap ? null : pagina, IsMap ? area : null);
        CinemaInfo? place = null;
        if (regione is not null)
        {
            // A place exists when a cinema is there; its names come from that cinema.
            place = Cinemas.FirstOrDefault(c => c.RegionSlug == regione
                && (provincia is null || c.ProvinceSlug == provincia)
                && (citta is null || c.CitySlug == citta));
            if (place is null)
            {
                return NotFound();
            }
        }

        DescribePlace(place, hasProvince: provincia is not null, hasCity: citta is not null);
        Title = PageTitle(IsMap ? T["page.map"] : Heading);
        if (IsMap && Query.Area is null && Cinemas.FirstOrDefault(c => c.Slug == Wanted) is CinemaInfo wanted)
        {
            // "On the map" of a cinema: its surroundings, wherever the visitor is.
            Query = Query with { Area = MapArea.Around(wanted.Latitude, wanted.Longitude) };
        }

        // A place and a part of the map have their own limits.
        ShowsArea = place is null && Query is { Area: null, Everywhere: false };

        RomeNow now = RomeClock.Now(clock);
        try
        {
            Result = await Catalog.SearchCinemasAsync(
                new CinemaSearchRequest
                {
                    From = ReferencePoint,
                    RadiusKm = Radius,
                    Bounds = Query.Area?.ToString(),
                    Region = regione ?? (ShowsArea && Area.IsWholeRegion ? Area.RegionSlug : null),
                    Province = provincia,
                    City = citta,
                    Chains = [.. (Query.Chains ?? []).Select(ApiChain)],
                    OpenOnly = Query.OpenToday,
                    Date = now.Date,
                    After = TimeOnly.MinValue.AddMinutes(now.Minutes),
                    Sort = Sort switch
                    {
                        CinemaListQuery.ByName => "name",
                        CinemaListQuery.ByFilms => "films",
                        _ => "distance",
                    },
                    Page = Query.Page,
                    PageSize = IsMap ? MapPageSize : PageSize,
                },
                cancellationToken);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return !IsMap && Query.Page > PageCount ? NotFound() : Page();
    }

    /// <summary>The address of this view with the given query, in the same place.</summary>
    public string Address(CinemaListQuery query) => Address(query, IsMap);

    /// <summary>The address of the list or of the map with the given query, in the same place.</summary>
    public string Address(CinemaListQuery query, bool map) => Address(PlacePath, query, map);

    private static string Address(string path, CinemaListQuery query, bool map)
    {
        IEnumerable<(string Name, string Value)> fields = (map ? query : query with { Area = null }).Fields();
        if (map)
        {
            fields = fields.Append(("vista", MapView));
        }

        string text = string.Join('&', fields.Select(f => $"{f.Name}={Uri.EscapeDataString(f.Value)}"));
        return text.Length > 0 ? $"{path}?{text}" : path;
    }

    /// <summary>How many cinemas of the place the chain has, whatever the filters.</summary>
    public int ChainCount(string chain) => Result.Chains?.FirstOrDefault(c => c.Chain == ApiChain(chain))?.Count ?? 0;

    private static string ApiChain(string chain) => chain == CinemaListQuery.Independents ? "independent" : chain;

    // The fields of the address that are not in the panel of the filters. A new choice starts from page 1.
    private IEnumerable<(string Name, string Value)> KeptFields(IEnumerable<FilterGroup> groups)
    {
        IEnumerable<(string Name, string Value)> fields = (Query with { Page = 1 }).Fields().Where(f => groups.All(g => g.Field != f.Name));
        return IsMap ? fields.Append(("vista", MapView)) : fields;
    }

    /// <summary>
    /// The filters of the map and, on phones, of the list: the chains, "with showings today" and, for the list, the order.
    /// </summary>
    public FiltersView Filters
    {
        get
        {
            CinemaListQuery first = Query with { Page = 1 };
            List<ActiveFilter> active = [.. (Query.Chains ?? []).Select(c => new ActiveFilter(ChainName(c), Address(Query.Toggle(c))))];

            if (Query.OpenToday)
            {
                active.Add(new(T["cinemas.openToday"], Address(first with { OpenToday = false })));
            }

            List<FilterGroup> groups =
            [
                new("catena", T["cinemas.filterChain"],
                    [.. CinemaListQuery.KnownChains.Select(c => new FilterChoice(c, ChainName(c), Query.HasChain(c), Count: ChainCount(c)))], Multiple: true, Rows: true),
                new("oggi", T["cinemas.filterOpen"], [new("1", T["cinemas.openToday"], Query.OpenToday)], Multiple: true, Rows: true),
            ];
            if (!IsMap)
            {
                // The first order is the default one, so it needs no value.
                groups.Add(new("ordina", T["film.filterSort"], [.. Sorts.Select((s, i) => new FilterChoice(i == 0 ? string.Empty : s, SortName(s), Sort == s))]));
            }

            return new FiltersView(
                new FilterBar(
                    PlacePath,
                    [.. KeptFields(groups)],
                    groups,
                    active,
                    T.Format("filters.showCinemas", ("count", Result.Total)),
                    Address(first with { Chains = null, OpenToday = false, Sort = null })),
                T);
        }
    }

    /// <summary>The address of this view without the filters. The order, the area of the map and "Tutta Italia" stay.</summary>
    public string ResetUrl => Address(Query with { Chains = null, OpenToday = false, Page = 1 });

    /// <summary>The same view and filters in the area of the visitor, which is what a new area changes.</summary>
    public override string AreaReturnUrl => Address(ListPath, Query with { Everywhere = false, Page = 1, Area = null }, IsMap);

    /// <summary>The directions to a cinema, in the maps application of the visitor.</summary>
    public static string DirectionsUrl(CinemaInfo cinema)
    {
        ArgumentNullException.ThrowIfNull(cinema);
        return string.Create(CultureInfo.InvariantCulture, $"https://www.google.com/maps/dir/?api=1&destination={cinema.Latitude},{cinema.Longitude}");
    }

    /// <summary>
    /// "4 cinema in quest’area", "4 cinema entro 30 km da Perugia", "26 cinema in tutta l’Umbria, distanze da Perugia"
    /// or "4 cinema".
    /// </summary>
    public string Summary
    {
        get
        {
            if (Query.Area is not null)
            {
                return T.Format("map.countInArea", ("count", Result.Total));
            }

            return Radius is int km
                ? T.Format("cinemas.countWithin", ("count", Result.Total), ("km", km), ("city", City))
                : ShowsArea && City.Length > 0
                    ? T.Format("cinemas.countRegion", ("count", Result.Total), ("city", City))
                    : T.Format("cinemas.count", ("count", Result.Total));
        }
    }

    /// <summary>What the cinema shows today, in one line.</summary>
    public string TodayText(CinemaMatchInfo match) => match switch
    {
        { FilmCount: 0, Cinema.ShowtimesElsewhere: not null } => T["cinemas.showtimesOnSite"],
        { FilmCount: 0 } => T["cinemas.todayNone"],
        { NextTime: string time } => T.Format("cinemas.todayNext", ("count", match.FilmCount), ("time", time)),
        _ => T.Format("cinemas.todayOver", ("count", match.FilmCount)),
    };

    /// <summary>The name of a chain, or "independent".</summary>
    public string ChainName(string? chain) => chain switch
    {
        "uci" => T["cinemas.chainUci"],
        "the-space" => T["cinemas.chainTheSpace"],
        CinemaListQuery.Independents => T["cinemas.independents"],
        _ => T["cinemas.independent"],
    };

    /// <summary>The name of an order.</summary>
    public string SortName(string sort) => sort switch
    {
        CinemaListQuery.ByDistance => T["cinemas.sortDistance"],
        CinemaListQuery.ByFilms => T["cinemas.sortFilms"],
        _ => T["sort.name"],
    };

    private void DescribePlace(CinemaInfo? place, bool hasProvince, bool hasCity)
    {
        // Without a place in the address, the chosen city says which region to open.
        CinemaInfo? near = place ?? (City.Length == 0 ? null : Cinemas.FirstOrDefault(c => string.Equals(c.City, City, StringComparison.Ordinal)));
        List<PlaceLink> crumbs = [new(T["cinemas.italy"], EverywhereUrl, Cinemas.Count, false)];

        if (place is not null)
        {
            string regionUrl = $"{ListPath}/{place.RegionSlug}";
            string provinceUrl = $"{regionUrl}/{place.ProvinceSlug}";
            PlacePath = hasCity ? $"{provinceUrl}/{place.CitySlug}" : hasProvince ? provinceUrl : regionUrl;
            crumbs.Add(new(place.Region!, regionUrl, 0, !hasProvince));
            if (hasProvince)
            {
                crumbs.Add(new(T.Format("cinemas.province", ("name", place.Province!)), provinceUrl, 0, !hasCity));
            }

            if (hasCity)
            {
                crumbs.Add(new(place.City, PlacePath, 0, true));
            }

            Heading = hasCity ? T.Format("cinemas.titleCity", ("name", place.City))
                : hasProvince ? T.Format("cinemas.titleProvince", ("name", place.Province!))
                : T.Format("cinemas.titleRegion", ("name", place.Region!));
        }
        else if (Query.Everywhere || ReferencePoint is null)
        {
            crumbs[0] = crumbs[0] with { Current = true };
            Heading = T["cinemas.titleAll"];
        }
        else
        {
            bool region = Area.IsWholeRegion && near?.RegionSlug is not null;
            if (near?.RegionSlug is not null)
            {
                crumbs.Add(new(near.Region!, $"{ListPath}/{near.RegionSlug}", 0, region));
            }

            if (!region)
            {
                crumbs.Add(new(City, ListPath, 0, true));
            }

            Heading = region ? T.Format("cinemas.titleRegion", ("name", near!.Region!)) : T.Format("cinemas.titleNear", ("name", City));
        }

        Crumbs = crumbs;
        DescribeRegions(near, place, hasProvince, hasCity);
    }

    private void DescribeRegions(CinemaInfo? near, CinemaInfo? place, bool hasProvince, bool hasCity)
    {
        StringComparer byName = StringComparer.Create(Culture, ignoreCase: false);
        List<PlaceLink> regions = [.. Cinemas
            .Where(c => c.Region is not null && c.RegionSlug is not null)
            .GroupBy(c => c.RegionSlug!)
            .Select(g => new PlaceLink(g.First().Region!, $"{ListPath}/{g.Key}", g.Count(), place is not null && !hasProvince && g.Key == place.RegionSlug))
            .OrderBy(r => r.Name, byName)];
        string? open = near?.RegionSlug is string slug ? $"{ListPath}/{slug}" : regions.Count == 1 ? regions[0].Url : null;
        OpenRegion = regions.FirstOrDefault(r => r.Url == open);
        OtherRegions = [.. regions.Where(r => r != OpenRegion)];
        Provinces = OpenRegion is null ? [] : [.. Cinemas
            .Where(c => $"{ListPath}/{c.RegionSlug}" == OpenRegion.Url && c.Province is not null && c.ProvinceSlug is not null)
            .GroupBy(c => c.ProvinceSlug!)
            .Select(g => new PlaceLink(
                T.Format("cinemas.province", ("name", g.First().Province!)),
                $"{OpenRegion.Url}/{g.Key}",
                g.Count(),
                hasProvince && !hasCity && g.Key == place!.ProvinceSlug))
            .OrderBy(p => p.Name, byName)];
    }
}
