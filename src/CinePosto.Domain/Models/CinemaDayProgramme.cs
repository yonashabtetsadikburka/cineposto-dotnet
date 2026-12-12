namespace CinePosto.Domain.Models;

/// <summary>What a cinema shows on one day, in short: how many films, and every start time in order, once each.</summary>
public sealed record CinemaDayProgramme(string CinemaSlug, int FilmCount, IReadOnlyList<TimeOnly> Times);
