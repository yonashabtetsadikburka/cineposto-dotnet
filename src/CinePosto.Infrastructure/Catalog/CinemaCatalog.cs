using CinePosto.Domain.Models;

namespace CinePosto.Infrastructure.Catalog;

/// <summary>Static data of the cinemas that the site lists. Values come from the legacy configuration, or from the register of
/// the newer Python project for the cinemas that the legacy one did not have.</summary>
public static class CinemaCatalog
{
    /// <summary>Multiplex Politeama Clarici in Foligno. Coordinates are approximate, as in the legacy source.</summary>
    public static Cinema Clarici { get; } = new()
    {
        Slug = "clarici-foligno",
        Name = "Multiplex Politeama Clarici",
        City = "Foligno",
        Address = "Via Giuseppe Garibaldi, 137, 06034 Foligno PG",
        Province = "Perugia",
        Latitude = 42.95785,
        Longitude = 12.70780,
        Website = "https://www.cinemaclarici.it",
    };

    /// <summary>Multisala Supercinema in Foligno, of the same family as <see cref="Clarici"/>.</summary>
    public static Cinema ClariciSupercinema { get; } = new()
    {
        Slug = "multisala-supercinema-clarici",
        Name = "Multisala Supercinema",
        City = "Foligno",
        Address = "Corso Cavour 84, 06034 Foligno PG",
        Province = "Perugia",
        Latitude = 42.9539747,
        Longitude = 12.7058513,
        Website = "https://www.cinemaclarici.it",
    };

    /// <summary>
    /// UCI Cinemas Perugia, in Viale Centova. This differs on purpose from the legacy backend configuration, which has
    /// Via Corcianese in Corciano: the maintainer confirmed Viale Centova, which is also what the legacy web map used.
    /// The position is the one of that map. See legacy-parity-notes.md.
    /// </summary>
    public static Cinema UciPerugia { get; } = new()
    {
        Slug = "uci-perugia",
        Name = "UCI Cinemas Perugia",
        City = "Perugia",
        Address = "Viale Centova, 1/D, 06132 Perugia PG",
        Province = "Perugia",
        Latitude = 43.0963682,
        Longitude = 12.3553159,
        Website = "https://ucicinemas.it",
        Chain = CinemaChains.Uci,
    };

    /// <summary>
    /// The Space Cinema in Corciano, as the legacy backend configuration has it. The legacy web map gives another
    /// address and position (Via Pierluigi Nervi): which one is right has not been confirmed.
    /// </summary>
    public static Cinema TheSpaceCorciano { get; } = new()
    {
        Slug = "the-space-corciano",
        Name = "The Space Cinema Corciano",
        City = "Corciano",
        Address = "Via Trasimeno Ovest 164, 06073 Corciano PG",
        Province = "Perugia",
        Latitude = 43.0866,
        Longitude = 12.3073,
        Website = "https://www.thespacecinema.it",
        Chain = CinemaChains.TheSpace,
    };

    /// <summary>The Space Cinema in Terni.</summary>
    public static Cinema TheSpaceTerni { get; } = new()
    {
        Slug = "the-space-terni",
        Name = "The Space Cinema Terni",
        City = "Terni",
        Address = "Viale Donato Bramante, Snc, 05100 Terni TR",
        Province = "Terni",
        Latitude = 42.57265,
        Longitude = 12.63553,
        Website = "https://www.thespacecinema.it/al-cinema/terni",
        Chain = CinemaChains.TheSpace,
    };

    /// <summary>Cinema Zenith, in Perugia.</summary>
    public static Cinema Zenith { get; } = new()
    {
        Slug = "cinema-zenith",
        Name = "Cinema Zenith",
        City = "Perugia",
        Address = "Via Benedetto Bonfigli, 5, 06126 Perugia PG",
        Province = "Perugia",
        Latitude = 43.10421,
        Longitude = 12.39403,
        Website = "https://cinemazenith.it",
    };

    /// <summary>Cinema Esperia, in Bastia Umbra.</summary>
    public static Cinema Esperia { get; } = new()
    {
        Slug = "cinema-esperia",
        Name = "Cinema Esperia",
        City = "Bastia Umbra",
        Address = "Via Roma 25, 06083 Bastia Umbra PG",
        Province = "Perugia",
        Latitude = 43.067976,
        Longitude = 12.551408,
        Website = "https://www.cinemaesperiabastia.it",
    };

    /// <summary>Cinema Teatro Concordia, in Marsciano.</summary>
    public static Cinema Concordia { get; } = new()
    {
        Slug = "cinema-teatro-concordia",
        Name = "Cinema Teatro Concordia",
        City = "Marsciano",
        Address = "Largo Carlo Goldoni 9, 06055 Marsciano PG",
        Province = "Perugia",
        Latitude = 42.90966,
        Longitude = 12.33726,
        Website = "https://www.cineconcordia.it",
    };

    /// <summary>Nuovo Cinema Castello, in Città di Castello.</summary>
    public static Cinema Castello { get; } = new()
    {
        Slug = "nuovo-cinema-castello",
        Name = "Nuovo Cinema Castello",
        City = "Città di Castello",
        Address = "Piazza Gioberti, 06012 Città di Castello PG",
        Province = "Perugia",
        Latitude = 43.45808,
        Longitude = 12.24147,
        Website = "https://www.nuovocinemacastello.it",
    };

