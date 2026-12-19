# Пробна версия на „Семейни финанси“ от pull request: върху КОПИЕ на твоите данни и без синхронизация.
# Пуска се с „Start-Preview.cmd“ от същата папка. Истинските данни, телефоните и семейството не се пипат.
param(
    [switch]$Keep,     # -Keep: продължава със старото копие, вместо да вземе ново
    [string]$App       # друг FamilyFinance.exe (run-branch.ps1 го дава); иначе app\FamilyFinance.exe до скрипта
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$real = Join-Path $env:LOCALAPPDATA 'FamilyFinance'
$copy = Join-Path $env:LOCALAPPDATA 'FamilyFinance-preview'
$exe = if ($App) { $App } else { Join-Path $here 'app\FamilyFinance.exe' }

if (-not (Test-Path (Join-Path $real 'finance.db'))) {
    Write-Host "Няма данни в $real - пробата ще започне празна."
}

# The real app writes to the database; a copy taken meanwhile could miss its last changes.
$running = Get-Process -Name 'FamilyFinance' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -ne $exe }
if ($running) {
    Write-Host 'Затвори истинското приложение „Семейни финанси“ и пусни пробата пак.' -ForegroundColor Yellow
    Read-Host 'Enter за изход'
    exit 1
}

if (-not $Keep -or -not (Test-Path $copy)) {
    if (Test-Path $copy) { Remove-Item $copy -Recurse -Force }
    New-Item -ItemType Directory -Path $copy | Out-Null
    if (Test-Path $real) {
        # The database, its key (locked to this Windows user, so it opens here too), settings and photos.
        # Not copied: backups, the shops' price archives, the log.
        robocopy $real $copy /E /XD backups shop-prices /XF app.log /NFL /NDL /NJH /NJS /NP | Out-Null
    }
    Write-Host "Ново копие на данните: $copy"
}

$env:FAMILYFINANCE_DATA_FOLDER = $copy
# A test environment: red background and a banner, so it is never mistaken for the real app.
$env:FAMILYFINANCE_ENVIRONMENT = 'проба'
# Nowhere: the trial never reaches the family's sync server, so nothing it does leaves this computer.
$env:FAMILYFINANCE_RELAY = 'http://127.0.0.1:9'
# Photos the copy lacks (not yet brought from the phone when it was taken) are shown from the real folder, only read.
$env:FAMILYFINANCE_READONLY_ATTACHMENTS = Join-Path $real 'attachments'
Start-Process -FilePath $exe
