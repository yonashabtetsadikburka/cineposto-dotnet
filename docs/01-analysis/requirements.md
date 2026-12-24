# Requirements

Status: Draft v0.1 · Last updated: 2026-11-28

## 1. Purpose

CinePosto aggregates cinema showtimes for venues in Umbria (Italy) and exposes them through a web app and a REST API, so that viewers can see in one place what is showing, where and when.

This project is a from-scratch rewrite in C#/.NET of an earlier team project (see Credits in the README).

## 2. Actors

| Actor | Description |
|---|---|
| Viewer | Anyone browsing showtimes through the web app or the API |
| Operator | The person who runs and monitors the system |
| Scraper | System actor: scheduled job that collects data from cinema sources |

## 3. Scope

### 3.1 MVP (milestone M1)

| Connector | Source type | Venues |
|---|---|---|
| Clarici | Structured JSON | Foligno (Politeama, Supercinema) |
| schema.org pages | HTML with schema.org data (JSON-LD or microdata), one shared connector | Perugia (Zenith), Bastia Umbra (Esperia), Marsciano (Concordia), Città di Castello (Castello), Todi (Nido dell'Aquila), Assisi (Ridotto) |
| Metropolis | HTML: a home page that lists the films, and one page per film with schema.org data | Umbertide |
| Astra | HTML: one home page with a tab per day | Gubbio |
| Sala Frau | HTML: a list of films, and one page per film with the times as plain text | Spoleto |
| PostModernissimo | HTML: a home page whose films are in the data of its scripts (Next.js), and one page per film | Perugia |
| Politeama Lucioli | HTML: a list of films, and one page per film with complete dates | Terni |
| Monicelli | HTML: one home page with a card per film and lines such as `LUN 23 ORE 17.00`, without month or year | Narni |
| Multisala Corso | HTML on the website of the CineTuscia circuit: a list of films, and one page per film with a table of days | Orvieto |
| Sala Pegasus | HTML: one home page with a block per film and lines such as `SAB. 28 NOVEMBRE - 18:30`, without year | Spoleto |
| Ed Lewis | JSON in the events page of the town council of Montone, events about "Ed Lewis" or "cinema" | Montone |
| Astra San Giustino | HTML: a list of events grouped by day; often empty | San Giustino |
| Don Bosco | JSON-LD `ScreeningEvent` on its page of CineMap, an aggregator; details from the film pages of CineMap | Gualdo Tadino |
| The Space | Public REST API, no browser fallback | Corciano, Terni |

The Space and Don Bosco run live for personal use only (see section 9, decisions of 2026-12-15).

### 3.2 After the MVP

- M2: UCI (Perugia/Corciano area), Cinegatti family (4 venues, one parametric connector), Politeama (Terni).
- M3: enhancements (map, manual re-scrape, notifications).

### 3.3 Out of scope (for now)

User accounts, ticket purchase or payments, ratings and reviews, price data, native mobile apps.

## 4. Functional requirements

| ID | Requirement | Story | Priority |
|---|---|---|---|
| FR-01 | List the films showing on a given day | US-01 | Must |
| FR-02 | Show a film's showtimes grouped by cinema and date | US-02 | Must |
| FR-03 | Filter by cinema or city | US-03 | Must |
| FR-04 | Select a date within the 8-day window | US-04 | Must |
| FR-05 | Show film details | US-05 | Must |
| FR-06 | Search films by title | US-06 | Should |
| FR-07 | Flag showings in original language (VOST) | US-07 | Should |
| FR-08 | Link to the cinema page to buy tickets | US-08 | Should |
| FR-09 | Show cinema address and map position | US-09 | Could |
| FR-10 | Refresh data automatically every 24 hours | US-10 | Must |
| FR-11 | Record which cinema failed, when and why | US-11 | Must |
| FR-12 | Keep serving last known data when a source is down | US-12 | Should |
| FR-13 | Alert on repeated failures of the same cinema | US-13 | Should |
| FR-14 | Trigger a manual re-scrape | US-14 | Could |

## 5. Non-functional requirements

| ID | Area | Requirement |
|---|---|---|
| NFR-01 | Time zone | All dates and times are computed and shown in `Europe/Rome`, regardless of the server time zone. |
| NFR-02 | Data window | The system holds showings for today plus the next 7 days (8 days, rolling). |
| NFR-03 | Freshness | Data is refreshed at least every 24 hours. |
| NFR-04 | Resilience | A failure in one connector never blocks the others. Failed requests are retried with exponential backoff (3 attempts), followed by one delayed second pass. Every answer has a time limit and a size limit, body included. |
| NFR-05 | Observability | Structured logs, per-cinema error records (phase, timestamp, error type), a health endpoint, and an alert on repeated failures. |
| NFR-06 | Security | No secrets in the repository. Secrets come from environment variables locally and from Key Vault in Azure. HTTPS only. Admin endpoints are protected. All input is validated. |
| NFR-07 | Legal and ethics | Terms of service and `robots.txt` are checked before adding a source. Requests are rate-limited and sent with a User-Agent that identifies the project. Connectors do not circumvent anti-bot protections. Only sources with acceptable terms are used. One exception to this last rule, decided by the owner, is recorded in section 9. |
| NFR-08 | Attribution | When TMDb images are used, the footer shows the TMDb attribution notice. TMDb data is used for non-commercial purposes only. No commercial APIs with restrictive terms. |
| NFR-09 | Localization | UI default language is Italian. UI strings live in resource files, never hardcoded. Code, comments, commits and documentation are in English. |
| NFR-10 | Testability | Connectors are tested against saved fixtures without network access. The CI runs build and tests on every pull request. Core logic (title normalization, merge) has unit tests. |
| NFR-11 | Performance | Read endpoints respond in under 500 ms at p95 with the expected data volume (a few hundred showings). |
| NFR-12 | Cost | Stay within the Azure for Students credit and free tiers. Budget alerts at 50%, 75% and 90%. Target steady-state cost: at most 10 USD per month. |
| NFR-13 | Data quality | The same film shown in several cinemas appears once (matched on normalized title). Missing fields are stored as null. Enrichment data never overwrites data from the cinema source. |
| NFR-14 | Reproducibility | Azure infrastructure is described as code (Bicep) and versioned in the repository. |
| NFR-15 | Accessibility | The web UI aims at WCAG 2.1 AA for contrast, keyboard navigation and labels (Should). |
| NFR-16 | Use without a connection | The site can be installed as an app. Without a connection it shows only pages saved on the same day (Rome time), with a notice that gives the time they were saved, so old showtimes never look current. Searches are not saved. |

## 6. Data requirements

| Entity | Key information |
|---|---|
| Cinema | slug (unique), name, city, address, region, latitude, longitude, website |
| Film | id, title, normalized title, original title, poster, backdrop, synopsis, genres, director, duration |
| Showing | film, cinema, date, times (list), language, screen, source URL |
| ScrapeRun | start, end, status, counts of films, showings and errors |
| ScrapeError | run, cinema, timestamp, phase, error type, message |

## 7. Constraints and assumptions

- Stack: C#, current .NET LTS, ASP.NET Core, EF Core, Azure, GitHub Actions, Bicep.
- Sources are third-party websites and APIs with no SLA and no stability guarantees.
- A single maintainer, working part-time.
- Showtimes belong to the cinemas: each showing links back to its source.

## 8. Open questions

- How long are past showings kept (if at all)?
- ~~Is UCI included, given that its API is undocumented? Check its terms first.~~ Checked on 2026-11-28 and not cleared. Decided by the owner: the connector stays, and UCI does not run in live mode (section 9).
- Local database: SQLite or a containerized server database? Decided in a later ADR.
- ~~Frontend framework: Blazor or React?~~ Neither: pages drawn on the server with ASP.NET Core Razor Pages, decided on 2026-12-08 (ADR 0004).
- ~~Is the TMDb backdrop worth keeping, given the attribution and non-commercial constraints?~~ Yes, decided by the owner on 2026-11-27: see section 9.

## 9. Source terms checks (NFR-07)

### TMDB API (`api.themoviedb.org`): cleared for non-commercial use, with conditions

Checked on 2026-11-27 on the API Terms of Use (<https://www.themoviedb.org/api-terms-of-use>, last updated on 2023-10-20). The terms of use of the TMDB website, which they also require, were not reviewed. This is a reading by a non-lawyer, not legal advice. Each user of the API accepts the terms with their own account and token.

The conditions that matter here, and how CinePosto meets them:

| Condition in the terms | In CinePosto |
|---|---|
| No commercial use. The listed examples include use "on or in connection with a destination website" | Non-commercial, personal project. Read this clause again before making the app public |
| No information may be cached for longer than 6 months | A stored lookup expires after 150 days: every run of the scraper deletes the expired ones. A kept image is downloaded again after 90 days and deleted after 180 days. Data stays longer if the scraper does not run |
| The TMDB logo must identify the use, less prominent than the logo of the application, with the notice "This [...] uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB." | The footer of every page shows the official logo and that notice on the English pages. On the Italian pages the notice is a translation (owner decision of 2026-12-17) |
| Do not conceal the identity of the application | Requests carry the User-Agent of the scraper |
| No excessive bandwidth | One lookup at a time with a pause between requests, results are cached, and a run stops asking after a refused or limited request |
| No use with machine learning or AI applications | None |
| If the license ends, all TMDB content must be purged | Manual: delete the `Backdrop`, `BackdropFetchedAtUtc`, `CataloguePoster`, `CatalogueTitle`, `CatalogueDescription`, `TrailerKey`, `TrailerLanguage`, `TrailerCheckedAtUtc` and `TmdbId` values of the `films` table and the rows of the `images` table whose `Url` is on `image.tmdb.org`, or the database |

### The Space Cinema (`thespacecinema.it`): not cleared

Checked on 2026-11-27. Only `robots.txt`, `sitemap.xml` and the terms page were downloaded. No API endpoint was called, including the guest token one.

- **`robots.txt`:** one group, for all user agents. It does not disallow `/api/`. It disallows booking, order and account pages, among them `/ordine/` and `/il-mio-account`, and `/cdn-cgi/`.
- **Terms** (<https://www.thespacecinema.it/legale/termini-e-condizioni>, section "Contenuti di questo sito Web"): the information and material on the site, including texts, images, photographs and the organization of the information, belong to The Space Cinema 1 S.p.A. The terms say: "Tale materiale non può essere copiato, riprodotto, ripubblicato, trasmesso o distribuito in qualunque forma, anche solo parzialmente, senza l'autorizzazione di The Space Cinema 1 S.p.A." In English: this material may not be copied, reproduced, republished, transmitted or distributed in any form, even in part, without the authorization of The Space Cinema 1 S.p.A. Using the site is conditional on accepting the terms. No exception for personal or non-commercial use was found.
- **Not covered:** no clause naming bots, scraping, the API or the guest token was found.
- **Also observed:** the site is served through Cloudflare, which sets its bot management cookie (`__cf_bm`).

**Result of the check:** CinePosto would copy and republish showtimes, descriptions and posters, which this clause forbids without authorization. `robots.txt` does not give that authorization. This is a reading of the terms by a non-lawyer, not legal advice.

**Owner decision (2026-11-27):** build the connector anyway, for a personal project that is not made public. This does not change the result of the check: the terms still do not allow this use, and the owner accepts that risk. It is an exception to NFR-07 for this source only. The rule against circumventing anti-bot protections still applies. Conditions:

- Personal use only. The collected data is not published or shared, and a deployment that includes this source must not be reachable by other people.
- The connector only calls the JSON API, keeping the session cookies that the site sets. It has no browser fallback and no fingerprint spoofing, and it sends no User-Agent or Referer that imitates a browser or the site itself.
- Few requests: for each venue and run, one guest session request and one request per day of the window, with a pause between them and no retries.
- The first failed or refused request ends the run for that venue. No other way around it is tried.
- Development and tests use synthetic fixtures only.

### Other cinema websites

Checked on 2026-11-28: the sources of two existing connectors (Clarici and UCI) and of the venues still to be added. This is a reading by a non-lawyer, not legal advice.

How: a web search to find legal pages, then requests for `robots.txt` files, sitemaps (lists of page addresses), legal pages and one static script of the Clarici site. No API endpoint, home page or showtime page was requested. The requests used the default User-Agent of curl. The only second attempt followed a failed TLS handshake. Where noted, the maintainer supplied a text copied from a browser. Cookie policies were not reviewed.

Meaning of the results:

- **No restriction found:** the text read has no clause on reusing the content of the site or on automated access. This is not an authorization: texts and images can still be protected by copyright.
- **No terms of use found:** no terms of use were found or supplied. The other pages read have no such clause. This does not mean that no terms exist, and it is not an authorization.
- **Not checked:** nothing can be concluded yet.
- **Not cleared:** the source must not be treated as acceptable under NFR-07.

| Source | `robots.txt` | Legal text read | Result |
|---|---|---|---|
| Zenith (`cinemazenith.it`) | Allows everything | [Terms](https://cinemazenith.it/termini-e-condizioni/), updated 2026-01-01: online booking and purchase | No restriction found |
| PostModernissimo (`postmodernissimo.com`) | No rule | [Terms](https://www.postmodernissimo.com/termini-e-condizioni), updated 2025-01-13: tickets, conduct, privacy, liability | No restriction found |
| Clarici (`cinemaclarici.it`, Politeama and Supercinema) | Disallows only `/kubrick/` | [Online purchase terms](https://www.cinemaclarici.it/condizioni-acquisti) | No restriction found |
| Cinema Esperia (`cinemaesperiabastia.it`) | Allows everything | Privacy statement only: the page sitemap lists no terms page | No terms of use found |
| Concordia (`cineconcordia.it`) | Allows everything | Privacy policy only: the page sitemap lists no terms page | No terms of use found |
| Nuovo Cinema Castello (`nuovocinemacastello.it`) | Disallows only `/wp-admin/` | [Terms](https://www.nuovocinemacastello.it/termini-e-condizioni/), updated 2026-01-01: online booking and purchase | No restriction found |
| Nido dell'Aquila (`cinemanidodellaquila.it`) | Allows everything | Privacy policy only: the page sitemap lists no terms page | No terms of use found |
| Ridotto, Assisi (`16noniassisi.it`) | Allows everything | Privacy and cookie page only: the page sitemap lists no terms page | No terms of use found |
| Metropolis (`cinemametropolis.it`) | Allows everything | Privacy policy only: the page sitemap lists no terms page | No terms of use found |
| Astra, Gubbio (`cinemaastra.com`) | Allows everything | None: the page sitemap lists no legal page | No terms of use found |
| Sala Frau (`cinemasalafrau.it`) | Allows everything | None: the page sitemap lists no legal page | No terms of use found |
| Nuovo Cinema Caporali (`nuovocinemacaporali.it`) | Allows everything | None | Not checked: listed without showtimes |
| Politeama Lucioli (`cinemapoliteamaterni.it`) | None (404) | Privacy policy only, supplied by the maintainer | No terms of use found |
| Monicelli (`cinemanarni.com`) | Disallows only `/wordpress/wp-admin/` | None: there is no sitemap, and the home page saved by the Python project links no legal page | No terms of use found |
| Multisala Corso (`cinetusciavillage.it`) | Disallows only technical paths, and asks for 10 s between requests (`Crawl-delay: 10`) | None: the sitemap lists no legal page; the footer says "Copyright© 2026" | No terms of use found |
| Sala Pegasus (`cinemasalapegasus.it`) | Allows everything | Privacy policy and cookie policy only | No terms of use found |
| Ed Lewis (`comune.montone.pg.it`, events of the town council) | Disallows only technical paths, and every path to `PerplexityBot` | Legal notes (`/note-legali`) | Contents under CC BY 4.0: reuse is allowed with attribution. Each showing links its event page; the credit to the town council must also be on the public site |
| Astra San Giustino (`astrazioni.net`) | Disallows only technical paths, and asks for 10 s between requests (`Crawl-delay: 10`) | None: no legal page in the sitemap or in the pages saved by the Python project | No terms of use found |
| CineMap (`cinemap.it`, the only source of Don Bosco) | Disallows `/api/` and some app paths; programme pages allowed | Privacy policy and cookie policy; the footer says "Tutti i diritti riservati" | No terms of use found. The privacy policy names an anti-bot protection (Vercel), which answers 403 to the default User-Agent of curl, not to the one of the project. Used for personal use only: see below |
| Cinegatti (`cinegatti.it`, 3 venues) | Not read | None | Not checked: listed without showtimes |
| UCI (`ucicinemas.it` and its backend) | Website: disallows 3 technical paths. Backend: allows everything | Only the index of the `Regolamenti` page, supplied by the maintainer | Not cleared |

- **Zenith and PostModernissimo:** both texts were read in full.
- **Clarici:** the page is drawn by JavaScript, so its text was taken from the static script of the site, which was downloaded and not run. The text was searched for wording on intellectual property, copyright, reproduction, automated access and prohibitions, and was not read in full. The prohibitions found are about conduct in the cinema. `robots.txt` does not disallow `/backend/`, which the connector reads. Nothing else in the script was used.
- **Concordia, Castello, Nido dell'Aquila, Ridotto, Metropolis, Astra, Sala Frau and Caporali (2026-12-14):** only `robots.txt`, the sitemaps and the legal pages were requested, with the default User-Agent of curl. The terms of Castello were read in full: they are those of Zenith, which runs the cinema. The privacy pages were searched for wording on intellectual property, copyright, reproduction, automated access and prohibitions. The footer of the Ridotto page reserves all rights ("Tutti i diritti riservati"), which is not a clause on automated access.
- **Monicelli, Multisala Corso and Sala Pegasus (2026-12-15):** only `robots.txt`, the sitemaps and the privacy policy of Sala Pegasus were requested, with the default User-Agent of curl. The privacy policy was searched for wording on intellectual property, copyright, reproduction, automated access and prohibitions, and has none. The legal links of the home pages were looked for in the copies saved by the Python project, not on the live sites. The connector of Multisala Corso waits 10 s between requests, as its `robots.txt` asks.
- **Ed Lewis, Astra San Giustino and CineMap (2026-12-15):** `robots.txt`, the sitemaps and the legal pages were requested; CineMap with the User-Agent of the project, because it refuses the one of curl. The events page of Montone and the programme page of Astra were read once, to see whether they have data: Montone had three showings in December, Astra none. Don Bosco (Gualdo Tadino) has no source of its own: CineMap is an aggregator that reserves all rights and declares an anti-bot protection, so the decision on it is left to the maintainer.

**Owner decision (2026-12-15): Don Bosco runs live for personal use only.** Its showtimes are read from CineMap. The conditions of the decision of 2026-11-28 apply: personal use only, so a site that shows these showtimes must not be reachable by other people; a User-Agent that identifies the project; a pause between requests; each showing links its film page on CineMap; and the scraper stops for the venue when CineMap refuses a request, never trying to pass its protection. Before the site is published, either CineMap or the cinema authorizes the use, or the showtimes of Don Bosco are deleted and its connector stops.
- **Caporali:** after `robots.txt` the server broke the TLS handshake, again in a second attempt, so its list of pages was not read. Its connector waits for the check.
- **Cinema Esperia (2026-12-14):** the venue is open. The home page saved by the Python project of the maintainer on 2026-12-03 lists five films.
- **Cinema Esperia:** the sitemap lists a page named `chiusura-cinema` ("cinema closure"), which was not opened. Check that the venue is open before building its connector.
- **Politeama Lucioli:** `sitemap.xml` answers 404 too. The search found only a cookie policy hosted by iubenda, and the matching iubenda address for terms answers 404. The maintainer then supplied the short version of the privacy policy of the site (iubenda, last updated 2026-07-08): it has no clause on reusing the content or on automated access. No terms of use were supplied. The check did not request the home page, so whether it links another legal page is still to be confirmed.
- **Cinegatti and Caporali (2026-12-15):** the two websites are on the same server. The maintainer could open both in a browser. A first request of curl was answered, and then every connection from the same computer failed, also with other programs and with a browser. This looks like a protection that blocks the address after an automated request, which was not proven. No other request was made. The legal pages were not read.
- **Cinegatti:** `robots.txt` redirects to `www.cinegatti.it`, where the TLS handshake failed twice with curl. The browser of the maintainer could not reach the site either (2026-11-28). Search results show pages of that site, but they can be old. NFR-07 asks for the check before a source is added, so it stays open.
- **UCI:** the search and the sitemap showed no terms for the use of the website. The `Regolamenti` page redirects to Queue-it, a virtual waiting room service. The client kept no cookies, so the redirects looped, and the check stopped there. The maintainer then supplied the text of that page: an index of documents (among them the online purchase conditions, the rules for spectators, the myUCI programme and prize competitions). The documents themselves were not read, and the index names no terms for the use of the website. Reading them would not remove the following objection. The legacy documentation gives the reason for using the backend (scraper `architecture.md`): "il sito `ucicinemas.it` è protetto da Cloudflare WAF; il backend Cloud Run non lo è" (the website is protected by the Cloudflare web application firewall, the backend is not). NFR-07 does not allow circumventing anti-bot protections.

**Owner decisions (2026-11-28).** They do not change the results of the checks.

- **UCI:** the connector, its tests and its synthetic fixtures stay. UCI is not cleared and must not run in live mode. The scraper enforces it: live mode needs the list of cinemas in `SCRAPER_CINEMAS` and always refuses UCI.
- **Zenith, PostModernissimo, Politeama Lucioli and Cinema Esperia:** their connectors go ahead, and the owner accepts what the checks leave open. Conditions:
  - Personal use only.
  - Requests carry a User-Agent that identifies the project, never one that imitates a browser, and have a pause between them.
  - Each showing links back to its source.
  - No bypass of anti-bot protections: if a site blocks or refuses a request, the scraper stops for that venue.
  - Development and tests use synthetic fixtures only.
  - Before the Cinema Esperia connector is built, check that the venue is open.
- **Cinegatti:** no decision. Its connector waits for the check.

**Owner decision (2026-12-14): the site will be public.** It does not change the results of the checks.

- **The Space Corciano, The Space Terni and UCI Perugia:** the public site lists them and shows them on the map with a link to their own website, without showtimes, until an authorization exists. Their collected data must never be in the public database. The scraper enforces it: live mode refuses the three cinemas and deletes the showings stored for them. This replaces the decision of 2026-11-27 to run The Space for personal use.
- **Zenith, PostModernissimo, Politeama Lucioli and Cinema Esperia:** the condition "personal use only" above conflicts with a public site. It must be reviewed before the site is published.
- **TMDB:** its terms must be read again for a public site before it is published.
- **Every other cinema:** its terms are checked before its connector is built.

**Owner decision (2026-12-15): The Space runs live again.** The owner asked to collect the showtimes of The Space Corciano and The Space Terni. This replaces the decision of 2026-12-14 for The Space, and the decision of 2026-11-27 applies again, with its conditions: personal use only, so a site that shows these showtimes must not be reachable by other people, and the result of the check does not change. Before the site is published, either The Space authorizes the use or its showtimes are deleted and its connector stops. UCI stays refused: its connector reads a backend because the website is protected against automated clients, which NFR-07 does not allow.

**Owner decision (2026-12-15): Cinegatti (Méliès, Sant'Angelo, Carpine) and Caporali are only listed.** The site shows them on the list and on the map with a link to their own website, without showtimes. They have no connector: NFR-07 does not allow circumventing anti-bot protections, and their terms were not read. This replaces "no decision" above for Cinegatti. A connector can be built if the operators authorize it.

### Review for the public site (2026-12-16)

The owner asked to check again, before the site is published, the sources used for personal use only and the TMDB terms. This is a reading by a non-lawyer, not legal advice.

How: the public pages below were read with a web fetch tool, and the HTML of the terms page of The Space once with curl, to read the text of its "Condizioni di utilizzo", which the page shows in a collapsed block. Only `robots.txt` files, sitemaps, legal pages and the home page of Politeama Lucioli (for its legal links) were requested. No API, programme or showtime page was requested, and no form was sent.

**TMDB.** Read: the API Terms of Use (<https://www.themoviedb.org/api-terms-of-use>, last updated on 2023-10-20, unchanged), the Terms of Use of the website (<https://www.themoviedb.org/terms-of-use>, last updated on 2024-05-10, read for the first time), the logos and attribution page, and the developer FAQ and "image basics" pages (2025-10).

- **Commercial use.** The API terms do not allow any commercial use without a written agreement, and among the commercial uses they list using TMDB content "on or in connection with a "destination" website", with no mention of revenue. TMDB decides alone whether a use is commercial. The FAQ defines a project as commercial "if the primary purpose is to create revenue for the benefit of the owner", and says the API is free for non-commercial use with attribution. A free public site without advertising and without revenue fits the FAQ, but the clause on destination websites can be read against it. Written confirmation from TMDB (sales@themoviedb.org, named in the FAQ) would settle it.
- **The website terms** make the site and its services available "only for personal, non-commercial use", and repeat the clause on destination websites for the materials of the site. They are about the website; the use of the API is governed by the API terms.
- **Caching:** at most 6 months for any information from TMDB, and everything must be purged if the license ends. Unchanged: CinePosto keeps a lookup for 150 days.
- **Attribution:** the TMDB logo, less prominent than the logo of the application, and the notice. The FAQ asks for it in an "About" or "Credits" section and gives shorter wording ("This product uses the TMDB API but is not endorsed or certified by TMDB."). CinePosto shows the logo in the footer of every page, and the sources page names TMDB. On the English pages the notice has the words of the terms; on the Italian pages it is a translation (owner decision of 2026-12-17). The terms give only the English wording, so whether a translation is enough is to be asked together with the other questions to TMDB.
- **Images:** the terms forbid using TMDB as an image host for advertising and making derivatives of TMDB content. The FAQ says that TMDB does not claim ownership of the images. Nothing is said on hotlinking or on the rights of the studios that own posters and backdrops. Until 2026-12-17 CinePosto linked the images on `image.tmdb.org`; since then it keeps copies of them (see the owner decision on images below). Posters from TMDB follow the same conditions as backdrops.
- **Also found:** CineMap says in its privacy and cookie policies that its posters come from TMDB, so the posters of Don Bosco can be TMDB images.

**Result for TMDB:** cleared for non-commercial use, as before. For a public site the use is non-commercial by the definition of the FAQ, but the clause on destination websites leaves a doubt that only TMDB can remove. Showing TMDB posters does not change this.

**Cinema websites.** The results of 2026-11-28 do not change.

| Source | Checked on 2026-12-16 | Result |
|---|---|---|
| The Space (`thespacecinema.it`) | `robots.txt` unchanged. The "Condizioni di utilizzo" have the same clause as on 2026-11-27: content "non può essere copiato, riprodotto, ripubblicato, trasmesso o distribuito [...] senza l'autorizzazione di The Space Cinema 1 S.p.A." No clause on bots or automated access | Not cleared |
| CineMap (`cinemap.it`, Don Bosco) | `robots.txt` unchanged: `/api/`, `/admin/` and app paths disallowed. No terms page (`/termini-e-condizioni` and `/terms` answer 404). Privacy policy (updated 2026-11-15): hosting and "protezione anti-bot" by Vercel. Footer: "Tutti i diritti riservati" | No terms of use found; anti-bot protection declared |
| Zenith (`cinemazenith.it`) | `robots.txt` allows everything. Terms updated 2026-01-01, unchanged: booking and payment only | No restriction found |
| PostModernissimo (`postmodernissimo.com`) | `robots.txt` has no rule. Terms updated 2025-01-13, unchanged. The only rule on recording is about filming during the screenings | No restriction found |
| Politeama Lucioli (`cinemapoliteamaterni.it`) | `robots.txt` answers 404. The home page links only a privacy policy and a cookie policy (iubenda), with "© 2022 - Lucioli Fernando s.r.l. \| Tutti i diritti riservati." The open point of 2026-11-28 is closed: the home page links no other legal page | No terms of use found |
| Cinema Esperia (`cinemaesperiabastia.it`) | `robots.txt` allows everything. The page sitemap (2026-11-11) lists no terms page; it still lists `chiusura-cinema`, not opened (the venue was open on 2026-12-14) | No terms of use found |

**What remains before the site is published.** These are decisions of the owner.

- **The Space and Don Bosco:** as decided on 2026-12-15, an authorization from The Space, and from CineMap or the cinema, or their showtimes are deleted and their connectors stop.
- **Zenith, PostModernissimo, Politeama Lucioli and Cinema Esperia:** no clause forbids the use, and "personal use only" was a condition set by the owner on 2026-11-28. Lifting it is a decision of the owner. Showtimes are facts; descriptions and posters are protected by copyright, and Politeama Lucioli reserves all rights on its site. Each showing links back to its source.
- **TMDB:** keep the current use and its attribution, and either accept the doubt on destination websites or ask TMDB for written confirmation before publishing.

**Owner decision (2026-12-16): TMDB posters.** The owner asked to show the TMDB poster of a film when the poster of the cinemas is missing, small (lower than 600 pixels) or not upright, and so accepts the doubt on destination websites above. The poster comes from the same search as the backdrop, with no other request. It is stored apart from the poster of the cinemas, which stays and is never replaced (NFR-13), it expires with the lookup after 150 days, and it is linked on `image.tmdb.org`, not copied. The attribution does not change.

**Trailers: TMDB and YouTube checked on 2026-12-16.** Read: the TMDB API Terms of Use and logos and attribution page (as above), the YouTube API Services Terms of Service, the YouTube API Services Developer Policies (in part) and the YouTube help page on embedding videos and the privacy-enhanced mode. Not read: the TMDB website terms on videos, the Required Minimum Functionality page of YouTube (minimum size of the player) and the YouTube branding guidelines. This is a reading by a non-lawyer, not legal advice.

- **TMDB.** The list of videos of a film is TMDB content: the same conditions as the backdrop (non-commercial use, at most 6 months of caching, attribution). The terms say nothing on trailers or embedded players.
- **YouTube.** The embedded player, also of `youtube-nocookie.com`, is one of the YouTube API Services: their terms and policies apply. Among them: do not alter, cover or hide the player and its YouTube marks; ask nothing more than pressing play; data from YouTube is kept at most 30 days unless refreshed; the privacy policy of the site must say that it uses YouTube API Services, link the Google privacy policy, and the terms of the site must point to the YouTube terms; in the EU, the Google EU user consent policy applies. The privacy-enhanced mode keeps views out of the personalization of YouTube and of its ads; the help page does not say that the player sets no cookie once the video plays.
- **Whether a plain embed needs a Google API project** is not settled by the pages read.

**Owner decision (2026-12-17): images served by CinePosto.** The pages loaded the posters and backdrops from the sites they come from (`image.tmdb.org` and the websites of the cinemas), so every visit sent the address of the visitor to those sites. The owner asked to serve them from CinePosto. The scraper downloads the images of the films that have showings and keeps them in the database as they are: no resizing or re-encoding, which the TMDB terms could count as a derivative. Only JPEG, PNG, GIF, WebP and AVIF files of at most 5 MB are kept, recognised from their bytes. A copy is downloaded again after 90 days and deleted after 180 days or when no film uses it, within the 6 months of caching of the TMDB terms. The Api gives only the key of a copy (its SHA-256), never the address it comes from, and the site serves it at `/immagini/{key}`. The images of the facts-only sources (The Space, UCI, CineMap) are never downloaded, also when an address stored before the decision of 2026-12-16 is still in the database: those films show the TMDB poster or the placeholder. Copying the images of the cinemas instead of linking them is a different use, to review with the conditions "personal use only" before the publication.

**Owner decision (2026-12-16): trailers.** The owner asked for the trailer as in the brief, with a notice. The film page loads nothing from YouTube until the visitor presses "Riproduci il trailer": then the script puts the player of `youtube-nocookie.com` in the page. Under the button the page says that the video is loaded from YouTube only then, with links to the YouTube terms and to the Google privacy policy. The YouTube video id comes from TMDB (an Italian trailer before an English one) and is checked again on every daily update; one that TMDB no longer has is deleted at once, and one not confirmed for 30 days is deleted even without a token. The privacy policy and the terms of the site, which must name YouTube, are part of the legal pages of the publication phase.

**Owner decision (2026-12-24): TMDB synopses.** The owner asked to show the TMDB synopsis of a film when no cinema gives one, as for films of UCI, whose descriptions are not stored (see the decision below). The synopsis is the `overview`, in Italian, of the film found by the trailer search, with no other request. It is stored apart from the synopsis of the cinemas (`CatalogueDescription`), which it never replaces (NFR-13), is replaced on every check of the trailer and deleted with the trailer when it is not confirmed for 30 days, within the 6 months of the TMDB terms. The film page shows it only when no cinema describes the film, with the note "Trama da TMDB" under it; the home page, the meta description, the structured data and the reminders use only the synopsis of the cinemas.

**Owner decision (2026-12-16): The Space, UCI and Don Bosco on the public site, facts only.** The owner publishes the site as a non-commercial portfolio project and wants every cinema with a connector on it. The showtimes of The Space Corciano, The Space Terni, UCI Perugia and Don Bosco (read from CineMap) are published, and the owner accepts the risk. This does not change the results of the checks: the terms of The Space forbid republishing its content without authorization, UCI is not cleared and its connector reads an undocumented backend that the legacy project used because the website is protected, and CineMap reserves all rights. It replaces, for these four cinemas, the condition "personal use only" of the decisions of 2026-11-27, 2026-11-28 and 2026-12-15, and the refusal of UCI in live mode. Conditions:
- Facts only: title, day, time, screen, language, duration, director, genres and the link to the page of the source. Their descriptions, posters and backdrops are not stored, and their images are never downloaded; the posters and backdrops shown come from TMDB.
- The sources page names these cinemas, says that only facts are published, and offers removal on request. A cinema that asks is removed: its connector stops and the next run deletes its showtimes.
- The other conditions stay: a User-Agent that identifies the project, a pause between requests, the first refused request ends the run for that venue, no bypass of anti-bot protections, synthetic fixtures in tests.
- The authorizations can still be asked; an answer is recorded here.
- Zenith, PostModernissimo, Politeama Lucioli and Cinema Esperia are not part of this decision.

**Owner decision (2026-12-17): cinema logos.** The owner asked for the logo of every cinema in its round on the lists, the pages and the map. The logos were saved on 2026-12-17 in `web/assets/cinemas/` as published by the cinemas, unchanged, and are served by the site; each one is shown on a fixed ground (white for a dark logo, black for a light one) so that it stays visible in both themes. The icon or symbol of a cinema is used where it has one, because a whole logo with its name is not readable in a round of 48 pixels. A logo names the cinema it belongs to, next to its name. Sources:

| Cinema | File | Source |
|---|---|---|
| Multiplex Politeama Clarici, Multisala Supercinema Clarici | `clarici.png` | <https://www.cinemaclarici.it/apple-touch-icon.png> |
| Cinema Zenith | `cinema-zenith.png` | <https://cinemazenith.it/wp-content/uploads/2025/10/Ico_ZEN.png> |
| PostModernissimo | `postmodernissimo.svg` | <https://www.postmodernissimo.com/assets/brands/postmodernissimo.svg> |
| Cinema Metropolis | `cinema-metropolis.png` | <https://www.cinemametropolis.it/wp-content/themes/postmetro/favicons/apple-touch-icon-152x152.png> |
| Cinema Esperia | `cinema-esperia.png` | <https://www.cinemaesperiabastia.it/wp-content/themes/esperia/favicons/apple-touch-icon-144x144.png> |
| Cinema Astra (Gubbio) | `cinema-astra-gubbio.png` | <https://www.cinemaastra.com/wp-content/uploads/2024/03/cropped-Logo-nero-png.png> |
| Cinema Sala Frau | `cinema-sala-frau.png` | <https://cinemasalafrau.it/wp-content/uploads/2022/02/logo-sala-frau.png> |
| Nuovo Cinema Castello | `nuovo-cinema-castello.svg` | <https://www.nuovocinemacastello.it/wp-content/uploads/2025/12/NCC_logo-1.svg> |
| Cinéma Sala Pegasus | `cinema-sala-pegasus.svg` | <https://cinemasalapegasus.it/wp-content/uploads/2020/06/icona.svg> (saved on 2026-12-17) |
| Cityplex Politeama Lucioli | `politeama-lucioli.svg` | <https://www.cinemapoliteamaterni.it/img/cinema%20politeama%20terni%20-%20favicon.svg> (saved on 2026-12-17) |
| Cinema Teatro Concordia | `cinema-teatro-concordia.png` | <https://www.cineconcordia.it/wp-content/uploads/2018/06/cropped-newfavicon-270x270.png> (saved on 2026-12-17) |
| Cinema Nido dell'Aquila | `cinema-nido-dell-aquila.png` | <https://www.cinemanidodellaquila.it/wp-content/uploads/2018/12/cropped-favicon-1-270x270.png> (saved on 2026-12-17) |
| Cinema Méliès, Sant'Angelo, Nuovo Cinema Carpine (Cinegatti) | `cinegatti.png` | <https://www.cinegatti.it/wp-content/uploads/2026/09/cropped-favicon-270x270.png> (saved on 2026-12-17) |

Cinéma Sala Pegasus and Cityplex Politeama Lucioli had their initials at first, because their whole logos are long names; on the owner's request they now have the icon of their websites. The other cinemas keep their initials: Multisala Corso (its website shows only the logo of the CineTuscia Village group), Cinema al Ridotto and Nuovo Cinema Caporali (only a social image), Cinema Mario Monicelli (its website shows a photograph of Mario Monicelli, not a logo), Cinema Sala Ed Lewis, Cinema Teatro Astra San Giustino and Don Bosco. The three Cinegatti cinemas have the cat of the group, on the owner's request (owner decision of 2026-12-17): the logo of Sant'Angelo is its long name. They stay independent cinemas in the data. UCI and The Space keep their chain logo. The logos are marks of the cinemas: for Zenith, PostModernissimo and Cinema Esperia their use is part of the review of the conditions "personal use only" before the publication, and a cinema that asks gets its initials back.
