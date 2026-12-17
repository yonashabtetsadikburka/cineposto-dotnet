using CinePosto.Web.Filters;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>What Pages/Shared/_Filters.cshtml draws: the filters of a page, with the texts of its language.</summary>
public sealed record FiltersView(FilterBar Bar, Translator T);
