# CinePosto on Azure

`main.bicep` describes the whole site on Azure Container Apps, as decided in
[ADR 0005](../docs/03-architecture/adr/0005-sqlite-in-production.md):

| Resource | What it is for |
| --- | --- |
| Container Apps environment (Consumption) | runs the three parts below |
| `cineposto-web` | the site, reachable only from the networks of Cloudflare (`cloudflare-ipv4.json`) |
| `cineposto-api` | the Api, reachable only inside the environment |
| `cineposto-scraper` | a job that collects the showtimes once a day |
| Storage account with the share `data` (1 GiB) | the SQLite file, written by the Scraper, copied by the Api |
| Key Vault | `admin-token`, `tmdb-read-token` and the Origin Certificate of Cloudflare |
| Managed identity | the only reader of the vault, for the apps and the environment |
| Log Analytics | the logs, at most 0.1 GB a day |

No secret is written in these files or in the parameters. The secrets go in the
vault by hand, and the apps read them with the managed identity.

## Cost

Everything is sized to stay inside the monthly free grant of Container Apps
(180,000 vCPU-seconds, 360,000 GiB-seconds, 2 million requests): the site and
the Api scale to zero when nobody visits, and the Scraper runs for a few minutes
a day. The storage account, the vault and the logs cost a few cents a month.

## Stages

The deployment runs three times, because each stage needs something put in by
hand first. The commands are for PowerShell, from the root of the repository,
after `az login`. The images must be public on `ghcr.io` before the stage
`apps`. An environment variable set with `$env:` lasts until the window is
closed: in a new window, set the ones of the stage again.

Once, before everything:

```powershell
foreach ($p in 'Microsoft.App', 'Microsoft.OperationalInsights', 'Microsoft.Storage', 'Microsoft.KeyVault', 'Microsoft.ManagedIdentity') {
  az provider register --namespace $p
}
az group create --name rg-cineposto --location italynorth -o none
$env:CINEPOSTO_ADMIN_PRINCIPAL_ID = az ad signed-in-user show --query id -o tsv
```

### 1. `vault`

To see what would be made, without making it, use `what-if` in place of
`create`.

```powershell
$env:CINEPOSTO_STAGE = 'vault'
az deployment group create -g rg-cineposto -p infra/main.bicepparam --query properties.outputs
```

Then put the secrets in the vault named by `vaultName`. `-o none` keeps the
value out of the terminal:

```powershell
$vault = '<vaultName>'
$bytes = [byte[]]::new(36); [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
az keyvault secret set --vault-name $vault -n admin-token -o none --value ([Convert]::ToBase64String($bytes))
$tmdb = Read-Host 'TMDB read token' -AsSecureString
az keyvault secret set --vault-name $vault -n tmdb-read-token -o none --value ([Net.NetworkCredential]::new('', $tmdb).Password)
Remove-Variable bytes, tmdb
```

Without a TMDB token, set `useTmdbToken = false` in `main.bicepparam`.

### 2. `apps`

```powershell
$env:CINEPOSTO_STAGE = 'apps'
$env:CINEPOSTO_SCRAPER_CINEMAS = '<slugs separated by commas>'
az deployment group create -g rg-cineposto -p infra/main.bicepparam --query properties.outputs
```

Then, at Cloudflare:

1. DNS: a `CNAME` record `cineposto` to `webAddress`, **DNS only** (grey
   cloud) for now, and a `TXT` record `asuid.cineposto` with
   `domainVerificationId`.
2. SSL/TLS > Origin Server > Create Certificate: RSA, the hostname
   `cineposto.burkasolutions.dev`, 15 years. Save the certificate as
   `origin.pem` and the private key as `origin.key`, outside the repository
   (`.gitignore` refuses them anyway).
3. Put them in the vault as one file, then delete the files. OpenSSL comes with
   Git for Windows:

```powershell
& 'C:\Program Files\Git\usr\bin\openssl.exe' pkcs12 -export -in origin.pem -inkey origin.key -out origin.pfx -passout pass:
az keyvault certificate import --vault-name $vault -n origin-certificate -f origin.pfx -o none
Remove-Item origin.pem, origin.key, origin.pfx
```

### 3. `domain`

```powershell
$env:CINEPOSTO_STAGE = 'domain'
az deployment group create -g rg-cineposto -p infra/main.bicepparam -o none
```

Then, at Cloudflare:

- turn the `CNAME` record to **Proxied** (orange cloud);
- SSL/TLS: **Full (strict)**, and Always Use HTTPS on;
- Rocket Loader, Email Address Obfuscation and the automatic Web Analytics off:
  they add scripts that the Content-Security-Policy of the site blocks.

The first data comes from a run started by hand:

```powershell
az containerapp job start -n cineposto-scraper -g rg-cineposto
```

## Later deployments

Run the stage `domain` again, with `$env:CINEPOSTO_IMAGE_TAG` set to the tag of
the images and the same `$env:CINEPOSTO_SCRAPER_CINEMAS`.

## To check on the first deployment

- The share is mounted for the user of the .NET images (`uid=1654`): the first
  run of the Scraper must end with the file `cineposto.db` on the share.
- Azure checks the domain when it is bound. If a later deployment refuses it
  while the record is proxied, set the record to DNS only for that deployment.
- The networks of Cloudflare change rarely; `cloudflare-ipv4.json` is a copy of
  https://www.cloudflare.com/ips-v4 taken on 2026-12-18.
