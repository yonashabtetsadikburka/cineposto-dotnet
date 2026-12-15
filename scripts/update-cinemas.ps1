<#
.SYNOPSIS
    Collects the showtimes of every cinema from the real websites and shows them in the local site (twin of
    scripts/update-cinemas.sh).

.DESCRIPTION
    Builds the images from the current code, starts the api and the web app, and runs the scraper once in live mode for
    all the cinemas that may run live. UCI never does: the site only lists it (requirements, section 9).
    A cinema that fails keeps its stored showtimes. The database of the local run is updated, not emptied.

    Needs docker with the compose plugin, and a .env with ADMIN_TOKEN (see README.md).
    Exit codes: 0 every cinema was read, 1 at least one cinema failed, any other: nothing was collected.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/update-cinemas.ps1
#>
[CmdletBinding()]
param()

# Native commands print progress on stderr. Keep the default so it is shown rather than turned into errors.
$ErrorActionPreference = 'Continue'

# `$env:` changes would otherwise stay in the caller's session.
$previousMode = $env:SCRAPER_MODE
$previousCinemas = $env:SCRAPER_CINEMAS
$script:Code = 0

function Update-Cinemas {
    Write-Host '==> building the images'
    docker compose --profile jobs build --quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { $script:Code = 11; return }

    Write-Host '==> starting the api and the web app'
    docker compose up -d --wait api web | Out-Host
    if ($LASTEXITCODE -ne 0) { $script:Code = 13; return }

    Write-Host '==> reading the websites of the cinemas (a few minutes: there is a pause between the requests)'
    # These two values win over .env.
    $env:SCRAPER_MODE = 'live'
    $env:SCRAPER_CINEMAS = 'all'
    $failed = @()
    docker compose run --rm -T scraper | ForEach-Object {
        Write-Host $_
        if ($_ -match '^error cinema=(\S+)') { $failed += $Matches[1] }
    }
    $script:Code = $LASTEXITCODE
    if ($failed) { Write-Host "==> with errors: $(($failed | Sort-Object -Unique) -join ' ')" -ForegroundColor Yellow }

    Write-Host "==> open http://localhost:$(((docker compose port web 8080) -split ':')[-1])"
}

Push-Location (Join-Path $PSScriptRoot '..')
try {
    Update-Cinemas
}
finally {
    $env:SCRAPER_MODE = $previousMode
    $env:SCRAPER_CINEMAS = $previousCinemas
    Pop-Location
}

exit $script:Code
