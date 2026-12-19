# CinePosto on the server

How the site runs on the owner's Oracle Cloud server (ADR 0006): Ubuntu on Arm, Docker Compose, behind the Apache that
already serves the other sites of the server, with Cloudflare in front. The commands below run on the server, in its
shell.

| File | Goes to | What it does |
|---|---|---|
| `compose.yml` | `/opt/cineposto/compose.yml` | The web app, the Api, and the Scraper and the copy of the database as jobs |
| `.env.example` | `/opt/cineposto/.env`, filled in | The images to run and the secrets. Never committed |
| `cineposto-scraper.service` | `/etc/systemd/system/` | One run of the Scraper, then the copy of the database |
| `cineposto-scraper.timer` | `/etc/systemd/system/` | Starts the service every night at 04:00 UTC |
| `cineposto-update.service` | `/etc/systemd/system/` | Pulls the images of `main`; restarts only what changed |
| `cineposto-update.timer` | `/etc/systemd/system/` | Starts the update every 5 minutes |
| `apache-cineposto.conf` | `/etc/apache2/sites-available/cineposto.conf` | The site on Apache: only Cloudflare, to `127.0.0.1:8090` |

What stays apart from the other sites: its own Compose project (`cineposto`) and network, no port except the web app
on `127.0.0.1`, read-only containers without capabilities, run by the user of the images (uid 1654), with limits on
memory, processes and logs.

## Install

1. **Folders.** The folder of the copies belongs to the user of the images, which writes them.

   ```bash
   sudo install -d -o "$USER" -m 0750 /opt/cineposto
   sudo install -d -o 1654 -g 1654 -m 0750 /opt/cineposto/backups
   cd /opt/cineposto
   ```

2. **Files of the commit to run.** Take the commit of `main` whose CI published the images (job `publish-tags`).

   ```bash
   commit=<commit of main>
   base="https://raw.githubusercontent.com/yonashabtetsadikburka/cineposto-dotnet/$commit/deploy"
   for file in compose.yml .env.example cineposto-scraper.service cineposto-scraper.timer \
       cineposto-update.service cineposto-update.timer; do
     curl -fsSLO "$base/$file"
   done
   ```

3. **Settings.** Copy the example, keep it private, leave `CINEPOSTO_IMAGE_TAG=main`, fill in `ADMIN_TOKEN`
   (`openssl rand -hex 32`) and `TMDB_READ_TOKEN`. Check that `CINEPOSTO_WEB_PORT` is free: `ss -tlnp` must not list it.

   ```bash
   install -m 0600 .env.example .env
   nano .env
   ```

4. **Start the site** and check it on the server. `/health` answers 200 once the Api and the web app are ready.

   ```bash
   docker compose pull
   docker compose up -d
   docker compose ps
   curl -fsS -o /dev/null -w '%{http_code}\n' http://127.0.0.1:8090/health
   ```

5. **First collection,** by hand, then the timer for the next ones.

   ```bash
   docker compose --profile jobs run --rm scraper
   sudo install -m 0644 cineposto-scraper.service cineposto-scraper.timer /etc/systemd/system/
   sudo systemctl daemon-reload
   sudo systemctl enable --now cineposto-scraper.timer
   systemctl list-timers cineposto-scraper.timer
   ```

6. **Updates on their own** (below):

   ```bash
   sudo install -m 0644 cineposto-update.service cineposto-update.timer /etc/systemd/system/
   sudo systemctl daemon-reload
   sudo systemctl enable --now cineposto-update.timer
   ```

7. **Certificate between Cloudflare and the server.** In Cloudflare, SSL/TLS, Origin Server, Create Certificate,
   for `cineposto.burkasolutions.dev`, in PEM. Paste the certificate and the private key into the two files; the key
   is shown once and stays readable by root only.

   ```bash
   sudo install -d -m 0750 /etc/ssl/cineposto
   sudo nano /etc/ssl/cineposto/origin.pem
   sudo nano /etc/ssl/cineposto/origin.key
   sudo chmod 0644 /etc/ssl/cineposto/origin.pem
   sudo chmod 0600 /etc/ssl/cineposto/origin.key
   ```

8. **Apache.** The site accepts only the networks of Cloudflare and forwards to the web app. Change the port in it if
   `CINEPOSTO_WEB_PORT` is not 8090. Without an error from `configtest`, reload:

   ```bash
   curl -fsSL "$base/apache-cineposto.conf" | sudo tee /etc/apache2/sites-available/cineposto.conf > /dev/null
   sudo a2enmod proxy proxy_http headers ssl
   sudo a2ensite cineposto
   sudo apache2ctl configtest
   sudo systemctl reload apache2
   ```

9. **DNS.** In Cloudflare, the record `cineposto` becomes an A record to the public address of the server, proxied
   (orange cloud), in place of the CNAME to Azure. The rules of the hostname (SSL Full (strict), redirect to HTTPS)
   stay as they are.

The networks of Cloudflare are written in `apache-cineposto.conf` and in `compose.yml`; when cloudflare.com/ips
changes, both change.

## Update

Nothing to do: CI publishes the tag `main` when all its checks pass on `main`, and within 5 minutes
`cineposto-update.timer` pulls the images and restarts the containers whose image changed, for a few seconds. Without
a new image nothing restarts. It waits while the Scraper runs, so the Api and the Scraper always run the same commit:
the Api applies the migrations that the Scraper may find. It then deletes the old images of CinePosto only.

```bash
systemctl list-timers cineposto-update.timer
journalctl -u cineposto-update --since today
```

The files of `deploy/` are not updated: when a merge changes them, take them again (Install, step 2) and reinstall the
systemd units that changed. To update at once: `sudo systemctl start cineposto-update`.

## Roll back

Set `CINEPOSTO_IMAGE_TAG` in `.env` to the previous commit (`git log origin/main`) and run
`sudo systemctl start cineposto-update`. The timer then keeps that commit until `CINEPOSTO_IMAGE_TAG=main` comes back.
A database already migrated by a newer commit may not open with an older one: then restore the copy taken before
(below).

## Copies of the database

After each successful run of the Scraper, `backup` copies the database into `/opt/cineposto/backups/<day>/` and deletes
the folders older than 7 days. To restore one:

```bash
docker compose stop web api
docker run --rm --user 1654:1654 --network none \
  -v cineposto_data:/data -v /opt/cineposto/backups/<day>:/backup:ro \
  --entrypoint /bin/sh "ghcr.io/yonashabtetsadikburka/cineposto-scraper:$(grep '^CINEPOSTO_IMAGE_TAG=' .env | cut -d= -f2)" \
  -c 'rm -f /data/cineposto.db-wal /data/cineposto.db-shm && cp /backup/* /data/'
docker compose up -d
```

The data can also be collected again from the websites: the copies only save that time.

## Check

```bash
docker compose ps
docker compose logs --tail 50 web api
journalctl -u cineposto-scraper --since today
journalctl -u cineposto-update --since today
docker stats --no-stream $(docker compose ps -q)
```