    /// <summary>Cinema Nido dell'Aquila, in Todi.</summary>
    public static Cinema NidoDellAquila { get; } = new()
    {
        Slug = "cinema-nido-dell-aquila",
        Name = "Cinema Nido dell'Aquila",
        City = "Todi",
        Address = "Via Paolo Rolli 12, 06059 Todi PG",
        Province = "Perugia",
        Latitude = 42.783265,
        Longitude = 12.404545,
        Website = "https://www.cinemanidodellaquila.it",
    };

    /// <summary>Cinema al Ridotto, in Assisi.</summary>
    public static Cinema RidottoAssisi { get; } = new()
    {
        Slug = "cinema-ridotto-assisi",
        Name = "Cinema al Ridotto",
        City = "Assisi",
        Address = "Ridotto del Teatro Comunale Metastasio, Piazzetta Verdi, 06081 Assisi PG",
        Province = "Perugia",
        Latitude = 43.071598,
        Longitude = 12.6123285,
        Website = "https://www.16noniassisi.it",
    };

    /// <summary>Cinema Metropolis, in Umbertide.</summary>
    public static Cinema Metropolis { get; } = new()
    {
        Slug = "cinema-metropolis",
        Name = "Cinema Metropolis",
        City = "Umbertide",
        Address = "Piazza Carlo Marx, 06019 Umbertide PG",
        Province = "Perugia",
        Latitude = 43.30572,
        Longitude = 12.33572,
        Website = "https://www.cinemametropolis.it",
    };

    /// <summary>Cinema Astra, in Gubbio.</summary>
    public static Cinema AstraGubbio { get; } = new()
    {
        Slug = "cinema-astra-gubbio",
        Name = "Cinema Astra Gubbio",
        City = "Gubbio",
        Address = "Via Giovanni Ansidei 47/c, 06024 Gubbio PG",
        Province = "Perugia",
        Latitude = 43.3517003,
        Longitude = 12.5804433,
        Website = "https://www.cinemaastra.com",
    };

    /// <summary>Cinema Sala Frau, in Spoleto.</summary>
    public static Cinema SalaFrau { get; } = new()
    {
        Slug = "cinema-sala-frau",
        Name = "Cinema Sala Frau",
        City = "Spoleto",
        Address = "Vicolo San Filippo 19, 06049 Spoleto PG",
        Province = "Perugia",
        Latitude = 42.7347318,
        Longitude = 12.7368038,
        Website = "https://cinemasalafrau.it",
    };

    /// <summary>PostModernissimo, in Perugia.</summary>
    public static Cinema PostModernissimo { get; } = new()
    {
        Slug = "postmodernissimo",
        Name = "PostModernissimo",
        City = "Perugia",
        Address = "Via del Carmine 4, 06121 Perugia PG",
        Province = "Perugia",
        Latitude = 43.1129,
        Longitude = 12.3933,
        Website = "https://www.postmodernissimo.com",
    };

    /// <summary>Cityplex Politeama Lucioli, in Terni.</summary>
    public static Cinema PoliteamaLucioli { get; } = new()
    {
        Slug = "politeama-lucioli",
        Name = "Cityplex Politeama Lucioli",
        City = "Terni",
        Address = "Largo Stanislao Falchi 3, 05100 Terni TR",
        Province = "Terni",
        Latitude = 42.5607416,
        Longitude = 12.6462966,
        Website = "https://www.cinemapoliteamaterni.it",
    };

    /// <summary>Cinema Mario Monicelli, in Narni.</summary>
    public static Cinema Monicelli { get; } = new()
    {
        Slug = "cinema-monicelli",
        Name = "Cinema Mario Monicelli",
        City = "Narni",
        Address = "Via Vittorio Emanuele 22, 05035 Narni TR",
        Province = "Terni",
        Latitude = 42.5166715,
        Longitude = 12.5158509,
        Website = "https://www.cinemanarni.com",
    };

    /// <summary>Multisala Corso, in Orvieto. Its website is a page of the CineTuscia circuit.</summary>
    public static Cinema MultisalaCorso { get; } = new()
    {
        Slug = "multisala-corso",
        Name = "Multisala Corso Orvieto",
        City = "Orvieto",
        Address = "Via dei Cartari 13, 05018 Orvieto TR",
        Province = "Terni",
        Latitude = 42.718139,
        Longitude = 12.1104056,
        Website = "https://www.cinetusciavillage.it/mco",
    };

    /// <summary>Cinéma Sala Pegasus, in Spoleto.</summary>
    public static Cinema Pegasus { get; } = new()
    {
        Slug = "cinema-sala-pegasus",
        Name = "Cinéma Sala Pegasus",
        City = "Spoleto",
        Address = "Piazza Bovio 1, 06049 Spoleto PG",
        Province = "Perugia",
        Latitude = 42.7346316,
        Longitude = 12.735021,
        Website = "https://cinemasalapegasus.it/",
    };

