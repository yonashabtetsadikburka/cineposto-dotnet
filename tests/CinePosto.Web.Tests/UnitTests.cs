using CinePosto.Web.Pages;
using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests;

public sealed class TranslatorTests
{
    private static readonly Translations Texts = Translations.Load(TestSite.WebRoot());

    [Fact]
    public void ATextIsTakenFromTheLanguage_WithItsPlaceholdersFilled()
    {
        Assert.Equal("Oggi", Texts.For("it")["nav.home"]);
        Assert.Equal("Today", Texts.For("en")["nav.home"]);
        Assert.Equal("Nebbia — CinePosto", Texts.For("it").Format("page.titleFormat", ("page", "Nebbia")));
    }

    [Theory]
    [InlineData("it", 1, "1 spettacolo")]
    [InlineData("it", 4, "4 spettacoli")]
    [InlineData("it", 0, "0 spettacoli")]
    [InlineData("en", 1, "1 showing")]
    [InlineData("en", 2, "2 showings")]
    public void APluralKey_IsChosenByCount(string language, int count, string expected)
    {
        Assert.Equal(expected, Texts.For(language).Format("film.summaryShowings", ("count", count)));
    }

    [Fact]
    public void TheMoreTicketOfARow_SaysWhereItLeads()
    {
        Assert.Equal("Altri 3 orari, apri la scheda del film", Texts.For("it").Format("ticket.moreFilm", ("count", 3)));
        Assert.Equal("Già iniziati: 14:10, 14:15", Texts.For("it").Format("home.started", ("count", 2), ("times", "14:10, 14:15")));
        Assert.Equal("Già iniziato: 14:10", Texts.For("it").Format("home.started", ("count", 1), ("times", "14:10")));
    }

    [Fact]
    public void AnUnknownLanguage_IsItalian_AndAnUnknownKeyIsShownAsItIs()
    {
        Assert.Equal("it", Texts.For("fr").Language);
        Assert.Equal("no.such.key", Texts.For("en")["no.such.key"]);
    }

    [Fact]
    public void AMissingTranslation_IsTakenFromItalian()
    {
        Translator english = new("en", new Dictionary<string, string>(), new Dictionary<string, string> { ["only"] = "solo {x}" });

        Assert.Equal("solo 1", english.Format("only", ("x", 1)));
        Assert.Equal("{y}", new Translator("it", new Dictionary<string, string> { ["k"] = "{y}" }, null).Format("k", ("x", 1)));
    }
}

