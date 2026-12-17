namespace CinePosto.Web.Filters;

/// <summary>One choice of a group.</summary>
/// <param name="Value">What the address carries; empty for the choice that filters nothing (or the default order).</param>
/// <param name="Name">The text of the choice.</param>
/// <param name="Selected">True when it is chosen now.</param>
/// <param name="Detail">A second line, such as where a cinema is.</param>
/// <param name="Count">How many results it has on its own. Only for the groups drawn as rows.</param>
public sealed record FilterChoice(string Value, string Name, bool Selected, string? Detail = null, int? Count = null);

/// <summary>Choices under a title of their own inside a list, such as the cinemas of a chain.</summary>
public sealed record FilterSection(string Title, IReadOnlyList<FilterChoice> Choices);

/// <summary>
/// A group of the panel. With <see cref="Multiple"/> the choices are check boxes and the address carries one value for
/// each; else they are radio buttons, one of which has an empty value. A group with <see cref="Sections"/> is a long
/// list that can be searched instead of a row of chips. With <see cref="Rows"/> each choice has its own line, with its
/// count.
/// </summary>
public sealed record FilterGroup(
    string Field,
    string Title,
    IReadOnlyList<FilterChoice> Choices,
    bool Multiple = false,
    IReadOnlyList<FilterSection>? Sections = null,
    bool Rows = false);

/// <summary>A filter that is on, and the address of the page without it.</summary>
public sealed record ActiveFilter(string Name, string RemoveUrl);

/// <summary>
/// The filters of a page: the button with the number of those that are on, a chip for each, and the panel
/// (Pages/Shared/_Filters.cshtml). The panel is a form sent with GET, so every choice has an address that can be shared
/// and works without scripts; /js/filters.js keeps the count of the last button right while the visitor chooses.
/// </summary>
/// <param name="Action">Where the form goes.</param>
/// <param name="Kept">The fields of the address that are not in the panel, such as the day.</param>
/// <param name="Groups">What the panel offers. Without groups there is no button.</param>
/// <param name="Active">The filters that are on. The order is not one.</param>
/// <param name="ApplyText">"Mostra 12 film": what the choices of the address find.</param>
/// <param name="ResetUrl">The page without filters and in the default order.</param>
public sealed record FilterBar(
    string Action,
    IReadOnlyList<(string Name, string Value)> Kept,
    IReadOnlyList<FilterGroup> Groups,
    IReadOnlyList<ActiveFilter> Active,
    string ApplyText,
    string ResetUrl);