    /// <summary>Sala Cinema Ed Lewis, in Montone. It has no website: its films are events of the town council.</summary>
    public static Cinema EdLewis { get; } = new()
    {
        Slug = "cinema-ed-lewis",
        Name = "Sala Cinema Ed Lewis",
        City = "Montone",
        Address = "Ex Mattatoio, 06014 Montone PG",
        Province = "Perugia",
        Latitude = 43.3623727,
        Longitude = 12.3264425,
        Website = "https://montonein.it",
    };

    /// <summary>Cinema Teatro Astra, in San Giustino.</summary>
    public static Cinema AstraSanGiustino { get; } = new()
    {
        Slug = "cinema-teatro-astra-san-giustino",
        Name = "Cinema Teatro Astra",
        City = "San Giustino",
        Address = "Via Citernese 1/B, 06016 San Giustino PG",
        Province = "Perugia",
        Latitude = 43.5477097,
        Longitude = 12.1774431,
        Website = "https://www.astrazioni.net",
    };

    /// <summary>
    /// Cinema Teatro Don Bosco, in Gualdo Tadino. Its showtimes are read from CineMap, an aggregator: personal use only.
    /// </summary>
    public static Cinema DonBosco { get; } = new()
    {
        Slug = "cinema-don-bosco",
        Name = "Cinema Teatro Don Bosco",
        City = "Gualdo Tadino",
        Address = "Viale Don Bosco 38, 06023 Gualdo Tadino PG",
        Province = "Perugia",
        Latitude = 43.2330523,
        Longitude = 12.7842322,
        Website = "https://www.educareallavitabuona.it",
    };

    /// <summary>Nuovo Cinema Méliès, in Perugia. It is only listed: see <see cref="ListedOnly"/>.</summary>
    public static Cinema Melies { get; } = new()
    {
        Slug = "cinema-melies",
        Name = "Nuovo Cinema Méliès",
        City = "Perugia",
        Address = "Via della Viola 1, 06122 Perugia PG",
        Province = "Perugia",
        Latitude = 43.111615,
        Longitude = 12.392027,
        Website = "https://www.cinegatti.it/sale/cinema-melies/",
    };

    /// <summary>Sant'Angelo Cinematografo, in Perugia. It is only listed: see <see cref="ListedOnly"/>.</summary>
    public static Cinema SantAngelo { get; } = new()
    {
        Slug = "sant-angelo-cinematografo",
        Name = "Sant'Angelo Cinematografo",
        City = "Perugia",
        Address = "Via Lucida 6, 06122 Perugia PG",
        Province = "Perugia",
        Latitude = 43.117312,
        Longitude = 12.388545,
        Website = "https://www.cinegatti.it/sale/cinema-sant-angelo/",
    };

    /// <summary>Nuovo Cinema Carpine, in Magione. It is only listed: see <see cref="ListedOnly"/>.</summary>
    public static Cinema Carpine { get; } = new()
    {
        Slug = "nuovo-cinema-carpine",
        Name = "Nuovo Cinema Carpine",
        City = "Magione",
        Address = "Piazzale Giacomo Matteotti, 06063 Magione PG",
        Province = "Perugia",
        Latitude = 43.142613,
        Longitude = 12.203699,
        Website = "https://www.cinegatti.it/sale/nuovo-cinema-carpine/",
    };

    /// <summary>Nuovo Cinema Caporali, in Castiglione del Lago. It is only listed: see <see cref="ListedOnly"/>.</summary>
    public static Cinema Caporali { get; } = new()
    {
        Slug = "cinema-caporali",
        Name = "Nuovo Cinema Caporali",
        City = "Castiglione del Lago",
        Address = "Piazzetta San Domenico 1, 06061 Castiglione del Lago PG",
        Province = "Perugia",
        Latitude = 43.1267154,
        Longitude = 12.0526383,
        Website = "https://www.nuovocinemacaporali.it",
    };

    /// <summary>The cinemas that have a connector.</summary>
    public static IReadOnlyList<Cinema> WithConnector { get; } =
    [
        Clarici, ClariciSupercinema, UciPerugia, TheSpaceCorciano, TheSpaceTerni,
        Zenith, Esperia, Concordia, Castello, NidoDellAquila, RidottoAssisi,
        Metropolis, AstraGubbio, SalaFrau, PostModernissimo, PoliteamaLucioli,
        Monicelli, MultisalaCorso, Pegasus, EdLewis, AstraSanGiustino, DonBosco,
    ];

    /// <summary>
    /// The cinemas without a connector: the site shows them with a link to their own website and no showtimes. The reason
    /// is in the requirements, section 9.
    /// </summary>
    public static IReadOnlyList<Cinema> ListedOnly { get; } = [Melies, SantAngelo, Carpine, Caporali];

    /// <summary>Every cinema that the site lists.</summary>
    public static IReadOnlyList<Cinema> All { get; } = [.. WithConnector, .. ListedOnly];

    /// <summary>Finds a cinema by slug, or returns <see langword="null"/> when it is not in the catalog.</summary>
    public static Cinema? Find(string slug)
    {
        return All.FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.Ordinal));
    }
}