public sealed class PreferencesTests
{
    [Theory]
    [InlineData(null, "it")]
    [InlineData("", "it")]
    [InlineData("en", "en")]
    [InlineData("en-US,en;q=0.9,it;q=0.8", "en")]
    [InlineData("it-IT,it;q=0.9,en-US;q=0.8,en;q=0.7", "it")]
    [InlineData("it;q=0.5,EN-gb;q=0.9", "en")]
    // Not one of ours: the next language the browser likes, else Italian.
    [InlineData("de-DE,de;q=0.9,en;q=0.4", "en")]
    [InlineData("fr,de", "it")]
    [InlineData("*", "it")]
    // q=0 is "not this one".
    [InlineData("en;q=0, fr", "it")]
    [InlineData(";;q=x,,", "it")]
    public void WithoutAChoice_TheLanguageIsTheOneOfTheBrowser(string? header, string expected)
    {
        Assert.Equal(expected, SitePreferences.BrowserLanguage([header]));
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/film/nebbia?x=1#orari", "/film/nebbia?x=1#orari")]
    [InlineData("/cerca?q=citt%C3%A0", "/cerca?q=citt%C3%A0")]
    [InlineData("/cerca?q=città", "/")]
    [InlineData("//example.test", "/")]
    [InlineData("/\\example.test", "/")]
    [InlineData("https://example.test", "/")]
    [InlineData("/film\r\nSet-Cookie: x=1", "/")]
    [InlineData(null, "/")]
    public void LocalOrHome_KeepsOnlyEscapedPathsOfThisSite(string? url, string expected)
    {
        Assert.Equal(expected, SitePreferences.LocalOrHome(url));
    }

    [Theory]
    [InlineData("Perugia", true)]
    [InlineData("", true)]
    [InlineData("Perugia\n", false)]
    [InlineData(null, false)]
    public void IsValidCity_RejectsControlCharacters(string? city, bool expected)
    {
        Assert.Equal(expected, SitePreferences.IsValidCity(city));
        Assert.False(SitePreferences.IsValidCity(new string('a', SitePreferences.MaxCityLength + 1)));
    }
}

public sealed class FilmPageTests
{
    [Fact]
    public void Shorten_KeepsAShortText_AndCutsALongOneAtAWord()
    {
        Assert.Null(FilmModel.Shorten("  "));
        Assert.Equal("Una trama breve.", FilmModel.Shorten(" Una  trama\nbreve. "));

        string cut = FilmModel.Shorten(string.Join(' ', Enumerable.Repeat("parola", 60)))!;

        Assert.True(cut.Length <= FilmModel.DescriptionLength, $"{cut.Length} characters");
        Assert.EndsWith("parola…", cut);
    }
}

public sealed class PositionTests
{
    [Theory]
    [InlineData("43.1107,12.3882", 43.11, 12.39)]
    [InlineData("-33.86,151.21", -33.86, 151.21)]
    [InlineData("43,12", 43, 12)]
    public void ParsePosition_ReadsTwoInvariantDecimals_Rounded(string text, double latitude, double longitude)
    {
        Assert.Equal(new CinePosto.Web.Catalog.GeoPoint(latitude, longitude), SitePreferences.ParsePosition(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("43.1")]
    [InlineData("43,1;12,4")]
    [InlineData("91,12")]
    [InlineData("43,181")]
    [InlineData("NaN,12")]
    [InlineData("1e2,12")]
    [InlineData("43.1,12.4,7")]
    public void ParsePosition_RejectsAnythingElse(string? text)
    {
        Assert.Null(SitePreferences.ParsePosition(text));
    }
}

public sealed class DisplayTitleTests
{
    [Theory]
    [InlineData("SE DOMANI NON TORNO", "Se domani non torno")]
    [InlineData("L'AMORE È CIECO", "L'amore è cieco")]
    [InlineData("DUNE: PARTE III", "Dune: Parte III")]
    [InlineData("ROCKY IV", "Rocky IV")]
    [InlineData("IO VI AMO", "Io vi amo")]
    [InlineData("GODZILLA 3D - LA FINE", "Godzilla 3D - La fine")]
    [InlineData("M.A.S.H.", "M.A.S.H.")]
    [InlineData("HEXE: il Regno delle Streghe", "HEXE: il Regno delle Streghe")]
    [InlineData("Wild Horse Nine", "Wild Horse Nine")]
    [InlineData("M", "M")]
    [InlineData("", "")]
    [InlineData("il gatto del faro", "Il gatto del faro")]
    [InlineData("rocky iv", "Rocky IV")]
    [InlineData("godzilla 3d - la fine", "Godzilla 3D - La fine")]
    [InlineData("perfect days", "Perfect days")]
    [InlineData("m", "m")]
    [InlineData("2046", "2046")]
    public void Of_WritesCapitalTitlesInSentenceCase_AndLeavesTheOthers(string title, string expected)
    {
        Assert.Equal(expected, DisplayTitle.Of(title));
    }
}

public sealed class RomeClockTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    // Summer time: UTC+2. Late in the evening in UTC is already the next day in Rome.
    [InlineData("2026-09-22T12:37:00Z", "2026-09-22", 877)]
    [InlineData("2026-09-22T22:30:00Z", "2026-09-23", 30)]
    // Winter time: UTC+1.
    [InlineData("2026-12-08T23:15:00Z", "2026-12-09", 15)]
    public void Now_IsTheDayAndTheMinutesInRome(string utc, string day, int minutes)
    {
        RomeNow now = RomeClock.Now(new Clock(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal(new RomeNow(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), minutes), now);
    }

    [Fact]
    public void DefaultDay_IsToday_ElseTheNextDayWithShowings_ElseTheLastOne()
    {
        DateOnly today = new(2026, 9, 23);

        Assert.Equal(today, RomeClock.DefaultDay([today.AddDays(-1), today], today));
        Assert.Equal(today.AddDays(2), RomeClock.DefaultDay([today.AddDays(-1), today.AddDays(2)], today));
        Assert.Equal(today.AddDays(-1), RomeClock.DefaultDay([today.AddDays(-2), today.AddDays(-1)], today));
        Assert.Equal(today, RomeClock.DefaultDay([], today));
    }

    [Fact]
    public void TheNamesOfADay_FollowTheLanguage()
    {
        DateOnly day = new(2026, 9, 22);
        System.Globalization.CultureInfo italian = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        System.Globalization.CultureInfo english = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

        Assert.Equal("Mar", RomeClock.ShortWeekday(day, italian));
        Assert.Equal("Tue", RomeClock.ShortWeekday(day, english));
        Assert.Equal("martedì 22 settembre", RomeClock.LongDate(day, italian));
        Assert.Equal("Thursday, 17 December", RomeClock.LongDate(new DateOnly(2026, 12, 17), english));
        Assert.Equal("17 Dec", RomeClock.DayMonth(new DateOnly(2026, 12, 17), english));
        Assert.Equal("22 set", RomeClock.DayMonth(day, italian));
        Assert.Equal("22/09/2026", RomeClock.FullDate(day, italian));
    }
}

public sealed class ZoneTests
{
    private static CinePosto.Web.Catalog.CinemaInfo Cinema(string city, double lat, double lon, string region = "umbria") =>
        new($"cinema-{city}-{lat}", $"Cinema {city}", city, Latitude: lat, Longitude: lon, RegionSlug: region);

    [Fact]
    public void TheDefault_IsTheLargestCityOfTheRegion_EvenWithFewerCinemas()
    {
        CinePosto.Web.Catalog.CinemaInfo[] cinemas = [Cinema("Terni", 42.56, 12.64), Cinema("Terni", 42.57, 12.65), Cinema("Perugia", 43.11, 12.39)];

        Assert.Equal("Perugia", Zone.DefaultCity(cinemas));
    }

    [Fact]
    public void WithoutTheLargestCity_TheDefaultIsTheCityWithMostCinemas_ThenTheFirstName()
    {
        Assert.Equal("Terni", Zone.DefaultCity([Cinema("Foligno", 42.95, 12.7), Cinema("Terni", 42.56, 12.64), Cinema("Terni", 42.57, 12.65)]));
        Assert.Equal("Foligno", Zone.DefaultCity([Cinema("Spoleto", 42.73, 12.74), Cinema("Foligno", 42.95, 12.7)]));
    }

    [Fact]
    public void TheDefault_IsInTheRegionWithMostCinemas()
    {
        CinePosto.Web.Catalog.CinemaInfo[] cinemas = [Cinema("Perugia", 43.11, 12.39), Cinema("Arezzo", 43.46, 11.88, "toscana"), Cinema("Cortona", 43.27, 11.98, "toscana")];

        Assert.Equal("Arezzo", Zone.DefaultCity(cinemas));
    }

    [Fact]
    public void WithoutCinemas_ThereIsNoZone()
    {
        Assert.Equal(string.Empty, Zone.DefaultCity([]));
        Assert.Null(Zone.NearestCity([], new CinePosto.Web.Catalog.GeoPoint(43.1, 12.4)));
        Assert.Null(Zone.CenterOf([Cinema("Perugia", 43.11, 12.39)], string.Empty));
    }

    [Fact]
    public void TheCentreOfACity_IsTheMiddleOfItsCinemas()
    {
        Assert.Equal(new CinePosto.Web.Catalog.GeoPoint(42.565, 12.645), Zone.CenterOf([Cinema("Terni", 42.56, 12.64), Cinema("Terni", 42.57, 12.65), Cinema("Perugia", 43.11, 12.39)], "Terni"));
    }

    [Fact]
    public void NearMe_IsTheCityWhoseMiddleIsNearest()
    {
        CinePosto.Web.Catalog.CinemaInfo[] cinemas = [Cinema("Perugia", 43.11, 12.39), Cinema("Corciano", 43.13, 12.29), Cinema("Terni", 42.56, 12.64)];

        Assert.Equal("Perugia", Zone.NearestCity(cinemas, new CinePosto.Web.Catalog.GeoPoint(43.1, 12.37)));
        Assert.Equal("Corciano", Zone.NearestCity(cinemas, new CinePosto.Web.Catalog.GeoPoint(43.13, 12.31)));
        Assert.Equal("Terni", Zone.NearestCity(cinemas, new CinePosto.Web.Catalog.GeoPoint(41.9, 12.5)));
    }

    [Fact]
    public void Kilometres_AreAlongTheSurfaceOfTheEarth()
    {
        // Perugia to Terni, about 64 km as the crow flies.
        double km = Zone.Kilometres(new CinePosto.Web.Catalog.GeoPoint(43.1107, 12.3908), new CinePosto.Web.Catalog.GeoPoint(42.5636, 12.6427));
        Assert.InRange(km, 63, 65);
        Assert.Equal(0, Zone.Kilometres(new CinePosto.Web.Catalog.GeoPoint(43.1, 12.4), new CinePosto.Web.Catalog.GeoPoint(43.1, 12.4)));
    }
}

public sealed class SiteAreaTests
{
    private static readonly CinePosto.Web.Catalog.CinemaInfo[] Cinemas =
    [
        Cinema("perugia", "Perugia", 43.11),
        Cinema("vicino", "Corciano", 43.11 + Degrees(29.9)),
        Cinema("appena-fuori", "Gubbio", 43.11 + Degrees(30.1)),
        Cinema("terni", "Terni", 43.11 - Degrees(64)),
        Cinema("arezzo", "Arezzo", 43.11 + Degrees(49), "toscana"),
    ];

    [Theory]
    [InlineData(15, "perugia")]
    [InlineData(30, "perugia,vicino")]
    [InlineData(50, "perugia,vicino,appena-fuori,arezzo")]
    [InlineData(SiteArea.WholeRegion, "perugia,vicino,appena-fuori,terni")]
    public void TheArea_IsTheDistanceFromTheCity_OrItsRegion(int radius, string expected)
    {
        SiteArea area = SiteArea.Around(Cinemas, "Perugia", radius);

        Assert.Equal(expected, string.Join(',', area.Within(Cinemas).Select(c => c.Slug)));
        Assert.Equal(radius == SiteArea.WholeRegion ? null : radius, area.LimitKm);
    }

    [Fact]
    public void WithoutACity_TheAreaHasNoLimit()
    {
        SiteArea area = SiteArea.Around([], string.Empty, 30);

        Assert.True(area.IsWholeRegion);
        Assert.Equal(Cinemas.Length, area.Within(Cinemas).Count);
    }

    [Theory]
    [InlineData("15", 15)]
    [InlineData("30", 30)]
    [InlineData("50", 50)]
    [InlineData("tutta", SiteArea.WholeRegion)]
    [InlineData("0", null)]
    [InlineData("31", null)]
    [InlineData("-30", null)]
    [InlineData("30 ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ARadius_IsOneOfThoseOffered(string? text, int? expected)
    {
        Assert.Equal(expected, SiteArea.ParseRadius(text));
        if (expected is int radius)
        {
            Assert.Equal(text, SiteArea.RadiusText(radius));
        }
    }

    [Theory]
    [InlineData(15, 30)]
    [InlineData(30, 50)]
    [InlineData(50, SiteArea.WholeRegion)]
    public void TheArea_GrowsUntilItIsTheRegion(int radius, int wider)
    {
        Assert.Equal(wider, SiteArea.Wider(radius));
    }

    // Kilometres along a meridian, as degrees of latitude.
    private static double Degrees(double km) => km / 111.195;

    private static CinePosto.Web.Catalog.CinemaInfo Cinema(string slug, string city, double lat, string region = "umbria") =>
        new(slug, $"Cinema {city}", city, Latitude: lat, Longitude: 12.39, RegionSlug: region);
}
