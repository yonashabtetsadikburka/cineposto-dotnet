#!/usr/bin/env bash
# Local smoke test for the Docker setup.
#
# It builds the images, checks that the api refuses to start without a token, starts the api and the web app, runs
# the scraper on the saved fixtures (no network), and then calls the main endpoints and pages with curl. Whatever happens, it removes the
# containers and the volume it created. It uses its own compose project name and an ephemeral admin token, so it
# never touches the data or the .env of a normal local run.
#
# Usage:  scripts/smoke.sh
#         SMOKE_WEB_PORT=19000 SMOKE_API_PORT=19001 scripts/smoke.sh
#
# Needs: docker with the compose plugin, and curl.
#
# Exit codes:
#   0  all checks passed
#   10 docker, docker compose or curl is missing
#   11 image build failed
#   12 the api (or compose) did not refuse to start without ADMIN_TOKEN
#   13 the api or the web app did not become healthy
#   14 the scraper failed
#   20 /health                      21 /api/v1/cinemas
#   22 /api/v1/films                23 /api/v1/showings
#   30 the web app or one of its files is not served
#   31 the frontend tests are served by the web app (they must not ship)
#   32 a page has the wrong status or content (real addresses, 404)
#   33 the web app does not forward the catalog to the api, or forwards the admin endpoint
#   24 admin endpoint accepted a request without the token
#   25 admin endpoint rejected the right token or returned unexpected counts
#   26 a second scraper run changed the data
#   27 a failing source emptied the data or the scraper did not report the failure
set -uo pipefail

# Git Bash rewrites anything that looks like a path before calling docker.exe; this turns that off.
export MSYS_NO_PATHCONV=1

cd "$(dirname "${BASH_SOURCE[0]}")/.."

# Isolation: shell variables win over .env, so the run is the same on every machine.
export COMPOSE_PROJECT_NAME="${SMOKE_PROJECT:-cineposto-smoke}"
export WEB_PORT="${SMOKE_WEB_PORT:-18080}"
export API_ADMIN_PORT="${SMOKE_API_PORT:-18081}"
export CINEPOSTO_ALLOW_INDEXING=false
export CINEPOSTO_PUBLIC_BASE_URL=
export SCRAPER_MODE=fixtures
export SCRAPER_CINEMAS=
export SCRAPER_CLARICI_FIXTURES_CASE=settings_valid
export SCRAPER_UCI_FIXTURES_CASE=eight_day_window
export SCRAPER_THESPACE_FIXTURES_CASE=eight_day_window
export SCRAPER_PAGES_FIXTURES_CASE=window
export SCRAPER_TMDB_FIXTURES_CASE=window
# A placeholder, so that a real token in .env is never passed to these containers. Fixtures mode does not read it.
export TMDB_READ_TOKEN=not-used-in-fixtures
export FIXTURES_DIR=./tests/CinePosto.Connectors.Tests/Golden
export CINEPOSTO_DB_PATH=/data/cineposto.db
export SCRAPER_USER_AGENT=
export SCRAPER_HTTP_TIMEOUT_SECONDS=30

API="http://127.0.0.1:${API_ADMIN_PORT}"
WEB="http://127.0.0.1:${WEB_PORT}"
# get and expect_data call the api unless BASE is set to the web app.
BASE="$API"
# Supercinema has nothing in the saved responses. The others share their films, so there are only 4.
EXPECTED_COUNTS='{"cinemas":26,"films":4,"showings":43}'
STARTED=$SECONDS
HTTP_STATUS=""
HTTP_BODY=""
SCRAPER_OUT=""
SCRAPER_RC=0

step() { echo; echo "==> $*"; }
pass() { echo "PASS  $*"; }

cleanup() {
  local rc=$?
  echo
  echo "==> cleaning up (docker compose down --volumes)"
  docker compose --profile jobs down --volumes --remove-orphans >/dev/null 2>&1 || true
  if [ "$rc" -eq 0 ]; then
    echo "SMOKE PASSED in $((SECONDS - STARTED))s"
  else
    echo "SMOKE FAILED (exit code $rc) after $((SECONDS - STARTED))s" >&2
  fi
  exit "$rc"
}
trap cleanup EXIT

