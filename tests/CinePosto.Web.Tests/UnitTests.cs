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
    [InlineData("it", 1, "1 proiezione")]
    [InlineData("it", 4, "4 proiezioni")]
    [InlineData("it", 0, "0 proiezioni")]
    [InlineData("en", 1, "1 showing")]
    [InlineData("en", 2, "2 showings")]
    public void APluralKey_IsChosenByCount(string language, int count, string expected)
    {
        Assert.Equal(expected, Texts.For(language).Format("cinema.showingsCount", ("count", count)));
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

    [Fact]
    public void FormatPosition_WritesAboutOneKilometre()
    {
        Assert.Equal("43.11,12.39", SitePreferences.FormatPosition(new CinePosto.Web.Catalog.GeoPoint(43.1107, 12.3882)));
        Assert.Equal("-0.5,0", SitePreferences.FormatPosition(new CinePosto.Web.Catalog.GeoPoint(-0.5, 0)));
    }
}

public sealed class DisplayTitleTests
{
    // The cases of web/tests/home.test.mjs: the server and the scripts write a title the same way.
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
        Assert.Equal("22 set", RomeClock.DayMonth(day, italian));
        Assert.Equal("22/09/2026", RomeClock.FullDate(day, italian));
    }
}
