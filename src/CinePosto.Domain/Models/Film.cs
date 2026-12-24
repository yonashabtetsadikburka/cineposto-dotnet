namespace CinePosto.Domain.Models;

/// <summary>A film stored in the catalog and shown by one or more cinemas.</summary>
public sealed record Film
{
    /// <summary>Stable identifier of the film in the catalog.</summary>
    public required int Id { get; init; }

    /// <summary>
    /// Name of the film in web addresses, unique across the catalog. It is set when the film is first stored and never
    /// changes afterwards, also when the title does, so that a shared link keeps working.
    /// </summary>
    public string Slug { get; init; } = string.Empty;

    /// <summary>Title as displayed by the source.</summary>
    public required string Title { get; init; }

    /// <summary>Normalized title used for matching across sources.</summary>
    public required string TitleNormalized { get; init; }

    /// <summary>Original-language title, when available.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>Poster image URL, when available.</summary>
    public string? Poster { get; init; }

    /// <summary>Backdrop image URL, when available.</summary>
    public string? Backdrop { get; init; }

    /// <summary>The key of the kept copy of <see cref="Poster"/> (<see cref="Images.ImageFile"/>), once it is downloaded.</summary>
    public string? PosterImage { get; init; }

    /// <summary>The key of the kept copy of <see cref="Backdrop"/>, once it is downloaded.</summary>
    public string? BackdropImage { get; init; }

    /// <summary>Synopsis, when available.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// The synopsis of the film in a catalogue (TMDB, in Italian), kept apart from <see cref="Description"/>, the synopsis
    /// of the cinemas, which it never replaces (NFR-13). It is shown, with its source, only when no cinema describes the film.
    /// </summary>
    public string? CatalogueDescription { get; init; }

    /// <summary>Director name, when available.</summary>
    public string? Director { get; init; }

    /// <summary>Runtime in minutes, when available.</summary>
    public int? DurationMinutes { get; init; }

    /// <summary>Genres, when available.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>The YouTube video id of the trailer (<see cref="Text.TrailerKey"/>), when a catalogue has confirmed one.</summary>
    public string? TrailerKey { get; init; }

    /// <summary>The language of the trailer, <c>it</c> or <c>en</c>, with <see cref="TrailerKey"/>.</summary>
    public string? TrailerLanguage { get; init; }
}
