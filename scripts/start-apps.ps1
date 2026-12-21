# Opens the Claims API, Exposure Worker and Angular dev server in separate PowerShell windows.
# Run scripts/setup-local-db.ps1 and scripts/start-kafka.ps1 first.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$backend = Join-Path $repo 'backend'
$frontend = Join-Path $repo 'frontend'

if (-not (Test-Path (Join-Path $frontend 'node_modules'))) {
    Write-Host 'Installing Angular dependencies (first run) ...'
    Push-Location $frontend
    try { npm install } finally { Pop-Location }
}

Start-Process powershell -ArgumentList '-NoExit', '-Command', "Set-Location '$backend'; dotnet run --project src/Chubb.Claims.Api"
Start-Process powershell -ArgumentList '-NoExit', '-Command', "Set-Location '$backend'; dotnet run --project src/Chubb.Exposure.Worker"
Start-Process powershell -ArgumentList '-NoExit', '-Command', "Set-Location '$frontend'; npm start"

Write-Host 'Started Claims API (http://localhost:5080), Exposure Worker and Angular (http://localhost:4200) in separate windows.'
