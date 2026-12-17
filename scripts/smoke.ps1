<#
.SYNOPSIS
    Local smoke test for the Docker setup (PowerShell twin of scripts/smoke.sh).

.DESCRIPTION
    Builds the images, checks that the api refuses to start without a token, starts the api and the web app, runs the
    scraper on the saved fixtures (no network), and then calls the main endpoints and pages with curl. Whatever happens, it removes the
    containers and the volume it created. It uses its own compose project name and an ephemeral admin token, so it
    never touches the data or the .env of a normal local run. Works in Windows PowerShell 5.1 and PowerShell 7.

    Needs: docker with the compose plugin, and curl.exe (included in Windows 10 and later).

    Exit codes:
      0  all checks passed
      10 docker, docker compose or curl is missing
      11 image build failed
      12 the api (or compose) did not refuse to start without ADMIN_TOKEN
      13 the api or the web app did not become healthy
      14 the scraper failed
      20 /health                      21 /api/v1/cinemas
      22 /api/v1/films                23 /api/v1/showings
      30 the web app or one of its files is not served
      31 the frontend tests are served by the web app (they must not ship)
      32 a page has the wrong status or content (real addresses, 404)
      33 the web app does not forward the catalog to the api, or forwards the admin endpoint
      24 admin endpoint accepted a request without the token
      25 admin endpoint rejected the right token or returned unexpected counts
      26 a second scraper run changed the data
      27 a failing source emptied the data or the scraper did not report the failure

.EXAMPLE
    ./scripts/smoke.ps1
    $env:SMOKE_WEB_PORT = 19000; $env:SMOKE_API_PORT = 19001; ./scripts/smoke.ps1
#>
[CmdletBinding()]
param()

# Native commands print progress on stderr. Keep the default so it is shown rather than turned into errors.
$ErrorActionPreference = 'Continue'

Push-Location (Join-Path $PSScriptRoot '..')

# Supercinema has nothing in the saved responses. The others share their films, so there are only 4.
$ExpectedCounts = '{"cinemas":26,"films":4,"showings":43}'
$Started = Get-Date
$script:Base = ''
# The compose service whose logs are shown when a check of Test-Data fails.
$script:Service = 'api'

# Names of the environment variables this script sets. Their original values are restored at the end, because
# `$env:` changes would otherwise stay in the caller's session.
$ManagedVariables = @(
    'COMPOSE_PROJECT_NAME', 'WEB_PORT', 'API_ADMIN_PORT', 'CINEPOSTO_ALLOW_INDEXING', 'CINEPOSTO_PUBLIC_BASE_URL', 'SCRAPER_MODE', 'SCRAPER_CINEMAS', 'SCRAPER_CLARICI_FIXTURES_CASE', 'SCRAPER_UCI_FIXTURES_CASE', 'SCRAPER_THESPACE_FIXTURES_CASE', 'SCRAPER_PAGES_FIXTURES_CASE', 'SCRAPER_TMDB_FIXTURES_CASE', 'TMDB_READ_TOKEN', 'FIXTURES_DIR',
    'CINEPOSTO_DB_PATH', 'SCRAPER_USER_AGENT', 'SCRAPER_HTTP_TIMEOUT_SECONDS', 'ADMIN_TOKEN'
)

function Write-Step([string]$Text) { Write-Host ''; Write-Host "==> $Text" }
function Write-Pass([string]$Text) { Write-Host "PASS  $Text" -ForegroundColor Green }

# Runs docker and captures stdout and stderr together, without PowerShell turning stderr into error records.
function Invoke-Docker([string[]]$Arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'docker'
    $psi.Arguments = ($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    [pscustomobject]@{ ExitCode = $process.ExitCode; Output = ($stdout.Result + $stderr.Result).TrimEnd() }
}

# Prints what failed and the last logs of the service involved, then stops the run with the given exit code.
function Stop-Smoke([int]$Code, [string]$Service, [string]$Message, [string]$Details = '') {
    Write-Host "FAIL  $Message" -ForegroundColor Red
    if ($Details) {
        Write-Host '--- details ---' -ForegroundColor Red
        Write-Host $Details
    }
    if ($Service) {
        Write-Host "--- last logs of service '$Service' ---" -ForegroundColor Red
        $logs = Invoke-Docker @('compose', '--profile', 'jobs', 'logs', '--no-color', '--tail', '100', $Service)
        Write-Host $logs.Output
    }
    throw "SMOKE_EXIT:$Code"
}

# Calls the api, or the web app when $script:Base points to it, with curl.exe. The status code is appended to the body
# by curl itself.
function Get-Http([string]$Path, [string[]]$ExtraArguments = @()) {
    $output = & curl.exe -sS --max-time 10 -w "`n%{http_code}" @ExtraArguments "$($script:Base)$Path" 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $output) {
        return [pscustomobject]@{ Status = '000'; Body = '' }
    }
    $text = ($output -join "`n")
    $cut = $text.LastIndexOf("`n")
    if ($cut -lt 0) {
        return [pscustomobject]@{ Status = '000'; Body = $text }
    }
    [pscustomobject]@{ Status = $text.Substring($cut + 1).Trim(); Body = $text.Substring(0, $cut) }
}