# fail <exit code> <compose service whose logs to show, or empty> <message> [details]
fail() {
  local code=$1 service=$2 message=$3 details=${4:-}
  echo "FAIL  $message" >&2
  if [ -n "$details" ]; then
    echo "--- details ---" >&2
    echo "$details" >&2
  fi
  if [ -n "$service" ]; then
    echo "--- last logs of service '$service' ---" >&2
    docker compose --profile jobs logs --no-color --tail 100 "$service" >&2 || true
  fi
  exit "$code"
}

# get <path> [extra curl arguments]: sets HTTP_STATUS and HTTP_BODY.
# The status code is appended to the body by curl itself, so no temporary file is needed (with path conversion
# off, a native curl on Windows and the shell would not agree on where /tmp is).
get() {
  local path=$1
  shift
  local response
  response=$(curl -sS --max-time 10 -w $'\n%{http_code}' "$@" "${BASE}${path}" 2>/dev/null) || response=$'\n000'
  HTTP_STATUS=${response##*$'\n'}
  HTTP_BODY=${response%$'\n'*}
}

# expect_data <name> <exit code> <path> <text the body must contain>
expect_data() {
  local name=$1 code=$2 path=$3 needle=$4
  get "$path"
  [ "$HTTP_STATUS" = "200" ] || fail "$code" api "$name: expected 200 from $path, got $HTTP_STATUS" "$HTTP_BODY"
  case "$HTTP_BODY" in
    '' | '[]' | '{}') fail "$code" api "$name: $path returned no data" "$HTTP_BODY" ;;
  esac
  grep -qF -- "$needle" <<<"$HTTP_BODY" || fail "$code" api "$name: $path does not contain '$needle'" "$HTTP_BODY"
  pass "$name  (200, contains '$needle')"
}

run_scraper() {
  SCRAPER_OUT=$(docker compose run -T --rm scraper 2>&1)
  SCRAPER_RC=$?
}

generate_token() {
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -hex 32
  else
    head -c 32 /dev/urandom | od -An -tx1 | tr -d ' \n'
  fi
}

step "0/10 prerequisites"
command -v docker >/dev/null 2>&1 || fail 10 "" "docker is not installed or not on PATH"
docker compose version >/dev/null 2>&1 || fail 10 "" "the docker compose plugin is not available"
command -v curl >/dev/null 2>&1 || fail 10 "" "curl is not installed or not on PATH"
ADMIN_TOKEN=$(generate_token)
export ADMIN_TOKEN
pass "docker, compose and curl found; project '${COMPOSE_PROJECT_NAME}', web on port ${WEB_PORT}, api on port ${API_ADMIN_PORT}"

step "1/10 build the images"
docker compose --profile jobs build || fail 11 "" "docker compose build failed"
pass "images built"

step "2/10 the api must refuse to start without a token"
API_IMAGE=$(docker compose config --images 2>/dev/null | grep -F 'cineposto-api' | head -n 1)
[ -n "$API_IMAGE" ] || API_IMAGE=cineposto-api:local
OUT=$(docker run --rm --pull=never "$API_IMAGE" 2>&1)
RC=$?
[ "$RC" -ne 0 ] || fail 12 "" "the api image started without ADMIN_TOKEN" "$OUT"
grep -q 'ADMIN_TOKEN' <<<"$OUT" || fail 12 "" "the api image exited ($RC) without explaining that ADMIN_TOKEN is missing" "$OUT"
pass "image exits with code $RC and says ADMIN_TOKEN is missing"
OUT=$(ADMIN_TOKEN='' docker compose config --quiet 2>&1)
RC=$?
[ "$RC" -ne 0 ] || fail 12 "" "docker compose accepted an empty ADMIN_TOKEN"
grep -q 'ADMIN_TOKEN' <<<"$OUT" || fail 12 "" "docker compose failed, but not because of ADMIN_TOKEN" "$OUT"
pass "docker compose rejects an empty ADMIN_TOKEN"

