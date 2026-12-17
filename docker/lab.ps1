# Two trial copies of the app on this computer, syncing through a sync server in Docker - a family to try things on,
# without the real data, the real app or sync.svara.bg.
#
#   powershell -ExecutionPolicy Bypass -File docker\lab.ps1          start (the server, then "компютър" and "телефон")
#   powershell -ExecutionPolicy Bypass -File docker\lab.ps1 -Reset   the same, but from empty trial copies
#
# Needs Docker Desktop (running) and the .NET 10 SDK. The trial data is in %LOCALAPPDATA%\FamilyFinance-lab.
param([switch]$Reset)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$lab = Join-Path $env:LOCALAPPDATA 'FamilyFinance-lab'
$compose = Join-Path $PSScriptRoot 'compose.yml'

if ($Reset) {
    Write-Host 'Изчиствам пробните копия и сървъра…'
    docker compose -f $compose down -v
    if (Test-Path $lab) { Remove-Item $lab -Recurse -Force }
}

Write-Host 'Пускам сървъра за синхронизация в Docker (първия път се построява - няколко минути)…'
docker compose -f $compose up -d --build relay
if ($LASTEXITCODE -ne 0) { throw 'Docker не тръгна. Пуснат ли е Docker Desktop?' }

for ($i = 0; $i -lt 60; $i++) {
    try { Invoke-WebRequest -UseBasicParsing http://localhost:8090/privacy -TimeoutSec 2 | Out-Null; break } catch { Start-Sleep -Seconds 2 }
}
Write-Host 'Сървърът е готов: http://localhost:8090'

Write-Host 'Построявам приложението…'
dotnet build (Join-Path $repo 'src\FamilyFinance.Desktop') -c Debug -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Приложението не се построи.' }
$exe = Get-ChildItem (Join-Path $repo 'src\FamilyFinance.Desktop\bin\Debug') -Recurse -Filter 'FamilyFinance.exe' | Select-Object -First 1
if (-not $exe) { throw 'Не намирам FamilyFinance.exe след построяването.' }

function Start-Copy([string]$name, [string]$size) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe.FullName
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['FAMILYFINANCE_DATA_FOLDER'] = Join-Path $lab $name
    $psi.EnvironmentVariables['FAMILYFINANCE_ENVIRONMENT'] = 'лаборатория'   # red background and banner: a test, not the real app
    $psi.EnvironmentVariables['FAMILYFINANCE_RELAY'] = 'http://localhost:8090'
    if ($size) { $psi.EnvironmentVariables['FAMILYFINANCE_WINDOW_SIZE'] = $size }
    [System.Diagnostics.Process]::Start($psi) | Out-Null
}

Start-Copy 'компютър' ''
Start-Copy 'телефон' '412x860'
Write-Host ''
Write-Host 'Отвориха се два прозореца „проба“. В „компютър“: Настройки → Синхронизация → създай семейство (нужен е код'
Write-Host 'от приложение за удостоверяване - направи нов запис само за пробата). В „телефон“: влез със същото потребителско'
Write-Host 'име, парола и комплекта за възстановяване. После каквото направиш на едното, се появява на другото.'
Write-Host 'Спиране на сървъра: docker compose -f docker\compose.yml down   (с -v - и пробното семейство на сървъра)'
