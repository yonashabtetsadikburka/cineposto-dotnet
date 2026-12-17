namespace CinePosto.Web.Pages;

/// <summary>The model of the partial <c>_AreaButton</c>: the radius it chooses, its words, and the page to come back to.</summary>
public sealed record AreaButton(string Radius, string Text, string ReturnUrl);