step "3/10 start the api and the web app and wait for their healthchecks"
docker compose up -d --wait --wait-timeout 120 api || fail 13 api "the api did not become healthy within 120s"
docker compose up -d --wait --wait-timeout 120 web || fail 13 web "the web app did not become healthy within 120s"
pass "api and web app are healthy"

step "4/10 run the scraper on the saved fixtures"
run_scraper
echo "$SCRAPER_OUT"
[ "$SCRAPER_RC" -eq 0 ] || fail 14 api "the scraper exited with code $SCRAPER_RC" "$SCRAPER_OUT"
grep -qF 'cinema=clarici-foligno mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report 2 films for clarici-foligno" "$SCRAPER_OUT"
grep -qF 'cinema=cinema-zenith mode=fixtures films=1 showings=2 errors=0' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not read the page of cinema-zenith" "$SCRAPER_OUT"
for slug in postmodernissimo politeama-lucioli cinema-monicelli multisala-corso cinema-sala-pegasus cinema-ed-lewis cinema-teatro-astra-san-giustino; do
  grep -qF "cinema=$slug mode=fixtures films=1 showings=2 errors=0" <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not read the pages of $slug" "$SCRAPER_OUT"
done
grep -qF 'cinema=cinema-don-bosco mode=fixtures films=2 showings=3 errors=0' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not read the CineMap pages of cinema-don-bosco" "$SCRAPER_OUT"
grep -qF 'cinema=cinema-sala-frau mode=fixtures films=1 showings=2 errors=0' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not read the pages of cinema-sala-frau" "$SCRAPER_OUT"
grep -qF 'cinema=uci-perugia mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report 2 films for uci-perugia" "$SCRAPER_OUT"
grep -qF 'cinema=the-space-corciano mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report 2 films for the-space-corciano" "$SCRAPER_OUT"
grep -qF 'cinema=the-space-terni mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report 2 films for the-space-terni" "$SCRAPER_OUT"
grep -qF 'backdrops films=3 found=1 not_found=2 failed=0' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report the expected backdrop lookups" "$SCRAPER_OUT"
# The fixtures have no image files: every image address gets a 404, so the copies are recorded as unreadable.
grep -qF 'images kept=0 unreadable=4 failed=0 excluded=0' <<<"$SCRAPER_OUT" || fail 14 api "the scraper did not report the expected image downloads" "$SCRAPER_OUT"
pass "scraper finished with exit code 0 and reported every cinema, the backdrops and the images"

step "5/10 public endpoints"
expect_data "/health" 20 /health "Healthy"
expect_data "cinemas" 21 /api/v1/cinemas "clarici-foligno"
expect_data "cinemas (uci)" 21 /api/v1/cinemas "uci-perugia"
expect_data "films" 22 /api/v1/films "Nebbia sul Lago"
expect_data "films (uci)" 22 /api/v1/films "Il Gatto del Faro"
expect_data "showings" 23 /api/v1/showings "clarici-foligno"
expect_data "showings (uci)" 23 /api/v1/showings "uci-perugia"
expect_data "cinemas (the space)" 21 /api/v1/cinemas "the-space-terni"
expect_data "cinemas (chain)" 21 /api/v1/cinemas '"chain":"uci"'
expect_data "cinemas (distance)" 21 '/api/v1/cinemas?lat=43.11&lon=12.39' '"distanceKm":'
expect_data "cinemas (search)" 21 '/api/v1/cinemas/search?region=umbria&province=terni&date=2026-09-22' '"total":4'
expect_data "calendar" 23 /api/v1/calendar '"date":"2026-09-22"'
expect_data "films (the space)" 22 /api/v1/films "La Mappa di Vetro"
expect_data "showings (the space)" 23 /api/v1/showings "the-space-corciano"
# The films carry the keys of the copies of their images, never the addresses of the sites they come from.
expect_data "films (images)" 22 /api/v1/films '"backdropImage":'
grep -qF 'example.test' <<<"$HTTP_BODY" && fail 22 api "films (images): /api/v1/films gives the address of a source image" "$HTTP_BODY"
pass "films (images)  (no address of a source image)"

