namespace CinePosto.Domain.Models;

/// <summary>A cinema whose schedule can be scraped.</summary>
public sealed record Cinema
{
    /// <summary>Stable identifier used across connectors.</summary>
    public required string Slug { get; init; }

    /// <summary>Display name of the cinema.</summary>
    public required string Name { get; init; }

    /// <summary>City where the cinema is located.</summary>
    public required string City { get; init; }

    /// <summary>Street address of the cinema.</summary>
    public required string Address { get; init; }

    /// <summary>Region where the cinema is located.</summary>
    public string Region { get; init; } = "Umbria";

    /// <summary>Name of the province where the cinema is located ("Perugia"), when known.</summary>
    public string? Province { get; init; }

    /// <summary>Geographic latitude of the cinema.</summary>
    public required double Latitude { get; init; }

    /// <summary>Geographic longitude of the cinema.</summary>
    public required double Longitude { get; init; }

    /// <summary>Official website of the cinema, when known.</summary>
    public string? Website { get; init; }

    /// <summary>The chain the cinema belongs to (<see cref="CinemaChains"/>), or <see langword="null"/> for an independent one.</summary>
    public string? Chain { get; init; }

    /// <summary>
    /// When the showings of the cinema were last replaced by a successful scrape, or <see langword="null"/> when that never
    /// happened. Set by the store, not by the catalog.
    /// </summary>
    public DateTimeOffset? ShowingsUpdatedAt { get; init; }
}
