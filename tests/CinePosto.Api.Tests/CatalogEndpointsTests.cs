using CinePosto.Api;
using CinePosto.Api.Endpoints;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;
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
    public async Task SearchCinemasAsync_SendsOnePage_WithDistanceFilmsAndNextTime()
    {
        FakeReader reader = new()
        {
            Cinemas = [Terni with { Province = "Terni" }, Perugia with { Province = "Perugia" }],
            Programmes = [new CinemaDayProgramme("uci-perugia", 9, [new TimeOnly(14, 0), new TimeOnly(20, 30)])],
        };

        IResult result = await CatalogEndpoints.SearchCinemasAsync(
            reader,
            new CinemaSearchParameters { Lat = "43.11", Lon = "12.39", Radius = "30", Date = "2026-09-22", After = "14:37" },
            CancellationToken.None);

        CinemaSearchDto dto = ((Ok<CinemaSearchDto>)result).Value!;
        Assert.Equal((1, 1, 1, 24), (dto.Total, dto.OutsideRadius, dto.Page, dto.PageSize));
        CinemaMatchDto match = Assert.Single(dto.Items);
        Assert.Equal(("uci-perugia", 9, "20:30"), (match.Cinema.Slug, match.FilmCount, match.NextTime));
        Assert.Equal(("umbria", "perugia", "perugia"), (match.Cinema.RegionSlug, match.Cinema.ProvinceSlug, match.Cinema.CitySlug));
        Assert.Equal(Math.Round(match.Cinema.DistanceKm!.Value, 1), match.Cinema.DistanceKm);
        Assert.Equal(new DateOnly(2026, 9, 22), reader.ProgrammesDay);
    }

    [Fact]
    public async Task SearchCinemasAsync_WithoutADay_ReadsNoProgramme_AndAnAreaIsWestSouthEastNorth()
    {
        FakeReader reader = new() { Cinemas = [Terni, Perugia] };

        IResult result = await CatalogEndpoints.SearchCinemasAsync(reader, new CinemaSearchParameters { Bbox = "12.5,42.5,12.7,42.6", PageSize = "1000" }, CancellationToken.None);

        Assert.Equal("the-space-terni", Assert.Single(((Ok<CinemaSearchDto>)result).Value!.Items).Cinema.Slug);
        Assert.Null(reader.ProgrammesDay);
    }

    [Fact]
    public async Task SearchCinemasAsync_TakesMoreChains_AndCountsEachOfThem()
    {
        FakeReader reader = new() { Cinemas = [Terni, Perugia] };

        IResult result = await CatalogEndpoints.SearchCinemasAsync(reader, new CinemaSearchParameters { Chain = "uci,independent" }, CancellationToken.None);

        CinemaSearchDto dto = ((Ok<CinemaSearchDto>)result).Value!;
        Assert.Equal("uci-perugia", Assert.Single(dto.Items).Cinema.Slug);
        Assert.Equal([new("uci", 1), new("the-space", 1), new("independent", 0)], dto.Chains);
    }

    public static TheoryData<string, string> WrongValues() => new()
    {
        { "date=22/09/2026", "invalid_date" },
        { "after=25:00", "invalid_time" },
        { "lat=43", "invalid_position" },
        { "radius=0", "invalid_radius" },
        { "radius=molto", "invalid_radius" },
        { "bbox=12,42,13", "invalid_bbox" },
        { "bbox=13,42,12,43", "invalid_bbox" },
        { "chain=odeon", "invalid_chain" },
        { "chain=uci,", "invalid_chain" },
        { "chain=uci,odeon", "invalid_chain" },
        { "open=forse", "invalid_open" },
        { "sort=city", "invalid_sort" },
        { "page=0", "invalid_page" },
        { "page=-1", "invalid_page" },
        { "pageSize=1001", "invalid_page" },
    };

    [Theory]
    [MemberData(nameof(WrongValues))]
    public async Task SearchCinemasAsync_WithAWrongValue_Returns400WithItsCode(string field, string code)
    {
        string[] parts = field.Split('=');
        string? Value(string name) => parts[0] == name ? parts[1] : null;

        IResult result = await CatalogEndpoints.SearchCinemasAsync(
            new FakeReader(),
            new CinemaSearchParameters
            {
                Date = Value("date"),
                After = Value("after"),
                Lat = Value("lat"),
                Radius = Value("radius"),
                Bbox = Value("bbox"),
                Chain = Value("chain"),
                Open = Value("open"),
                Sort = Value("sort"),
                Page = Value("page"),
                PageSize = Value("pageSize"),
            },
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
        Assert.Equal(code, Assert.IsType<ErrorBody>(((JsonHttpResult<ErrorBody>)result).Value).Code);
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
    public async Task GetFilmAsync_SendsTheTrailer_AndNothingWithoutOne()
    {
        FakeReader reader = new()
        {
            Films =
            [
                new Film { Id = 3, Slug = "nebbia-sul-lago", Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago", TrailerKey = "dQw4w9WgXcQ", TrailerLanguage = "it" },
                new Film { Id = 4, Slug = "senza-trailer", Title = "Senza trailer", TitleNormalized = "Senza trailer" },
            ],
        };

        FilmDto with = (FilmDto)((Ok<FilmDto>)await CatalogEndpoints.GetFilmAsync(reader, "nebbia-sul-lago", CancellationToken.None)).Value!;
        FilmDto without = (FilmDto)((Ok<FilmDto>)await CatalogEndpoints.GetFilmAsync(reader, "senza-trailer", CancellationToken.None)).Value!;

        Assert.Equal(("dQw4w9WgXcQ", "it"), (with.TrailerKey, with.TrailerLanguage));
        Assert.Equal((null, null), (without.TrailerKey, without.TrailerLanguage));
    }

    [Fact]
    public async Task GetFilmAsync_SendsTheSynopsisOfTheCatalogue_ApartFromTheOneOfTheCinemas()
    {
        FakeReader reader = new()
        {
            Films =
            [
                new Film { Id = 3, Slug = "nebbia-sul-lago", Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago", Description = "Del cinema.", CatalogueDescription = "Del catalogo." },
            ],
        };

        FilmDto dto = (FilmDto)((Ok<FilmDto>)await CatalogEndpoints.GetFilmAsync(reader, "nebbia-sul-lago", CancellationToken.None)).Value!;

        Assert.Equal(("Del cinema.", "Del catalogo."), (dto.Description, dto.CatalogueDescription));
    }

    [Fact]
    public async Task AFilm_GivesTheKeysOfItsKeptImages_NeverTheAddressesTheyComeFrom()
    {
        string poster = new('a', 64);
        FakeReader reader = new()
        {
            Films =
            [
                new Film
                {
                    Id = 3, Slug = "nebbia-sul-lago", Title = "Nebbia sul Lago", TitleNormalized = "Nebbia sul Lago",
                    Poster = "https://www.cinema.example.test/nebbia.jpg", Backdrop = "https://image.tmdb.org/t/p/w1280/nebbia.jpg", PosterImage = poster,
                },
            ],
        };

        FilmDto dto = (FilmDto)((Ok<FilmDto>)await CatalogEndpoints.GetFilmAsync(reader, "nebbia-sul-lago", CancellationToken.None)).Value!;

        Assert.Equal((poster, null), (dto.PosterImage, dto.BackdropImage));
        string json = System.Text.Json.JsonSerializer.Serialize(dto, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.DoesNotContain("http", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetImageAsync_SendsTheKeptImage_ThatMayBeKept()
    {
        StoredImage image = new(new string('b', 64), "image/webp", [1, 2, 3]);
        DefaultHttpContext context = new();

        IResult result = await CatalogEndpoints.GetImageAsync(new FakeImages(image), context, image.Key, CancellationToken.None);

        FileContentHttpResult file = Assert.IsType<FileContentHttpResult>(result);
        Assert.Equal("image/webp", file.ContentType);
        Assert.Equal(image.Bytes, file.FileContents.ToArray());
        Assert.Equal("public, max-age=604800, immutable", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", context.Response.Headers.XContentTypeOptions.ToString());
    }

    [Theory]
    [InlineData("cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("..%2F..%2Fetc")]
    public async Task GetImageAsync_AnyOtherKey_IsNotFound(string key)
    {
        StoredImage image = new(new string('b', 64), "image/webp", [1, 2, 3]);

        IResult result = await CatalogEndpoints.GetImageAsync(new FakeImages(image), new DefaultHttpContext(), key, CancellationToken.None);

        Assert.IsType<NotFound>(result);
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

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token-wrong-token")]
    public async Task GetFailuresAsync_WithoutTheRightToken_Returns401(string? header)
    {
        DefaultHttpContext context = new();
        if (header is not null)
        {
            context.Request.Headers[AdminOptions.HeaderName] = header;
        }

        IResult result = await CatalogEndpoints.GetFailuresAsync(new FakeFailureReader(), new AdminOptions(Token), TimeProvider.System, context.Request, null, CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(result));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("91")]
    [InlineData("-1")]
    [InlineData("sette")]
    [InlineData("")]
    public async Task GetFailuresAsync_WithDaysThatCannotBeRead_Returns400(string days)
    {
        DefaultHttpContext context = new();
        context.Request.Headers[AdminOptions.HeaderName] = Token;

        IResult result = await CatalogEndpoints.GetFailuresAsync(new FakeFailureReader(), new AdminOptions(Token), TimeProvider.System, context.Request, days, CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusOf(result));
        Assert.Equal("invalid_days", Assert.IsType<ErrorBody>(((JsonHttpResult<ErrorBody>)result).Value).Code);
    }

    [Theory]
    [InlineData(null, 7)]
    [InlineData("30", 30)]
    public async Task GetFailuresAsync_WithTheRightToken_ReturnsTheReportOfTheLastDays(string? days, int expectedDays)
    {
        DefaultHttpContext context = new();
        context.Request.Headers[AdminOptions.HeaderName] = Token;
        CinemaFailureStreak streak = new("cinema-zenith", "Cinema Zenith", 3, new DateTimeOffset(2026, 12, 16, 6, 0, 0, TimeSpan.Zero), null);
        FakeFailureReader reader = new() { Report = new FailureReport { Alerts = [streak], Recent = [] } };
        FixedClock clock = new(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));

        IResult result = await CatalogEndpoints.GetFailuresAsync(reader, new AdminOptions(Token), clock, context.Request, days, CancellationToken.None);

        FailureReportDto dto = Assert.IsType<FailureReportDto>(((Ok<FailureReportDto>)result).Value);
        Assert.Equal(3, dto.AlertThreshold);
        Assert.Equal([streak], dto.Alerts);
        Assert.Equal((clock.GetUtcNow().AddDays(-expectedDays), CatalogEndpoints.MaxFailures), reader.Asked);
    }

    private sealed class FakeFailureReader : IScrapeFailureReader
    {
        public FailureReport Report { get; init; } = new() { Alerts = [], Recent = [] };

        public (DateTimeOffset Since, int Limit)? Asked { get; private set; }

        public Task<FailureReport> GetFailureReportAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken)
        {
            Asked = (since, limit);
            return Task.FromResult(Report);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? StatusCodes.Status200OK;

    private sealed class FakeImages(StoredImage image) : IImageReader
    {
        public Task<StoredImage?> GetImageAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult(key == image.Key ? image : null);
    }

    private sealed class FakeReader : IShowtimeReader
    {
        public IReadOnlyList<Showing> Showings { get; init; } = [];

        public DatasetInfo Info { get; init; } = new() { Cinemas = 0, Films = 0, Showings = 0 };

        public IReadOnlyList<Cinema> Cinemas { get; init; } = [];

        public IReadOnlyList<CalendarDay> Calendar { get; init; } = [];

        public Task<IReadOnlyList<Cinema>> GetCinemasAsync(CancellationToken cancellationToken) => Task.FromResult(Cinemas);

        public Task<IReadOnlyList<CalendarDay>> GetCalendarAsync(CancellationToken cancellationToken) => Task.FromResult(Calendar);

        public IReadOnlyList<CinemaDayProgramme> Programmes { get; init; } = [];

        /// <summary>The day the programmes were read for, or null when they were not read.</summary>
        public DateOnly? ProgrammesDay { get; private set; }

        public Task<IReadOnlyList<CinemaDayProgramme>> GetDayProgrammesAsync(DateOnly date, CancellationToken cancellationToken)
        {
            ProgrammesDay = date;
            return Task.FromResult(Programmes);
        }

        public IReadOnlyList<Film> Films { get; init; } = [];

        public Task<IReadOnlyList<Film>> GetFilmsAsync(DateOnly? date, CancellationToken cancellationToken) => Task.FromResult(Films);

        public Task<Film?> GetFilmBySlugAsync(string slug, CancellationToken cancellationToken)
            => Task.FromResult(Films.FirstOrDefault(f => f.Slug == slug));

        public Task<IReadOnlyList<Showing>> GetShowingsAsync(DateOnly? date, string? cinemaSlug, int? filmId, CancellationToken cancellationToken)
            => Task.FromResult(Showings);

        public Task<DatasetInfo> GetDatasetInfoAsync(CancellationToken cancellationToken) => Task.FromResult(Info);
    }
}