step "6/10 web app"
BASE="$WEB"
expect_data "home page" 30 / '/js/app.js'
# The home is drawn by the server: the hero, the day bar and the programme of each cinema are in the page itself.
expect_data "home (hero)" 32 / '<section class="hero"'
expect_data "home (cinemas)" 32 / 'class="cinema-avatar chain-uci"'
expect_data "home (a day)" 32 '/?giorno=2026-09-22' '<div class="film-grid">'
expect_data "web script" 30 /js/app.js "enhanceHome"
expect_data "italian texts" 30 /i18n/it.json '"nav.home"'
expect_data "english texts" 30 /i18n/en.json '"nav.home"'
expect_data "tmdb logo" 30 /assets/tmdb.svg "<svg"
expect_data "app manifest" 30 /manifest.webmanifest '"display":"standalone"'
expect_data "service worker" 30 /sw.js "const PRECACHE"
expect_data "page without a connection" 32 /senza-rete 'data-page="offline"'
get /tests/i18n.test.mjs
[ "$HTTP_STATUS" = "404" ] || fail 31 web "the frontend tests are served by the web app (status $HTTP_STATUS)" "$HTTP_BODY"
pass "frontend tests are not shipped in the image"
expect_data "film page" 32 /film/nebbia-sul-lago '<title>Nebbia sul Lago '
expect_data "film (showtimes)" 32 '/film/nebbia-sul-lago?giorno=2026-09-22' 'class="ticket film-ticket'
expect_data "film (schema.org)" 32 /film/nebbia-sul-lago '"@type":"ScreeningEvent"'
expect_data "cinemas (list)" 32 /cinema '<article class="cinema-tile">'
expect_data "cinemas (a province)" 32 /cinema/umbria/terni 'The Space Cinema Terni</a>'
expect_data "cinema page" 32 /cinema/uci-perugia 'data-slug="uci-perugia"'
expect_data "map view" 32 '/cinema?vista=mappa' 'data-page="map"'
expect_data "map (an area)" 32 '/cinema?vista=mappa&area=12.5,42.5,12.8,42.7' 'data-cinema="the-space-terni"'
expect_data "map library" 30 /vendor/leaflet/leaflet.js 'Leaflet 1.9.4'
expect_data "not indexed" 32 / '<meta name="robots" content="noindex" />'
get /film/non-esiste
[ "$HTTP_STATUS" = "404" ] || fail 32 web "an unknown film: expected 404, got $HTTP_STATUS" "$HTTP_BODY"
pass "an unknown film is a 404"
expect_data "catalog through the web app" 33 /api/v1/films '"slug":"nebbia-sul-lago"'
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_STATUS" = "404" ] || fail 33 web "the web app forwards the admin endpoint (status $HTTP_STATUS)" "$HTTP_BODY"
pass "the admin endpoint is not reachable through the web app"
BASE="$API"
get /
[ "$HTTP_STATUS" = "404" ] || fail 30 api "the api still serves pages (status $HTTP_STATUS)" "$HTTP_BODY"
pass "the api serves JSON only"
step "7/10 admin endpoint"
get /api/v1/admin/dataset-info
[ "$HTTP_STATUS" = "401" ] || fail 24 api "admin endpoint without a token: expected 401, got $HTTP_STATUS" "$HTTP_BODY"
pass "no token -> 401"
get /api/v1/admin/dataset-info -H "X-Admin-Token: wrong-token-wrong-token"
[ "$HTTP_STATUS" = "401" ] || fail 24 api "admin endpoint with a wrong token: expected 401, got $HTTP_STATUS" "$HTTP_BODY"
pass "wrong token -> 401"
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_STATUS" = "200" ] || fail 25 api "admin endpoint with the right token: expected 200, got $HTTP_STATUS" "$HTTP_BODY"
[ "$HTTP_BODY" = "$EXPECTED_COUNTS" ] || fail 25 api "unexpected counts: wanted $EXPECTED_COUNTS" "$HTTP_BODY"
pass "right token -> 200 $HTTP_BODY"

