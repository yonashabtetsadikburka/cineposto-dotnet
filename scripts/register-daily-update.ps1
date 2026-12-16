<#
.SYNOPSIS
    Registers (or removes) a task of the Windows Task Scheduler that runs scripts/update-cinemas.ps1 once a day.

.DESCRIPTION
    The task belongs to the current user and runs only while that user is signed in, because Docker Desktop runs in the
    user's session. If the computer was off at the chosen time, the task runs as soon as it can. Its output is added to
    %LOCALAPPDATA%\CinePosto\update-cinemas.log. Running the script again replaces the task.

    Alerts (requirements, FR-13): a cinema that failed 3 runs in a row or more has a line "alert cinema=..." in the log,
    and is listed by the admin endpoint /api/v1/admin/failures.

.PARAMETER At
    Time of the day, as HH:mm. Default 06:30.

.PARAMETER Remove
    Removes the task instead of registering it.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/register-daily-update.ps1 -At 07:00

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/register-daily-update.ps1 -Remove
#>
[CmdletBinding()]
param(
    [ValidatePattern('^([01][0-9]|2[0-3]):[0-5][0-9]$')]
    [string]$At = '06:30',

    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$taskName = 'CinePosto daily update'

if ($Remove) {
    if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
        Write-Host "==> removed the task '$taskName'"
    }
    else {
        Write-Host "==> there is no task '$taskName'"
    }

    exit 0
}

$script = Join-Path $PSScriptRoot 'update-cinemas.ps1'
$logDirectory = Join-Path $env:LOCALAPPDATA 'CinePosto'
New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null
$log = Join-Path $logDirectory 'update-cinemas.log'

# Every stream of the update, Write-Host included, goes to the log, after the date of the run.
# Out-File rather than *>>: in Windows PowerShell 5.1 a redirection writes UTF-16, which would mix with the UTF-8 lines.
$command = "Add-Content -Encoding utf8 -LiteralPath '$log' -Value ('==== ' + (Get-Date -Format s)); & '$script' *>&1 | Out-File -Append -Encoding utf8 -LiteralPath '$log'; exit `$LASTEXITCODE"
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -Command `"$command`""
$trigger = New-ScheduledTaskTrigger -Daily -At ([datetime]::ParseExact($At, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture))
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$principal = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal `
    -Description 'Collects the showtimes of the cinemas of CinePosto (scripts/update-cinemas.ps1).' -Force | Out-Null

Write-Host "==> registered '$taskName': every day at $At"
Write-Host "==> log: $log"
