using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CinePosto.Domain.Cinemas;
using CinePosto.Domain.Geo;
using CinePosto.Domain.Models;

namespace CinePosto.Api.Endpoints;

/// <summary>
/// The query of <c>/api/v1/cinemas/search</c>, as text, so that a wrong value gives our own error code. Everything is
/// optional.
/// </summary>
internal sealed record CinemaSearchParameters
{
    /// <summary>Largest page. It holds every cinema that a map of Italy can show at once.</summary>
    public const int MaxPageSize = 1000;

    /// <summary>Longest text that is looked for; the rest is ignored.</summary>
    public const int MaxTextLength = 100;

    /// <summary>Words of the name, the city or the province.</summary>
    public string? Q { get; init; }

    /// <summary>Latitude of the point distances are measured from; with <see cref="Lon"/>.</summary>
    public string? Lat { get; init; }

    /// <summary>Longitude of the point distances are measured from; with <see cref="Lat"/>.</summary>
    public string? Lon { get; init; }

    /// <summary>Largest distance from that point, in kilometres.</summary>
    public string? Radius { get; init; }

    /// <summary>An area of the map: <c>west,south,east,north</c>.</summary>
    public string? Bbox { get; init; }

    /// <summary>Slug of a region.</summary>
    public string? Region { get; init; }

    /// <summary>Slug of a province.</summary>
    public string? Province { get; init; }

    /// <summary>Slug of a city.</summary>
    public string? City { get; init; }

    /// <summary><c>uci</c>, <c>the-space</c> or <c>independent</c>; more than one with commas between them.</summary>
    public string? Chain { get; init; }

    /// <summary>The day of the film counts and of the next start times (<c>yyyy-MM-dd</c>); without it there are none.</summary>
    public string? Date { get; init; }

    /// <summary>The time from which a start time counts as the next one (<c>HH:mm</c>).</summary>
    public string? After { get; init; }

    /// <summary><c>true</c>: only the cinemas that show something on <see cref="Date"/>.</summary>
    public string? Open { get; init; }

    /// <summary><c>distance</c> (default), <c>name</c> or <c>films</c>.</summary>
    public string? Sort { get; init; }

    /// <summary>Page number, from 1.</summary>
    public string? Page { get; init; }

    /// <summary>Cinemas of a page, from 1 to <see cref="MaxPageSize"/>.</summary>
    public string? PageSize { get; init; }

    /// <summary>Reads the values. False, with the code of the first wrong one, when a value cannot be read.</summary>
    public bool TryRead(out CinemaSearchQuery query, out DateOnly? date, out TimeOnly? after, [NotNullWhen(false)] out string? error)
    {
        query = new CinemaSearchQuery();
        after = null;

        if (!CatalogEndpoints.TryParseDate(Date, out date))
        {
            error = "invalid_date";
            return false;
        }

        if (!string.IsNullOrEmpty(After))
        {
            if (!TimeOnly.TryParseExact(After, ShowingDto.TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time))
            {
                error = "invalid_time";
                return false;
            }

            after = time;
        }

        if (!CatalogEndpoints.TryParsePosition(Lat, Lon, out (double Latitude, double Longitude)? from))
        {
            error = "invalid_position";
            return false;
        }

        double? radius = null;
        if (!string.IsNullOrEmpty(Radius))
        {
            if (!TryNumber(Radius, out double km) || km <= 0)
            {
                error = "invalid_radius";
                return false;
            }

            radius = km;
        }

        if (!TryReadBounds(Bbox, out GeoBounds? bounds))
        {
            error = "invalid_bbox";
            return false;
        }

        string[] chains = string.IsNullOrEmpty(Chain) ? [] : Chain.Split(',');
        if (!chains.All(c => c is CinemaChains.Uci or CinemaChains.TheSpace or CinemaSearchQuery.Independent))
        {
            error = "invalid_chain";
            return false;
        }

        bool open = false;
        if (!string.IsNullOrEmpty(Open) && !bool.TryParse(Open, out open))
        {
            error = "invalid_open";
            return false;
        }

        CinemaSort? sort = Sort switch
        {
            null or "" or "distance" => CinemaSort.Default,
            "name" => CinemaSort.Name,
            "films" => CinemaSort.Films,
            _ => null,
        };
        if (sort is null)
        {
            error = "invalid_sort";
            return false;
        }

        if (!TryCount(Page, query.Page, int.MaxValue, out int page) || !TryCount(PageSize, query.PageSize, MaxPageSize, out int pageSize))
        {
            error = "invalid_page";
            return false;
        }

        query = new CinemaSearchQuery
        {
            Text = Q?.Length > MaxTextLength ? Q[..MaxTextLength] : Q,
            From = from,
            RadiusKm = radius,
            Bounds = bounds,
            Region = Region,
            Province = Province,
            City = City,
            Chains = chains,
            WithShowingsOnly = open,
            Sort = sort.Value,
            Page = page,
            PageSize = pageSize,
        };
        error = null;
        return true;
    }

    private static bool TryReadBounds(string? text, out GeoBounds? bounds)
    {
        bounds = null;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        string[] parts = text.Split(',');
        if (parts.Length != 4
            || !TryNumber(parts[0], out double west) || !TryNumber(parts[1], out double south)
            || !TryNumber(parts[2], out double east) || !TryNumber(parts[3], out double north))
        {
            return false;
        }

        GeoBounds read = new(west, south, east, north);
        bounds = read;
        return read.IsValid;
    }

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)
        && double.IsFinite(number);

    private static bool TryCount(string? text, int fallback, int max, out int count)
    {
        count = fallback;
        return string.IsNullOrEmpty(text)
            || (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count) && count >= 1 && count <= max);
    }
}