step "8/10 a second scraper run must not change the data"
run_scraper
[ "$SCRAPER_RC" -eq 0 ] || fail 26 api "the second scraper run exited with code $SCRAPER_RC" "$SCRAPER_OUT"
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_BODY" = "$EXPECTED_COUNTS" ] || fail 26 api "counts changed after the second run: $HTTP_BODY" "$HTTP_BODY"
grep -qF 'backdrops films=0 found=0' <<<"$SCRAPER_OUT" || fail 26 api "the second run looked up backdrops again" "$SCRAPER_OUT"
grep -qF 'images kept=0 unreadable=0 failed=0' <<<"$SCRAPER_OUT" || fail 26 api "the second run downloaded the images again" "$SCRAPER_OUT"
pass "counts unchanged and no backdrop or image looked up again: $HTTP_BODY"

step "9/10 a failing source must keep the last known showings"
SCRAPER_CLARICI_FIXTURES_CASE=movies_http500 run_scraper
echo "$SCRAPER_OUT"
[ "$SCRAPER_RC" -eq 1 ] || fail 27 api "the scraper should exit with code 1 when clarici fails, got $SCRAPER_RC" "$SCRAPER_OUT"
grep -qF 'cinema=uci-perugia mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 27 api "uci-perugia was not scraped while clarici was failing" "$SCRAPER_OUT"
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_BODY" = "$EXPECTED_COUNTS" ] || fail 27 api "the clarici failure changed the data: $HTTP_BODY" "$HTTP_BODY"
pass "clarici failed (exit 1), uci was still scraped and the data is still $HTTP_BODY"
SCRAPER_UCI_FIXTURES_CASE=eight_day_window_http500 run_scraper
echo "$SCRAPER_OUT"
[ "$SCRAPER_RC" -eq 1 ] || fail 27 api "the scraper should exit with code 1 when uci fails, got $SCRAPER_RC" "$SCRAPER_OUT"
grep -qF 'cinema=clarici-foligno mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 27 api "clarici-foligno was not scraped while uci was failing" "$SCRAPER_OUT"
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_BODY" = "$EXPECTED_COUNTS" ] || fail 27 api "the uci failure changed the data: $HTTP_BODY" "$HTTP_BODY"
pass "uci failed (exit 1), clarici was still scraped and the data is still $HTTP_BODY"
SCRAPER_THESPACE_FIXTURES_CASE=eight_day_window_blocked run_scraper
echo "$SCRAPER_OUT"
[ "$SCRAPER_RC" -eq 1 ] || fail 27 api "the scraper should exit with code 1 when the space refuses the requests, got $SCRAPER_RC" "$SCRAPER_OUT"
grep -qF 'cinema=the-space-corciano mode=fixtures films=0 showings=3 errors=1' <<<"$SCRAPER_OUT" || fail 27 api "the-space-corciano should keep its showings and report one error" "$SCRAPER_OUT"
grep -qF 'cinema=the-space-terni mode=fixtures films=0 showings=2 errors=1' <<<"$SCRAPER_OUT" || fail 27 api "the-space-terni should keep its showings and report one error" "$SCRAPER_OUT"
grep -qF 'cinema=clarici-foligno mode=fixtures films=2' <<<"$SCRAPER_OUT" || fail 27 api "clarici-foligno was not scraped while the space was failing" "$SCRAPER_OUT"
get /api/v1/admin/dataset-info -H "X-Admin-Token: ${ADMIN_TOKEN}"
[ "$HTTP_BODY" = "$EXPECTED_COUNTS" ] || fail 27 api "the failure of the space changed the data: $HTTP_BODY" "$HTTP_BODY"
pass "the space refused (exit 1), the others were still scraped and the data is still $HTTP_BODY"

step "10/10 the api and the web app are still healthy"
expect_data "/health" 20 /health "Healthy"
BASE="$WEB"
expect_data "web /health" 20 /health "Healthy"
