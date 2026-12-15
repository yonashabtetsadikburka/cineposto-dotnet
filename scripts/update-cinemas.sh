#!/usr/bin/env bash
# Collects the showtimes of every cinema from the real websites and shows them in the local site (twin of
# scripts/update-cinemas.ps1).
#
# It builds the images from the current code, starts the api and the web app, and runs the scraper once in live mode for
# all the cinemas that may run live. UCI never does: the site only lists it (requirements, section 9).
# A cinema that fails keeps its stored showtimes. The database of the local run is updated, not emptied.
#
# Needs docker with the compose plugin, and a .env with ADMIN_TOKEN (see README.md).
# Exit codes: 0 every cinema was read, 1 at least one cinema failed, any other: nothing was collected.
set -uo pipefail
cd "$(dirname "$0")/.." || exit 2

echo "==> building the images"
docker compose --profile jobs build --quiet || exit 11

echo "==> starting the api and the web app"
docker compose up -d --wait api web || exit 13

echo "==> reading the websites of the cinemas (a few minutes: there is a pause between the requests)"
# These two values win over .env.
SCRAPER_MODE=live SCRAPER_CINEMAS=all docker compose run --rm -T scraper | tee /dev/stderr | {
  failed="$(sed -n 's/^error cinema=\([^ ]*\).*/\1/p' | sort -u | paste -sd ' ' -)"
  if [ -n "$failed" ]; then echo "==> with errors: $failed"; fi
}
code=${PIPESTATUS[0]}

echo "==> open http://localhost:$(docker compose port web 8080 | sed 's/.*://')"
exit "$code"
