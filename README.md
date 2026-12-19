<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/cineposto_logo_v2.svg">
    <img src="brand/cineposto_logo_v2_light.svg" alt="CinePosto" width="600">
  </picture>
</h1>

Scraper, API, and web app for Umbria cinema showtimes (.NET + Azure).

## Overview

CinePosto collects cinema schedules in Umbria and exposes them
through an API with a web frontend.

TODO: add a one-paragraph project summary once the scope is final.

## Project status

Early stage. The Domain, fifteen cinema connectors for twenty-two cinemas (four more
are only listed, with a link to their website), a
minimal Scraper, a minimal API and a web frontend exist,
and the whole system runs locally with Docker. The Azure deployment does not
exist yet.

- [x] Repository structure
- [x] Domain model (scraped models, title normalization, persistence abstractions)
- [x] First cinema connector (Clarici: Politeama and Supercinema in Foligno)
- [x] Second cinema connector (UCI; facts only)
- [x] Third cinema connector (The Space, Corciano and Terni; facts only)
- [x] Fourth cinema connector (websites that mark up their showtimes with schema.org: Zenith, Esperia, Concordia, Castello, Nido dell'Aquila, Ridotto)
- [x] Connectors for single websites: Metropolis in Umbertide, Astra in Gubbio, Sala Frau in Spoleto, PostModernissimo in Perugia, Politeama Lucioli in Terni, Monicelli in Narni, Multisala Corso in Orvieto, Sala Pegasus in Spoleto, Ed Lewis in Montone, Astra in San Giustino
- [x] Don Bosco in Gualdo Tadino, read from the aggregator CineMap (facts only)
- [x] Film backdrops from TMDB (optional: needs a token)
- [x] Poster sizes: of two posters of one film, the one with the shape of a poster is shown
- [x] Scraper (minimal: runs the connectors and stores the result in SQLite)
- [x] API (minimal: cinemas, films, showings, health, admin dataset info)
- [x] Local run with Docker Compose and a smoke test
- [x] Web app (`src/CinePosto.Web`: pages drawn on the server at real addresses, reading the API; Italian and English)
- [ ] Azure deployment (Bicep + GitHub Actions) — TODO

## Architecture

TODO: describe the layers (Domain, Infrastructure, Connectors,
Scraper, Api, Web) once implemented.

```mermaid
%% TODO: replace with the real architecture diagram
flowchart LR
    subgraph Sources
        C[Cinema websites / feeds]
    end
    subgraph App
        X[Connectors] --> Y[Scraper] --> Z[API] --> W[Web]
    end
    C --> X
```

## Repository structure

```text
brand/    # official logo files; web/ holds identical copies of the ones it serves
src/      # .NET projects: Domain, Infrastructure, Connectors, Scraper, Api, Web (the pages)
web/      # files of the pages: CSS, JavaScript, texts in web/i18n (it, en), tests in web/tests
tests/    # automated tests with saved fixtures (no live network)
docs/     # analysis, UX, and architecture notes
infra/    # Bicep files for Azure deployment — TODO
scripts/  # local smoke test (smoke.sh, smoke.ps1)
.github/  # GitHub Actions workflows and templates
docker-compose.yml, .env.example   # local run with Docker
```

See `AGENTS.md` for working rules (branches, commits, tests, secrets).

## Getting started

Prerequisites: the .NET SDK pinned in `global.json` (10.0.300), Docker with
the Compose plugin to run the system locally, and Node.js 22 or later to run
the frontend tests (no package is installed).

```bash
dotnet build
dotnet test
node --test "web/tests/*.test.mjs"    # frontend unit tests
```

Each project has a `packages.lock.json` with the exact version and hash of
every package it uses, direct and transitive. CI and the Docker images restore
with `--locked-mode`, so they fail if a package changes without its lock file.
After changing a `PackageReference`, run `dotnet restore` and commit the lock
files that changed with it.

To run without Docker, start the API, then the web app with the address of
the API and the absolute path of the `web` folder (`dotnet run` starts in the
project folder, so a relative path is not found):

```bash
ADMIN_TOKEN=... dotnet run --project src/CinePosto.Api --urls http://127.0.0.1:5080
CINEPOSTO_API_BASE_URL=http://127.0.0.1:5080 WEB_ROOT="$PWD/web" dotnet run --project src/CinePosto.Web --urls http://127.0.0.1:5000
```

Configuration uses environment variables. Production secrets live
in Azure Key Vault. Never commit secrets to the repo.

## Running locally with Docker

This runs the API and the scraper in containers on your machine. Nothing
is deployed to Azure. You need Docker with the Compose plugin
(`docker compose version`).

1. **Configure.** Copy the template and set the admin token. There is no
   default token, and the API refuses to start without one (at least 16
   characters). `.env` is ignored by git.

   ```bash
   cp .env.example .env          # PowerShell: Copy-Item .env.example .env
   openssl rand -hex 32          # put the output in ADMIN_TOKEN=
   ```

2. **Start the API and the web app.** The images are built the first time.

   ```bash
   docker compose up -d --build
   curl http://localhost:8080/health      # the web app: Healthy
   curl http://127.0.0.1:8081/health      # the API: Healthy
   ```

3. **Fill the database.** The scraper runs once and exits. The default
   mode, `SCRAPER_MODE=fixtures`, reads saved responses from
   `tests/CinePosto.Connectors.Tests/Golden` (mounted read-only) and never
   uses the network. It reads one saved case per source:
   `SCRAPER_CLARICI_FIXTURES_CASE`, `SCRAPER_UCI_FIXTURES_CASE`,
   `SCRAPER_THESPACE_FIXTURES_CASE` (a folder with one case per venue),
   `SCRAPER_PAGES_FIXTURES_CASE` (the pages of the other cinemas) and
   `SCRAPER_TMDB_FIXTURES_CASE` (film backdrops, no token needed). The days of
   the run come from the Clarici case, and the cinema cases cover the same days.
   The database is created or migrated automatically.

   ```bash
   docker compose run --rm scraper
   ```

4. **Open the web app.** Go to <http://localhost:8080> (the port is `WEB_PORT`).
   The pages are drawn by the web app at real addresses (`/`, `/film`,
   `/film/{slug}`, `/cinema`, `/cinema?vista=mappa`, `/cinema/{slug}`,
   `/cinema/{region}/{province}/{city}`, `/cerca?q=`), and an unknown one is a real 404. The web app reads the API
   inside the Compose network and forwards to it the read-only catalog requests
   of the pages (`/api/v1/cinemas`, `films`, `showings`, `calendar`), never the
   admin endpoint. Every page is drawn on the server; the scripts only keep the
   start times right while a page stays open, turn the hero, draw the map and
   ask `/cerca?handler=suggest` for the first films, cities and cinemas of the search box. The list
   of cinemas is filtered and paged by the API (`/api/v1/cinemas/search`). At the first visit the pages are
   in the language of the browser, if it is Italian or English, else in Italian; the language,
   theme and area chosen in the header, and the cinemas followed with "Segui"
   on the home, are kept in cookies for a year. There is one area for the whole
   site: a city and a distance (15, 30 or 50 km), or all of Umbria. Home, films,
   film and cinemas show only what is in it, and every count names it; the
   address never carries it. Until something is chosen, the area is 30 km around
   the largest city of the region (Perugia), and the pages say so. The home also
   shows what starts within two hours within 15 km. "Usa la mia posizione", in
   the location panel, first explains why, then asks the browser for the
   position; the server turns it into the nearest city with cinemas and keeps
   only that city, never the position. Distances are measured from the middle
   of the cinemas of the city and computed by the API
   (`/api/v1/cinemas?lat=&lon=`). The footer links four server-drawn pages:
   `/come-funziona`, `/segnala-un-errore`, `/informazioni-sui-dati` and
   `/privacy-e-cookie` (a draft to complete before publishing). The pages tell search
   engines not to index them (`CINEPOSTO_ALLOW_INDEXING`). The fonts are served
   by the app itself (`web/assets/fonts`, SIL Open Font License), so no font
   service is called.

   The site can be installed as an app. `/manifest.webmanifest` is drawn by the
   server in the language of the visitor, and the icons in `web/assets/icons` are
   made from `brand/icon_app.svg`. The service worker (`web/sw.js`) keeps a copy
   of the files, of the film images and of the pages opened today, never of the
   searches. With a connection pages and files always come from the network.
   Without one, a page saved today is shown with a notice that says when it was
   saved; any other address shows `/senza-rete`. Browsers run service workers only
   over HTTPS, or on `localhost`. A new script, style or font must be added to
   `PRECACHE` in `web/sw.js`: a test checks it.

   The map (`/cinema?vista=mappa`) is drawn by Leaflet, also served by the app
   (`web/vendor`). Only its images come from outside: the browser asks them from
   the public server of OpenStreetMap, under its
   [tile usage policy](https://operations.osmfoundation.org/policies/tiles/)
   (visible credits, a valid `Referer`, the browser cache, no prefetching and no
   bulk download). `CINEPOSTO_MAP_TILE_URL` names another server that draws
   OpenStreetMap data. When the images do not load, the list still works.

   Every answer of the site carries security headers
   (`src/CinePosto.Web/SecurityHeaders.cs`): a content security policy that
   allows only the files of the site, the map tiles, the YouTube player of the
   trailers and the reminder form to Google Calendar; no framing by other sites;
   no camera, microphone or payments; and HTTPS for a year, which browsers apply
   only once the site is served over HTTPS. A page that needs another source
   needs it added there.

   Each address (IP) may ask a limited number of requests
   (`src/CinePosto.Web/RequestLimits.cs`): 60 pages at once, then one a second,
   with separate buckets for the suggestions of the search and the map, for the
   images of the films and for the form of the preferences. Past the limit the
   site answers 429 with `Retry-After` and a page "Troppe richieste". Static files
   and `/health` are not counted. Bodies are at most 16 KB.
   `CINEPOSTO_PAGE_REQUESTS_PER_MINUTE` changes the limits.

   Answers are compressed (Brotli or gzip), except images. The pages ask for
   styles, scripts and images at `/v/<version>/...` (`StaticAssets.cs`), where
   the version is a hash of the files of `web/`: those answers may be kept for a
   year, by browsers and by Cloudflare, and a release that changes any file gets
   new addresses. At their plain address the files are checked on every load.
   The service worker keeps its offline copy under the plain address.

   The position of each cinema is stored in the catalog, and the searches use
   only that. No geocoding service is called. If a new cinema ever needs one,
   use a script that runs once, under the
   [Nominatim usage policy](https://operations.osmfoundation.org/policies/nominatim/)
   (at most one request per second, an identifying `User-Agent`, saved results,
   no autocomplete).

   The saved responses are dated 2026-09-22 and 2026-09-25, which is in the
   past. The home therefore opens on the closest day that has data and shows
   a "data is out of date" notice. The days from today onwards are empty.
   Both are expected with fixtures. Posters and backdrops are placeholders
   because the fixtures point to addresses that do not exist.

5. **Or call the API directly.** It is published on this machine only
   (`127.0.0.1`, port `API_ADMIN_PORT`).

   ```bash
   curl http://127.0.0.1:8081/api/v1/cinemas
   curl http://127.0.0.1:8081/api/v1/films
   curl http://127.0.0.1:8081/api/v1/films/nebbia-sul-lago
   curl http://127.0.0.1:8081/api/v1/showings
   curl -H "X-Admin-Token: $ADMIN_TOKEN" http://127.0.0.1:8081/api/v1/admin/dataset-info
   ```

   `?date=` with today's date returns nothing for the same reason. Use a date
   from the fixtures, such as `?date=2026-09-22`.

6. **Stop.** `docker compose down` keeps the database in the `data` volume.
   `docker compose down -v` deletes it too.

Notes:

- Every `docker compose` command, including `run scraper`, needs
  `ADMIN_TOKEN` to be set, because Compose reads the whole file.
- **`SCRAPER_CINEMAS` chooses the cinemas of a run**, as slugs separated by
  commas. The data of the others stays as it is. In fixtures mode it can stay
  empty, which means all of them.
- **`SCRAPER_MODE=live` calls the real websites.** It starts only when
  `SCRAPER_CINEMAS` names the cinemas, for example `clarici-foligno`, or is `all`.
  Section 9 of `docs/01-analysis/requirements.md` records the checks and
  the owner's decisions. Before any live run, check the terms of use and
  `robots.txt` of each source, and set `SCRAPER_USER_AGENT` to a value that
  identifies you, never one that imitates a browser. The mode has no default on
  purpose.
- **The Space, UCI and Don Bosco: facts only.** Their terms do not clear the
  use: The Space forbids republishing its data without authorization, UCI was
  not cleared and is read from an undocumented backend that the legacy project
  used because the website is protected (it can change without notice), and the
  showtimes of Don Bosco come from CineMap, an aggregator that reserves all
  rights. The owner decided to publish them anyway, at the owner's risk: the
  scraper stores titles, days, times, screens and the links to the source, never
  their descriptions, posters or backdrops (`ConnectorRegistry.FactsOnly`).
  A cinema that asks to be removed loses its connector and joins the listed
  cinemas, and the next run deletes its showtimes. Section 9 of
  `docs/01-analysis/requirements.md` records the checks and the decision.
- **Failed requests are tried again in live mode** (NFR-04): up to 3
  attempts, waiting 2 and then 4 seconds, only for reads that failed for a
  passing reason (a network error, a timeout, or a status 408, 500, 502, 503 or
  504). `SCRAPER_HTTP_TIMEOUT_SECONDS` is the timeout of each attempt, body
  included; a body that is late or breaks is a failure and is not asked again in
  the same pass. A page larger than 10 MB is a failure too. A site
  that refuses a request (401, 403 or 429) gets no other request for the rest of
  the run. The cinemas that failed without any film are run once more, 5 minutes
  after the first pass, so a live run that has failures lasts at least 5 minutes
  longer. The Space is never retried (requirements, section 9).
- **Only public addresses are contacted in live mode**: a link, a redirect or an
  image address that leads to this machine, to a private network or to the
  services of a cloud platform is not followed. Proxy settings are ignored.
- **Failures are kept in the `scrape_failures` table** (FR-11): the cinema, when,
  the pass, the phase, the type of error, the address and a detail. They are
  deleted after 90 days.
- **Every cinema of the catalog is listed after a run**, also those that were
  not scraped. A cinema whose showtimes were never collected says "Orari sul
  sito del cinema" instead of "nothing today". A public database must start
  empty, so that no film of the saved responses is left in it.
- Ports, the database path and the fixtures folder are set in `.env`. Every
  variable is described in `.env.example`.

### Updating every cinema from the real websites

One command builds the images, starts the site and collects the showtimes of
all the cinemas with a connector:

```bash
bash scripts/update-cinemas.sh
powershell -ExecutionPolicy Bypass -File scripts/update-cinemas.ps1    # Windows
```

It takes a few minutes, because there is a pause between the requests. A cinema
that fails is named at the end and keeps its stored showtimes. Do not run it
more often than needed: once a day is enough.

### Updating every day

The scraper stays a job that runs once and exits; a scheduler of the system
starts the update every day. On Windows, this registers a task of the Task
Scheduler for the current user, at 06:30 by default (Docker Desktop must be
running, so the task runs only while the user is signed in, and as soon as
possible if the computer was off):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/register-daily-update.ps1 -At 06:30
powershell -ExecutionPolicy Bypass -File scripts/register-daily-update.ps1 -Remove
```

The output goes to `%LOCALAPPDATA%\CinePosto\update-cinemas.log`. On Linux or
macOS, a line of `crontab -e` does the same (write the real path of the
repository):

```text
30 6 * * * cd /path/to/cineposto-dotnet && bash scripts/update-cinemas.sh >> "$HOME/cineposto-update.log" 2>&1
```

### Failures and alerts

Every failure is kept in the `scrape_failures` table (FR-11). Each cinema also
counts the runs in a row that failed for it without any film: from 3 on, the
run writes a line `alert cinema=<slug> consecutive_failures=<n>` (FR-13), and the
admin endpoint lists the cinema. The endpoint needs the admin token and lists
the failures of the last 7 days (`days` from 1 to 90), at most 200:

```bash
curl -H "X-Admin-Token: $ADMIN_TOKEN" "http://127.0.0.1:${API_ADMIN_PORT:-8081}/api/v1/admin/failures?days=7"
```

### Film backdrops (TMDB)

In live mode the scraper can give a landscape image to the films whose cinema
sends none, and a poster to show when the poster of the cinemas is missing,
smaller than 600 pixels in height or not upright (a scene of the film). The
poster of the cinemas stays stored. It is off until `TMDB_READ_TOKEN` is set in
`.env`.

1. Create an account on themoviedb.org, then open
   <https://www.themoviedb.org/settings/api>. Ask for API access there if you do
   not have it yet, and accept the terms.
2. Copy the **API Read Access Token** (the long one, not the API Key) into
   `TMDB_READ_TOKEN=` in `.env`. It is a secret: never commit it.

After the cinemas, the scraper looks up each film that has showings, no
backdrop and no stored result, and prints one `backdrops` line. It keeps each
result, also "not found", for 150 days: the TMDB terms allow 6 months at most.
A failed lookup is not kept. A refused request (token or rate limit) ends the
lookups of that run, and no failure changes the exit code.

The TMDB API is for non-commercial use, and the web page shows the logo and the
notice that its terms ask for. Section 9 of
`docs/01-analysis/requirements.md` lists the conditions.

### Poster sizes

When a film is listed by more than one cinema, each can send another poster.
Before the films of a cinema are stored, the scraper asks for the first 64 KB of
each poster it has not measured yet, reads the width and height there (JPEG,
PNG, GIF, WebP, AVIF) and keeps them in the `poster_sizes` table, so each image
is asked once. Of two posters of one film the store keeps the one with the
shape of a poster (height 1.3 to 1.6 times the width), then the taller; a
landscape image comes last. An image that cannot be read is tried again after
30 days; a site that refuses a request is not asked again in that run. The
scraper prints one `posters` line, and no failure changes the exit code.

### Smoke test

`scripts/smoke.sh` (Linux, macOS, Git Bash, WSL) and `scripts/smoke.ps1`
(Windows PowerShell and PowerShell 7) build the images, check that the API
refuses to start without a token, start it and the web app, run the scraper on
the saved fixtures and call the main endpoints and pages with curl. They also check that a second
scraper run changes nothing and that a failing source keeps the last known
showings. They use their own Compose project and a temporary token, so they
never touch your `.env` or your data, and they remove what they create.

```bash
scripts/smoke.sh
powershell -ExecutionPolicy Bypass -File scripts\smoke.ps1   # Windows
```

A failing check prints the logs of the service involved and ends with a
specific non-zero exit code (listed at the top of each script). The smoke test
publishes the web app on port 18080 and the API on port 18081; change them with
`SMOKE_WEB_PORT` and `SMOKE_API_PORT`. CI runs it on every pull request.

### What changes on Azure

This section describes the plan. None of it is implemented yet.

- **Secrets.** `ADMIN_TOKEN` and any API key come from Azure Key Vault, not
  from `.env`. The app reads them from environment variables in both cases.
- **Database.** It stays SQLite (ADR 0005). The file is kept on an Azure
  Files share, but nobody opens it there: the Scraper copies it to its own
  disk, updates it and puts it back whole; the Api reads a local copy and
  takes the newer file every few minutes. No managed database and no new
  migrations. `CINEPOSTO_DB_SHARE_PATH` is the file on the share, in both the
  Scraper and the Api; `CINEPOSTO_DB_PATH` is then the local copy, on the disk
  of the container. `CINEPOSTO_DB_SHARE_CHECK_SECONDS` (default 300) sets how
  often the Api looks for a newer file. If the share cannot be read, the
  Scraper stops with exit code 3 instead of starting from an empty database,
  and the Api keeps serving the copy it has. Without `CINEPOSTO_DB_SHARE_PATH`
  both open `CINEPOSTO_DB_PATH` directly, as in Docker Compose.
- **Scraper.** It becomes a scheduled job (at least every 24 hours) in `live`
  mode, not a command run by hand. The fixtures mount is not used.
- **Images.** On pull requests CI builds them without pushing, on x86 and on
  Arm. On `main`, once the tests and the smoke test pass, the job
  `publish-images` pushes them to
  `ghcr.io/yonashabtetsadikburka/cineposto-{api,web,scraper}` for each
  processor, and `publish-tags` joins the two under the commit and `main`, so
  one tag runs on both. The packages must be public, so that the server pulls
  them without a password.
- **Two apps.** The web app is the only public one. The API is reached by the
  web app over the internal network, and its admin endpoint is never public.
  See ADR 0004.
- **Address of the visitor.** Behind the proxy of the platform the site sees
  the address of the proxy. `CINEPOSTO_TRUSTED_PROXIES=any` makes it read the
  address and the scheme that the proxy forwards (only the last address, the
  one the proxy adds), so that each visitor has its own request limits and the
  cookies are `Secure` over HTTPS. `any` is safe only because a container app
  can be reached through its ingress alone; elsewhere list the proxies.
  Without the setting those headers are ignored. `CINEPOSTO_PUBLIC_BASE_URL`
  must be set too: it gives the canonical links and the link to the film in
  the calendar reminders, which never use the `Host` header of the request.
- **Cloudflare.** In front of the ingress, Cloudflare is the address the
  ingress sees. `CINEPOSTO_CDN_NETWORKS`, the networks Cloudflare publishes
  (https://www.cloudflare.com/ips/), makes the site take the address before it
  in `X-Forwarded-For`, which Cloudflare added: the visitor. A request that does
  not come from those networks keeps its own address, so nobody can pass for
  another by writing the header. The ingress also accepts only those networks,
  so the site cannot be reached around Cloudflare. In Cloudflare, Rocket
  Loader, Email Obfuscation and the automatic Web Analytics stay off: they add
  scripts that the Content Security Policy blocks.
- **Network.** The platform terminates HTTPS and uses `/health` of each app as
  the health probe. `WEB_PORT` and `API_ADMIN_PORT` only change the ports
  published on your machine.
- **Infrastructure.** Everything is described in Bicep under `infra/`:
  Azure Container Apps, the share of the database, Key Vault and the
  certificate of Cloudflare. [`infra/README.md`](infra/README.md) has the
  steps of a deployment.

## Roadmap

- TODO: define milestones (first connector, API v1, web v1, Azure deploy).
- TODO: list target cinemas.

## Credits
CinePosto was originally developed as a team class project by Yonas Habtetsadik Burka, Elio Casiola, Andrea Cestelli, Emanuele Ceccariglia. 
This repository is a from-scratch rewrite in C#/.NET by Yonas Habtetsadik Burka.

## License

MIT. See [LICENSE](LICENSE).
