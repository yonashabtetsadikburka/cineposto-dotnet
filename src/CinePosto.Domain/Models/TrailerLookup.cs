namespace CinePosto.Domain.Models;

/// <summary>
/// The result of looking up the trailer of a film. <see cref="BackdropLookupStatus.Found"/> has a YouTube video id
/// (<see cref="Text.TrailerKey"/>) and its language; <see cref="BackdropLookupStatus.NotFound"/> means the catalogue
/// answered and has no trailer to show; the other two are failures, as for a backdrop.
/// </summary>
public sealed record TrailerLookup(BackdropLookupStatus Status, string? Key = null, string? Language = null, string? FailureType = null);
