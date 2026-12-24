namespace CinePosto.Domain.Models;

/// <summary>
/// The result of looking up the trailer of a film. <see cref="BackdropLookupStatus.Found"/> has a YouTube video id
/// (<see cref="Text.TrailerKey"/>) and its language; <see cref="BackdropLookupStatus.NotFound"/> means the catalogue
/// answered and has no trailer to show; the other two are failures, as for a backdrop. <see cref="TmdbId"/> is the film
/// the catalogue found, with or without a trailer: two films with one id and one first part of the title are one film
/// (<see cref="Text.TitleMatcher.AreSameCatalogueFilm"/>). <see cref="Overview"/> is the synopsis of that film in the
/// catalogue, in Italian, when it has one: it is shown only for a film that no cinema describes.
/// </summary>
public sealed record TrailerLookup(BackdropLookupStatus Status, string? Key = null, string? Language = null, string? FailureType = null, int? TmdbId = null, string? Overview = null);
