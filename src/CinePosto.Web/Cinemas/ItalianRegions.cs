using System.Collections.Frozen;

namespace CinePosto.Web.Cinemas;

/// <summary>
/// Accepts the slug of an Italian region as a part of an address. It tells <c>/cinema/umbria</c> (the cinemas of a
/// region) from <c>/cinema/uci-perugia</c> (one cinema).
/// </summary>
public sealed class ItalianRegions : IRouteConstraint
{
    /// <summary>The name of the constraint in the routes.</summary>
    public const string ConstraintName = "regione";

    /// <summary>The slugs of the twenty regions, as the Api writes them.</summary>
    public static readonly FrozenSet<string> Slugs = FrozenSet.ToFrozenSet(
    [
        "abruzzo", "basilicata", "calabria", "campania", "emilia-romagna", "friuli-venezia-giulia", "lazio", "liguria",
        "lombardia", "marche", "molise", "piemonte", "puglia", "sardegna", "sicilia", "toscana", "trentino-alto-adige",
        "umbria", "valle-d-aosta", "veneto",
    ], StringComparer.Ordinal);

    /// <inheritdoc />
    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection) =>
        values.TryGetValue(routeKey, out object? value) && value is string slug && Slugs.Contains(slug);
}
