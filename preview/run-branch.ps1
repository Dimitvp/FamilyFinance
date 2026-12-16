# Проба на клон от GitHub: взима го, билдва го и го пуска върху КОПИЕ на данните, без синхронизация.
#   powershell -ExecutionPolicy Bypass -File preview\run-branch.ps1 -Branch <клон>
# Пуска се от твоето копие на хранилището. Кодът, по който работиш, не се пипа: клонът се взима в отделна
# папка (git worktree в %TEMP%). Трябват git и .NET 10 SDK. Данните — както при Start-Preview.cmd (README.txt).
param(
    [Parameter(Mandatory = $true)][string]$Branch,
    [switch]$Keep   # продължава със старото копие на данните, вместо да вземе ново
)

$ErrorActionPreference = 'Stop'
$repo = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$source = Join-Path $env:TEMP 'FamilyFinance-preview-src'
$app = Join-Path $env:LOCALAPPDATA 'FamilyFinance-preview-app'

Write-Host "Взимам клона $Branch..."
git -C $repo fetch origin $Branch
if ($LASTEXITCODE -ne 0) { throw "Няма клон $Branch в GitHub." }

# A previous trial still open would keep its files locked while the new build is written over them.
Get-Process -Name 'FamilyFinance' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($app, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object { Write-Host 'Затварям предишната проба.'; $_.Kill(); $_.WaitForExit() }

# The last trial's sources: removed, then forgotten by git (no stderr redirect: Windows PowerShell would stop on it).
if (Test-Path $source) { Remove-Item $source -Recurse -Force }
git -C $repo worktree prune
git -C $repo worktree add --detach $source "origin/$Branch"
git -C $source submodule update --init

Write-Host 'Билдвам (първия път отнема няколко минути)...'
dotnet publish (Join-Path $source 'src\FamilyFinance.Desktop') -c Release -r win-x64 --self-contained -o $app --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Билдът не мина.' }

# The branch's own start script when it has one: what the trial sets up is part of what is being tried.
$start = Join-Path $source 'preview\preview.ps1'
if (-not (Test-Path $start)) { $start = Join-Path $PSScriptRoot 'preview.ps1' }
& $start -App (Join-Path $app 'FamilyFinance.exe') -Keep:$Keep