function Test-Data([string]$Name, [int]$Code, [string]$Path, [string]$Needle) {
    $response = Get-Http $Path
    if ($response.Status -ne '200') { Stop-Smoke $Code $script:Service "${Name}: expected 200 from $Path, got $($response.Status)" $response.Body }
    if ([string]::IsNullOrWhiteSpace($response.Body) -or $response.Body -in @('[]', '{}')) { Stop-Smoke $Code $script:Service "${Name}: $Path returned no data" $response.Body }
    if (-not $response.Body.Contains($Needle)) { Stop-Smoke $Code $script:Service "${Name}: $Path does not contain '$Needle'" $response.Body }
    Write-Pass "$Name  (200, contains '$Needle')"
}

function New-Token {
    $bytes = New-Object byte[] 32
    $generator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $generator.GetBytes($bytes)
    $generator.Dispose()
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Invoke-Smoke {
    Write-Step '0/10 prerequisites'
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { Stop-Smoke 10 '' 'docker is not installed or not on PATH' }
    if ((Invoke-Docker @('compose', 'version')).ExitCode -ne 0) { Stop-Smoke 10 '' 'the docker compose plugin is not available' }
    if (-not (Get-Command curl.exe -ErrorAction SilentlyContinue)) { Stop-Smoke 10 '' 'curl.exe is not installed or not on PATH' }

    # Isolation: these values win over .env, so the run is the same on every machine.
    $webPort = if ($env:SMOKE_WEB_PORT) { $env:SMOKE_WEB_PORT } else { '18080' }
    $port = if ($env:SMOKE_API_PORT) { $env:SMOKE_API_PORT } else { '18081' }
    $project = if ($env:SMOKE_PROJECT) { $env:SMOKE_PROJECT } else { 'cineposto-smoke' }
    $env:COMPOSE_PROJECT_NAME = $project
    $env:WEB_PORT = $webPort
    $env:API_ADMIN_PORT = $port
    $env:CINEPOSTO_ALLOW_INDEXING = 'false'
    # Empty: no canonical link. An empty value deletes the variable on Windows, which gives the same default.
    Remove-Item Env:CINEPOSTO_PUBLIC_BASE_URL -ErrorAction SilentlyContinue
    $env:SCRAPER_MODE = 'fixtures'
    # Every cinema, whatever .env says. An empty value would delete the variable on Windows, and .env would be read.
    $env:SCRAPER_CINEMAS = ','
    $env:SCRAPER_CLARICI_FIXTURES_CASE = 'settings_valid'
    $env:SCRAPER_UCI_FIXTURES_CASE = 'eight_day_window'
    $env:SCRAPER_THESPACE_FIXTURES_CASE = 'eight_day_window'
    $env:SCRAPER_PAGES_FIXTURES_CASE = 'window'
    $env:SCRAPER_TMDB_FIXTURES_CASE = 'window'
    # A placeholder, so that a real token in .env is never passed to these containers. Fixtures mode does not read it.
    $env:TMDB_READ_TOKEN = 'not-used-in-fixtures'
    $env:FIXTURES_DIR = './tests/CinePosto.Connectors.Tests/Golden'
    $env:CINEPOSTO_DB_PATH = '/data/cineposto.db'
    # An empty value deletes the variable on Windows, so these two fall back to the defaults of docker-compose.yml.
    Remove-Item Env:SCRAPER_USER_AGENT -ErrorAction SilentlyContinue
    $env:SCRAPER_HTTP_TIMEOUT_SECONDS = '30'
    $token = New-Token
    $env:ADMIN_TOKEN = $token
    $api = "http://127.0.0.1:$port"
    $web = "http://127.0.0.1:$webPort"
    $script:Base = $api
    Write-Pass "docker, compose and curl.exe found; project '$project', web on port $webPort, api on port $port"

    Write-Step '1/10 build the images'
    & docker compose --profile jobs build
    if ($LASTEXITCODE -ne 0) { Stop-Smoke 11 '' 'docker compose build failed' }
    Write-Pass 'images built'

    Write-Step '2/10 the api must refuse to start without a token'
    $apiImage = 'cineposto-api:local'
    $images = Invoke-Docker @('compose', 'config', '--images')
    $found = $images.Output -split "`r?`n" | Where-Object { $_ -like '*cineposto-api*' } | Select-Object -First 1
    if ($found) { $apiImage = $found.Trim() }
    $run = Invoke-Docker @('run', '--rm', '--pull=never', $apiImage)
    if ($run.ExitCode -eq 0) { Stop-Smoke 12 '' 'the api image started without ADMIN_TOKEN' $run.Output }
    if ($run.Output -notmatch 'ADMIN_TOKEN') { Stop-Smoke 12 '' "the api image exited ($($run.ExitCode)) without explaining that ADMIN_TOKEN is missing" $run.Output }
    Write-Pass "image exits with code $($run.ExitCode) and says ADMIN_TOKEN is missing"
    # A variable cannot be set to empty on Windows, so remove it and point compose at an empty env file instead of .env.
    $emptyEnvFile = [System.IO.Path]::GetTempFileName()
    try {
        Remove-Item Env:ADMIN_TOKEN
        $config = Invoke-Docker @('compose', '--env-file', $emptyEnvFile, 'config', '--quiet')
    }
    finally {
        $env:ADMIN_TOKEN = $token
        Remove-Item -LiteralPath $emptyEnvFile -Force -ErrorAction SilentlyContinue
    }
    if ($config.ExitCode -eq 0) { Stop-Smoke 12 '' 'docker compose accepted a missing ADMIN_TOKEN' }
    if ($config.Output -notmatch 'ADMIN_TOKEN') { Stop-Smoke 12 '' 'docker compose failed, but not because of ADMIN_TOKEN' $config.Output }
    Write-Pass 'docker compose rejects a missing ADMIN_TOKEN'

    Write-Step '3/10 start the api and the web app and wait for their healthchecks'
    & docker compose up -d --wait --wait-timeout 120 api
    if ($LASTEXITCODE -ne 0) { Stop-Smoke 13 'api' 'the api did not become healthy within 120s' }
    & docker compose up -d --wait --wait-timeout 120 web
    if ($LASTEXITCODE -ne 0) { Stop-Smoke 13 'web' 'the web app did not become healthy within 120s' }
    Write-Pass 'api and web app are healthy'

    Write-Step '4/10 run the scraper on the saved fixtures'
    $scrape = Invoke-Docker @('compose', 'run', '-T', '--rm', 'scraper')
    Write-Host $scrape.Output
    if ($scrape.ExitCode -ne 0) { Stop-Smoke 14 'api' "the scraper exited with code $($scrape.ExitCode)" $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=clarici-foligno mode=fixtures films=2')) { Stop-Smoke 14 'api' 'the scraper did not report 2 films for clarici-foligno' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=cinema-zenith mode=fixtures films=1 showings=2 errors=0')) { Stop-Smoke 14 'api' 'the scraper did not read the page of cinema-zenith' $scrape.Output }
    foreach ($slug in 'postmodernissimo', 'politeama-lucioli', 'cinema-monicelli', 'multisala-corso', 'cinema-sala-pegasus', 'cinema-ed-lewis', 'cinema-teatro-astra-san-giustino') {
        if (-not $scrape.Output.Contains("cinema=$slug mode=fixtures films=1 showings=2 errors=0")) { Stop-Smoke 14 'api' "the scraper did not read the pages of $slug" $scrape.Output }
    }
    if (-not $scrape.Output.Contains('cinema=cinema-don-bosco mode=fixtures films=2 showings=3 errors=0')) { Stop-Smoke 14 'api' 'the scraper did not read the CineMap pages of cinema-don-bosco' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=cinema-sala-frau mode=fixtures films=1 showings=2 errors=0')) { Stop-Smoke 14 'api' 'the scraper did not read the pages of cinema-sala-frau' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=uci-perugia mode=fixtures films=2')) { Stop-Smoke 14 'api' 'the scraper did not report 2 films for uci-perugia' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=the-space-corciano mode=fixtures films=2')) { Stop-Smoke 14 'api' 'the scraper did not report 2 films for the-space-corciano' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=the-space-terni mode=fixtures films=2')) { Stop-Smoke 14 'api' 'the scraper did not report 2 films for the-space-terni' $scrape.Output }
    if (-not $scrape.Output.Contains('backdrops films=3 found=1 not_found=2 failed=0')) { Stop-Smoke 14 'api' 'the scraper did not report the expected backdrop lookups' $scrape.Output }
    # The fixtures have no image files: every image address gets a 404, so the copies are recorded as unreadable.
    if (-not $scrape.Output.Contains('images kept=0 unreadable=4 failed=0 excluded=0')) { Stop-Smoke 14 'api' 'the scraper did not report the expected image downloads' $scrape.Output }
    Write-Pass 'scraper finished with exit code 0 and reported every cinema, the backdrops and the images'

    Write-Step '5/10 public endpoints'
    Test-Data '/health' 20 '/health' 'Healthy'
    Test-Data 'cinemas' 21 '/api/v1/cinemas' 'clarici-foligno'
    Test-Data 'cinemas (uci)' 21 '/api/v1/cinemas' 'uci-perugia'
    Test-Data 'films' 22 '/api/v1/films' 'Nebbia sul Lago'
    Test-Data 'films (uci)' 22 '/api/v1/films' 'Il Gatto del Faro'
    Test-Data 'showings' 23 '/api/v1/showings' 'clarici-foligno'
    Test-Data 'showings (uci)' 23 '/api/v1/showings' 'uci-perugia'
    Test-Data 'cinemas (the space)' 21 '/api/v1/cinemas' 'the-space-terni'
    Test-Data 'cinemas (chain)' 21 '/api/v1/cinemas' '"chain":"uci"'
    Test-Data 'cinemas (distance)' 21 '/api/v1/cinemas?lat=43.11&lon=12.39' '"distanceKm":'
    Test-Data 'cinemas (search)' 21 '/api/v1/cinemas/search?region=umbria&province=terni&date=2026-09-22' '"total":4'
    Test-Data 'calendar' 23 '/api/v1/calendar' '"date":"2026-09-22"'
    Test-Data 'films (the space)' 22 '/api/v1/films' 'La Mappa di Vetro'
    Test-Data 'showings (the space)' 23 '/api/v1/showings' 'the-space-corciano'
    # The films carry the keys of the copies of their images, never the addresses of the sites they come from.
    Test-Data 'films (images)' 22 '/api/v1/films' '"backdropImage":'
    $films = Get-Http '/api/v1/films'
    if ($films.Body.Contains('example.test')) { Stop-Smoke 22 $script:Service 'films (images): /api/v1/films gives the address of a source image' $films.Body }
    Write-Pass 'films (images)  (no address of a source image)'

    Write-Step '6/10 web app'
    $script:Base = $web
    $script:Service = 'web'
    Test-Data 'home page' 30 '/' '/js/app.js'
    # The home is drawn by the server: the hero, the day bar and the programme of each cinema are in the page itself.
    Test-Data 'home (hero)' 32 '/' '<section class="hero"'
    Test-Data 'home (cinemas)' 32 '/' 'class="cinema-avatar chain-uci"'
    Test-Data 'home (a day)' 32 '/?giorno=2026-09-22' '<div class="film-grid">'
    Test-Data 'web script' 30 '/js/app.js' 'enhanceHome'
    Test-Data 'italian texts' 30 '/i18n/it.json' '"nav.home"'
    Test-Data 'english texts' 30 '/i18n/en.json' '"nav.home"'
    Test-Data 'tmdb logo' 30 '/assets/tmdb.svg' '<svg'
    Test-Data 'app manifest' 30 '/manifest.webmanifest' '"display":"standalone"'
    Test-Data 'service worker' 30 '/sw.js' 'const PRECACHE'
    Test-Data 'page without a connection' 32 '/senza-rete' 'data-page="offline"'
    $tests = Get-Http '/tests/i18n.test.mjs'
    if ($tests.Status -ne '404') { Stop-Smoke 31 'web' "the frontend tests are served by the web app (status $($tests.Status))" $tests.Body }
    Write-Pass 'frontend tests are not shipped in the image'
    Test-Data 'film page' 32 '/film/nebbia-sul-lago' '<title>Nebbia sul Lago '
    Test-Data 'film (showtimes)' 32 '/film/nebbia-sul-lago?giorno=2026-09-22' 'class="ticket film-ticket'
    Test-Data 'film (schema.org)' 32 '/film/nebbia-sul-lago' '"@type":"ScreeningEvent"'
    Test-Data 'cinemas (list)' 32 '/cinema' '<article class="cinema-tile">'
    Test-Data 'cinemas (a province)' 32 '/cinema/umbria/terni' 'The Space Cinema Terni</a>'
    Test-Data 'cinema page' 32 '/cinema/uci-perugia' 'data-slug="uci-perugia"'
    Test-Data 'map view' 32 '/cinema?vista=mappa' 'data-page="map"'
    Test-Data 'map (an area)' 32 '/cinema?vista=mappa&area=12.5,42.5,12.8,42.7' 'data-cinema="the-space-terni"'
    Test-Data 'map library' 30 '/vendor/leaflet/leaflet.js' 'Leaflet 1.9.4'
    Test-Data 'not indexed' 32 '/' '<meta name="robots" content="noindex" />'
    $missing = Get-Http '/film/non-esiste'
    if ($missing.Status -ne '404') { Stop-Smoke 32 'web' "an unknown film: expected 404, got $($missing.Status)" $missing.Body }
    Write-Pass 'an unknown film is a 404'
    Test-Data 'catalog through the web app' 33 '/api/v1/films' '"slug":"nebbia-sul-lago"'
    $forwarded = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($forwarded.Status -ne '404') { Stop-Smoke 33 'web' "the web app forwards the admin endpoint (status $($forwarded.Status))" $forwarded.Body }
    Write-Pass 'the admin endpoint is not reachable through the web app'
    $script:Base = $api
    $script:Service = 'api'
    $root = Get-Http '/'
    if ($root.Status -ne '404') { Stop-Smoke 30 'api' "the api still serves pages (status $($root.Status))" $root.Body }
    Write-Pass 'the api serves JSON only'

    Write-Step '7/10 admin endpoint'
    $admin = Get-Http '/api/v1/admin/dataset-info'
    if ($admin.Status -ne '401') { Stop-Smoke 24 'api' "admin endpoint without a token: expected 401, got $($admin.Status)" $admin.Body }
    Write-Pass 'no token -> 401'
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', 'X-Admin-Token: wrong-token-wrong-token')
    if ($admin.Status -ne '401') { Stop-Smoke 24 'api' "admin endpoint with a wrong token: expected 401, got $($admin.Status)" $admin.Body }
    Write-Pass 'wrong token -> 401'
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($admin.Status -ne '200') { Stop-Smoke 25 'api' "admin endpoint with the right token: expected 200, got $($admin.Status)" $admin.Body }
    if ($admin.Body -ne $ExpectedCounts) { Stop-Smoke 25 'api' "unexpected counts: wanted $ExpectedCounts" $admin.Body }
    Write-Pass "right token -> 200 $($admin.Body)"

    Write-Step '8/10 a second scraper run must not change the data'
    $scrape = Invoke-Docker @('compose', 'run', '-T', '--rm', 'scraper')
    if ($scrape.ExitCode -ne 0) { Stop-Smoke 26 'api' "the second scraper run exited with code $($scrape.ExitCode)" $scrape.Output }
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($admin.Body -ne $ExpectedCounts) { Stop-Smoke 26 'api' "counts changed after the second run: $($admin.Body)" $admin.Body }
    if (-not $scrape.Output.Contains('backdrops films=0 found=0')) { Stop-Smoke 26 'api' 'the second run looked up backdrops again' $scrape.Output }
    if (-not $scrape.Output.Contains('images kept=0 unreadable=0 failed=0')) { Stop-Smoke 26 'api' 'the second run downloaded the images again' $scrape.Output }
    Write-Pass "counts unchanged and no backdrop or image looked up again: $($admin.Body)"

    Write-Step '9/10 a failing source must keep the last known showings'
    $env:SCRAPER_CLARICI_FIXTURES_CASE = 'movies_http500'
    $scrape = Invoke-Docker @('compose', 'run', '-T', '--rm', 'scraper')
    $env:SCRAPER_CLARICI_FIXTURES_CASE = 'settings_valid'
    Write-Host $scrape.Output
    if ($scrape.ExitCode -ne 1) { Stop-Smoke 27 'api' "the scraper should exit with code 1 when clarici fails, got $($scrape.ExitCode)" $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=uci-perugia mode=fixtures films=2')) { Stop-Smoke 27 'api' 'uci-perugia was not scraped while clarici was failing' $scrape.Output }
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($admin.Body -ne $ExpectedCounts) { Stop-Smoke 27 'api' "the clarici failure changed the data: $($admin.Body)" $admin.Body }
    Write-Pass "clarici failed (exit 1), uci was still scraped and the data is still $($admin.Body)"
    $env:SCRAPER_UCI_FIXTURES_CASE = 'eight_day_window_http500'
    $scrape = Invoke-Docker @('compose', 'run', '-T', '--rm', 'scraper')
    $env:SCRAPER_UCI_FIXTURES_CASE = 'eight_day_window'
    Write-Host $scrape.Output
    if ($scrape.ExitCode -ne 1) { Stop-Smoke 27 'api' "the scraper should exit with code 1 when uci fails, got $($scrape.ExitCode)" $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=clarici-foligno mode=fixtures films=2')) { Stop-Smoke 27 'api' 'clarici-foligno was not scraped while uci was failing' $scrape.Output }
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($admin.Body -ne $ExpectedCounts) { Stop-Smoke 27 'api' "the uci failure changed the data: $($admin.Body)" $admin.Body }
    Write-Pass "uci failed (exit 1), clarici was still scraped and the data is still $($admin.Body)"
    $env:SCRAPER_THESPACE_FIXTURES_CASE = 'eight_day_window_blocked'
    $scrape = Invoke-Docker @('compose', 'run', '-T', '--rm', 'scraper')
    $env:SCRAPER_THESPACE_FIXTURES_CASE = 'eight_day_window'
    Write-Host $scrape.Output
    if ($scrape.ExitCode -ne 1) { Stop-Smoke 27 'api' "the scraper should exit with code 1 when the space refuses the requests, got $($scrape.ExitCode)" $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=the-space-corciano mode=fixtures films=0 showings=3 errors=1')) { Stop-Smoke 27 'api' 'the-space-corciano should keep its showings and report one error' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=the-space-terni mode=fixtures films=0 showings=2 errors=1')) { Stop-Smoke 27 'api' 'the-space-terni should keep its showings and report one error' $scrape.Output }
    if (-not $scrape.Output.Contains('cinema=clarici-foligno mode=fixtures films=2')) { Stop-Smoke 27 'api' 'clarici-foligno was not scraped while the space was failing' $scrape.Output }
    $admin = Get-Http '/api/v1/admin/dataset-info' @('-H', "X-Admin-Token: $token")
    if ($admin.Body -ne $ExpectedCounts) { Stop-Smoke 27 'api' "the failure of the space changed the data: $($admin.Body)" $admin.Body }
    Write-Pass "the space refused (exit 1), the others were still scraped and the data is still $($admin.Body)"

    Write-Step '10/10 the api and the web app are still healthy'
    Test-Data '/health' 20 '/health' 'Healthy'
    $script:Base = $web
    $script:Service = 'web'
    Test-Data 'web /health' 20 '/health' 'Healthy'
}

