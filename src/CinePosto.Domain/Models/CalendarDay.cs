namespace CinePosto.Domain.Models;

/// <summary>A day that has showings with at least one start time, and the cinemas that have them.</summary>
public sealed record CalendarDay(DateOnly Date, IReadOnlyList<string> CinemaSlugs);
