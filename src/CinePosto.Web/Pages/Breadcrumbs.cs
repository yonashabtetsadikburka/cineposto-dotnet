namespace CinePosto.Web.Pages;

/// <summary>A step of the breadcrumbs. The current page has no address.</summary>
public sealed record Crumb(string Name, string? Url = null);

/// <summary>What Pages/Shared/_Breadcrumbs.cshtml draws: where the page is, from the widest step to the page itself.</summary>
/// <param name="Label">The name of the navigation, for screen readers.</param>
/// <param name="Steps">The steps. The last one is the current page.</param>
public sealed record Breadcrumbs(string Label, IReadOnlyList<Crumb> Steps);