# Remember the caller's values so they can be put back, then run.
$saved = @{}
foreach ($name in $ManagedVariables) { $saved[$name] = [System.Environment]::GetEnvironmentVariable($name) }

$exitCode = 0
try {
    Invoke-Smoke
}
catch {
    if ($_.Exception.Message -match '^SMOKE_EXIT:(\d+)$') {
        $exitCode = [int]$Matches[1]
    }
    else {
        Write-Host "FAIL  unexpected error: $($_.Exception.Message)" -ForegroundColor Red
        $exitCode = 1
    }
}
finally {
    Write-Host ''
    Write-Host '==> cleaning up (docker compose down --volumes)'
    if (Get-Command docker -ErrorAction SilentlyContinue) {
        $null = Invoke-Docker @('compose', '--profile', 'jobs', 'down', '--volumes', '--remove-orphans')
    }
    foreach ($name in $ManagedVariables) { [System.Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    Pop-Location
}

$seconds = [int]((Get-Date) - $Started).TotalSeconds
if ($exitCode -eq 0) {
    Write-Host "SMOKE PASSED in ${seconds}s" -ForegroundColor Green
}
else {
    Write-Host "SMOKE FAILED (exit code $exitCode) after ${seconds}s" -ForegroundColor Red
}
exit $exitCode
