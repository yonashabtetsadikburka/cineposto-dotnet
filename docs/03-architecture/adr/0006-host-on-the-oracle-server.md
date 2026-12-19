# ADR 0006: Host the site on the owner's Oracle Cloud server, not on Azure

## Status

Accepted · 2026-12-19. Replaces the Azure hosting of 2026-12-18 and the Azure Files part of ADR 0005.
Corrected the same day: the server serves its sites with Apache, not with a Cloudflare Tunnel.

## Context

The site went live on 2026-12-18 on Azure Container Apps, behind Cloudflare (`infra/`, ADR 0005). To stay within the
Azure for Students credit, the web app and the Api scale to zero when nobody uses them.

A measurement on 2026-12-19, after 15 minutes without visitors, showed what this costs the first visitor:

| Request | Status | Time to first byte |
|---|---|---|
| `/health` of the web app (wakes the web app only) | 200 | 44.4 s |
| Home, first time (wakes the Api) | 503 | 20.6 s |
| Home, second time | 503 | 20.1 s |
| Home, third time | 200 | 10.2 s |
| Home, once both are running | 200 | 0.15 s |

The two cold starts happen one after the other, and the web app gives up on the Api after 10 s per call. An earlier
run, after a longer pause, waited 66.7 s for its first 503. The first visitor waits about a minute and a half, with
error pages in between.

Keeping one copy of each app running removes the cold starts. At the Consumption prices for `italynorth`
(0.25 vCPU and 0.5 GiB each, idle rates) that costs about 13–15 USD a month for both: the credit would last about
7 months instead of 12, and the owner wants no monthly cost.

The owner already runs an Oracle Cloud server, on the Always Free offer:

- VM.Standard.A1.Flex: 2 Arm (Ampere) cores, 12 GB of memory, Ubuntu.
- It hosts three small sites of the owner, all under the same domain, served by Apache on ports 80 and 443.
- Measured on 2026-12-19: load average 0.00, about 10 GB of memory available, 77 GB of disk free. Docker is
  installed.

## Decision

- **The site runs on the Oracle server**, always on, with Docker Compose: the web app, the Api and the Scraper, from
  the images that CI publishes to the GitHub Container Registry, tagged with the commit.
- **The images are built for `linux/arm64` and `linux/amd64`**, under one tag, so the same tag runs on the server and
  on a developer machine.
- **Cloudflare stays in front.** The web app is published only on `127.0.0.1` of the server. The Apache of the
  server forwards to it, for the networks of Cloudflare only, over a Cloudflare Origin Certificate; the DNS record is
  proxied. The Api and the Scraper publish no port.
- **CinePosto stays apart from the other sites on the server**: its own Compose project and Docker network, and the
  same limits as the local setup (read-only file system, no capabilities, no new privileges, a user that is not
  root), plus a memory limit for each container.
- **The database stays SQLite in a Docker volume** shared by the Api and the Scraper, as in the local setup
  (ADR 0003). There is one machine, so the copy through a file share of ADR 0005 is not used: the setting of the
  share is simply left unset.
- **The Scraper runs every night at 04:00 UTC** from a systemd timer on the server. After each run a copy of the
  database is kept for 7 days.
- **The secrets** (the admin token and the TMDB token) live in an environment file on the server, readable by the
  owner only, never in the repository.
- **Deploys follow `main`**: a systemd timer on the server pulls the images tagged `main` every 5 minutes and restarts
  the containers only when they changed. CI publishes `main` only when all its checks pass, and gets no access to the
  server: the server pulls. A commit in place of `main` pins a version. (Until 2026-12-19 the owner pulled each commit
  by hand.)
- **Azure is switched off**: once the site has run on the server for a few days, the resource group is deleted.
- **The Bicep files are removed from the repository.** The last version is in commit `3df1783` (#119); it can be
  brought back with `git checkout 3df1783 -- infra`.

## Alternatives considered

| Option | Why not |
|---|---|
| Stay on Azure, scale to zero | About a minute and a half for the first visitor, with error pages. |
| Stay on Azure, one copy always running | About 13–15 USD a month: the credit ends after about 7 months. |
| Stay on Azure, running only during the day | About two thirds of that cost, and the first visitor of the day still waits. |
| A second Always Free Oracle server only for CinePosto | Full separation from the other sites, but a second system to keep up to date, and Arm capacity is not always available. The current server has plenty of free resources. |
| Keep the Bicep files in `infra/`, marked as unused | Code that is not run goes stale (API versions, CI, documentation) and may be used by mistake. Git history keeps it. |

## Consequences

Positive:

- No cold start: the first visitor gets the page as fast as any other.
- No cost, and no credit that runs out.
- A simpler setup: no file share, no copy of the database, no Key Vault. The code of ADR 0005 stays, unused in
  production, and keeps its tests.

Negative:

- The owner maintains the server: system updates, Docker, Apache, the backups. The networks of Cloudflare are
  written in the Apache site and in the Compose file, and must follow cloudflare.com/ips.
- CinePosto shares the machine with three other sites. A compromise of one of them could reach the others; the
  container limits reduce this but do not remove it.
- One machine, no second copy: if the server stops, the site stops. Oracle may also reclaim an Always Free server
  that stays idle for long.
- CI builds the images for two architectures, which takes longer.
