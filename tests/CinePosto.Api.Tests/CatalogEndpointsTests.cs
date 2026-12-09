using CinePosto.Api;
using CinePosto.Api.Endpoints;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CinePosto.Api.Tests;

public sealed class CatalogEndpointsTests
{
    private const string Token = "0123456789abcdef";

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("2026-09-22", true, "2026-09-22")]
    [InlineData("22/09/2026", false, null)]
    [InlineData("2026-13-40", false, null)]
    [InlineData("tomorrow", false, null)]
    public void TryParseDate_AcceptsOnlyIsoDates(string? value, bool expectedValid, string? expectedDate)
    {
        bool valid = CatalogEndpoints.TryParseDate(value, out DateOnly? date);

        Assert.Equal(expectedValid, valid);
        Assert.Equal(expectedDate, date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task GetFilmsAsync_WithAnInvalidDate_Returns400WithACodeOnly()
    {
        IResult result = await CatalogEndpoints.GetFilmsAsync(new FakeReader(), "not-a-date", CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
        ErrorBody body = Assert.IsType<ErrorBody>(((JsonHttpResult<ErrorBody>)result).Value);
        Assert.Equal("invalid_date", body.Code);
    }

    [Fact]
    public async Task GetShowingsAsync_WithAnInvalidDate_Returns400()
    {
        IResult result = await CatalogEndpoints.GetShowingsAsync(new FakeReader(), "x", null, null, CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
    }

    private static readonly Cinema Perugia = new() { Slug = "uci-perugia", Name = "UCI Cinemas Perugia", City = "Perugia", Address = "Viale Centova", Latitude = 43.0963682, Longitude = 12.3553159, Chain = CinemaChains.Uci };

    private static readonly Cinema Terni = new() { Slug = "the-space-terni", Name = "The Space Cinema Terni", City = "Terni", Address = "Viale Bramante", Latitude = 42.57265, Longitude = 12.63553, Chain = CinemaChains.TheSpace, ShowingsUpdatedAt = new DateTimeOffset(2026, 9, 22, 1, 0, 0, TimeSpan.Zero) };

    [Fact]
    public async Task GetCinemasAsync_WithoutAPosition_KeepsTheOrderAndGivesNoDistance()
    {
        IResult result = await CatalogEndpoints.GetCinemasAsync(new FakeReader { Cinemas = [Terni, Perugia] }, null, null, CancellationToken.None);

        List<CinemaDto> cinemas = [.. ((Ok<IEnumerable<CinemaDto>>)result).Value!];
        Assert.Equal(["the-space-terni", "uci-perugia"], cinemas.Select(c => c.Slug));
        Assert.All(cinemas, c => Assert.Null(c.DistanceKm));
        Assert.Equal(CinemaChains.TheSpace, cinemas[0].Chain);
        Assert.Equal(new DateTimeOffset(2026, 9, 22, 1, 0, 0, TimeSpan.Zero), cinemas[0].ShowingsUpdatedAt);
    }

    [Fact]
    public async Task GetCinemasAsync_WithAPosition_SortsByDistance()
    {
        // A point in Terni: The Space Terni is nearer than UCI Perugia, about 62 km away.
        IResult result = await CatalogEndpoints.GetCinemasAsync(new FakeReader { Cinemas = [Perugia, Terni] }, "42.56", "12.64", CancellationToken.None);

        List<CinemaDto> cinemas = [.. ((Ok<IOrderedEnumerable<CinemaDto>>)result).Value!];
        Assert.Equal(["the-space-terni", "uci-perugia"], cinemas.Select(c => c.Slug));
        Assert.InRange(cinemas[0].DistanceKm!.Value, 0, 2);
        Assert.InRange(cinemas[1].DistanceKm!.Value, 60, 65);
        Assert.Equal(Math.Round(cinemas[1].DistanceKm!.Value, 1), cinemas[1].DistanceKm);
    }

    [Theory]
    [InlineData("43.1", null)]
    [InlineData(null, "12.4")]
    [InlineData("43,1", "12,4")]
    [InlineData("91", "12.4")]
    [InlineData("NaN", "12.4")]
    [InlineData("1e2", "12.4")]
    public async Task GetCinemasAsync_WithAnInvalidPosition_Returns400(string? lat, string? lon)
    {
        IResult result = await CatalogEndpoints.GetCinemasAsync(new FakeReader(), lat, lon, CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
        Assert.Equal("invalid_position", Assert.IsType<ErrorBody>(((JsonHttpResult<ErrorBody>)result).Value).Code);
    }

    [Fact]
    public async Task GetCalendarAsync_SendsEachDayWithItsCinemas()
    {
        FakeReader reader = new() { Calendar = [new CalendarDay(new DateOnly(2026, 9, 22), ["clarici-foligno", "uci-perugia"])] };

        IResult result = await CatalogEndpoints.GetCalendarAsync(reader, CancellationToken.None);

        CalendarDayDto day = Assert.Single(((Ok<IEnumerable<CalendarDayDto>>)result).Value!);
        Assert.Equal("2026-09-22", day.Date);
        Assert.Equal(["clarici-foligno", "uci-perugia"], day.Cinemas);
    }

    [Fact]
    public async Task GetShowingsAsync_SendsTheLanguageFormatAndRoomReadFromTheSource()
    {
        FakeReader reader = new()
        {
            Showings =
            [
                new Showing
                {
                    FilmId = 1,
                    CinemaSlug = "the-space-terni",
                    Date = new DateOnly(2026, 9, 22),
                    Times = [new TimeOnly(21, 0)],
                    Screen = "Sala 4",
                    Language = "LINGUA ORIGINALE",
                    SessionAttributes = ["LINGUA ORIGINALE", "3D"],
                },
            ],
        };

        IResult result = await CatalogEndpoints.GetShowingsAsync(reader, null, null, null, CancellationToken.None);

        ShowingDto dto = Assert.Single(((Ok<IEnumerable<ShowingDto>>)result).Value!);
        Assert.Equal(("VO", "3D", "Sala 4"), (dto.LanguageCode, dto.Format, dto.Room));
        Assert.Equal("LINGUA ORIGINALE", dto.Language);
    }

    [Fact]
    public async Task GetShowingsAsync_FormatsTimesAndDatesForTheClient()
    {
        FakeReader reader = new()
        {
            Showings =
            [
                new Showing
                {
                    FilmId = 7,
                    CinemaSlug = "clarici-foligno",
                    Date = new DateOnly(2026, 9, 22),
                    Times = [new TimeOnly(18, 30), new TimeOnly(20, 0)],
                    Language = "ITA",
                },
            ],
        };

        IResult result = await CatalogEndpoints.GetShowingsAsync(reader, null, null, null, CancellationToken.None);

        Assert.Equal(StatusCodes.Status200OK, StatusOf(result));
        ShowingDto dto = Assert.Single(((Ok<IEnumerable<ShowingDto>>)result).Value!);
        Assert.Equal("2026-09-22", dto.Date);
        Assert.Equal(["18:30", "20:00"], dto.Times);
        Assert.Equal(7, dto.FilmId);
    }

    [Fact]
    public async Task GetFilmsAsync_SendsTheSlugOfEachFilm()
    {
        FakeReader reader = new() { Films = [new Film { Id = 3, Slug = "nebbia-sul-lago", Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago" }] };

        IResult result = await CatalogEndpoints.GetFilmsAsync(reader, null, CancellationToken.None);

        FilmDto dto = Assert.Single(((Ok<IEnumerable<FilmDto>>)result).Value!);
        Assert.Equal("nebbia-sul-lago", dto.Slug);
    }

    [Fact]
    public async Task GetFilmAsync_ReturnsTheFilmWithThatSlug()
    {
        FakeReader reader = new() { Films = [new Film { Id = 3, Slug = "nebbia-sul-lago", Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago" }] };

        IResult result = await CatalogEndpoints.GetFilmAsync(reader, "nebbia-sul-lago", CancellationToken.None);

        FilmDto dto = Assert.IsType<FilmDto>(((Ok<FilmDto>)result).Value);
        Assert.Equal(3, dto.Id);
        Assert.Equal("Nebbia sul Lago", dto.Title);
    }

    [Fact]
    public async Task GetFilmAsync_UnknownSlug_Returns404WithACodeOnly()
    {
        IResult result = await CatalogEndpoints.GetFilmAsync(new FakeReader(), "nessuno", CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, StatusOf(result));
        Assert.Equal("film_not_found", Assert.IsType<ErrorBody>(((JsonHttpResult<ErrorBody>)result).Value).Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-token-wrong-token")]
    public async Task GetDatasetInfoAsync_WithoutTheRightToken_Returns401(string? header)
    {
        DefaultHttpContext context = new();
        if (header is not null)
        {
            context.Request.Headers[AdminOptions.HeaderName] = header;
        }

        IResult result = await CatalogEndpoints.GetDatasetInfoAsync(new FakeReader(), new AdminOptions(Token), context.Request, CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(result));
    }

    [Fact]
    public async Task GetDatasetInfoAsync_WithTheRightToken_ReturnsTheCounts()
    {
        DefaultHttpContext context = new();
        context.Request.Headers[AdminOptions.HeaderName] = Token;
        FakeReader reader = new() { Info = new DatasetInfo { Cinemas = 1, Films = 2, Showings = 3 } };

        IResult result = await CatalogEndpoints.GetDatasetInfoAsync(reader, new AdminOptions(Token), context.Request, CancellationToken.None);

        DatasetInfoDto dto = Assert.IsType<DatasetInfoDto>(((Ok<DatasetInfoDto>)result).Value);
        Assert.Equal(new DatasetInfoDto(1, 2, 3), dto);
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? StatusCodes.Status200OK;

    private sealed class FakeReader : IShowtimeReader
    {
        public IReadOnlyList<Showing> Showings { get; init; } = [];

        public DatasetInfo Info { get; init; } = new() { Cinemas = 0, Films = 0, Showings = 0 };

        public IReadOnlyList<Cinema> Cinemas { get; init; } = [];

        public IReadOnlyList<CalendarDay> Calendar { get; init; } = [];

        public Task<IReadOnlyList<Cinema>> GetCinemasAsync(CancellationToken cancellationToken) => Task.FromResult(Cinemas);

        public Task<IReadOnlyList<CalendarDay>> GetCalendarAsync(CancellationToken cancellationToken) => Task.FromResult(Calendar);

        public IReadOnlyList<Film> Films { get; init; } = [];

        public Task<IReadOnlyList<Film>> GetFilmsAsync(DateOnly? date, CancellationToken cancellationToken) => Task.FromResult(Films);

        public Task<Film?> GetFilmBySlugAsync(string slug, CancellationToken cancellationToken)
            => Task.FromResult(Films.FirstOrDefault(f => f.Slug == slug));

        public Task<IReadOnlyList<Showing>> GetShowingsAsync(DateOnly? date, string? cinemaSlug, int? filmId, CancellationToken cancellationToken)
            => Task.FromResult(Showings);

        public Task<DatasetInfo> GetDatasetInfoAsync(CancellationToken cancellationToken) => Task.FromResult(Info);
    }
}
