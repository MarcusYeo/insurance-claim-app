# Starts an isolated Docker Compose Postgres + Kafka stack, runs the real Claims API and Exposure Worker
# against it, and executes the xUnit suite including the full claim lifecycle end-to-end test.
# Usage:  .\scripts\run-e2e-docker.ps1            (tears the stack down afterwards)
#         .\scripts\run-e2e-docker.ps1 -KeepUp    (leaves the stack and apps running for inspection)
param(
    [int]$ApiPort = 5081,
    [int]$PostgresPort = 55433,
    [int]$KafkaPort = 59092,
    [switch]$KeepUp
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 can throw "Item has already been added" from Start-Process when the
# environment contains both upper- and lower-case proxy variables (e.g. HTTPS_PROXY and https_proxy).
# Drop the lower-case duplicates for this process only; this script only talks to localhost.
$rawEnvNames = & cmd /c set | ForEach-Object { ($_ -split '=', 2)[0] }
foreach ($proxyName in @('http_proxy', 'https_proxy', 'no_proxy', 'all_proxy')) {
    if (($rawEnvNames -contains $proxyName) -and ($rawEnvNames -contains $proxyName.ToUpperInvariant())) {
        [Environment]::SetEnvironmentVariable($proxyName, $null, 'Process')
    }
}

$repo = Split-Path -Parent $PSScriptRoot
$composeFile = Join-Path $repo 'docker-compose.e2e.yml'
$projectName = 'chubb-claims-e2e'
$e2eDir = Join-Path $repo '.local\e2e'
$backendDir = Join-Path $repo 'backend'
$apiProjectDir = Join-Path $backendDir 'src\Chubb.Claims.Api'
$workerProjectDir = Join-Path $backendDir 'src\Chubb.Exposure.Worker'
$testProject = Join-Path $backendDir 'tests\Chubb.Claims.Tests\Chubb.Claims.Tests.csproj'
$apiDll = Join-Path $apiProjectDir 'bin\Debug\net10.0\Chubb.Claims.Api.dll'
$workerDll = Join-Path $workerProjectDir 'bin\Debug\net10.0\Chubb.Exposure.Worker.dll'

New-Item -ItemType Directory -Force -Path $e2eDir | Out-Null

function Wait-ForHttp {
    param([string]$Url, [int]$TimeoutSeconds = 120)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 3
            if ($response.StatusCode -eq 200) { return $true }
        }
        catch { }
        Start-Sleep -Milliseconds 1000
    }
    return $false
}

$apiProcess = $null
$workerProcess = $null
$exitCode = 1

try {
    Write-Host '1/4 Building the solution ...'
    & dotnet build (Join-Path $backendDir 'Chubb.Claims.sln') --no-restore --nologo -clp:ErrorsOnly -tl:off
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }

    Write-Host '2/4 Starting isolated Postgres and Kafka with Docker Compose ...'
    & docker compose -f $composeFile -p $projectName --progress quiet up -d --wait
    if ($LASTEXITCODE -ne 0) { throw 'docker compose up failed.' }

    $claimsConn = "Host=localhost;Port=$PostgresPort;Database=chubb_claims;Username=chubb;Password=chubb_dev"
    $exposureConn = "Host=localhost;Port=$PostgresPort;Database=chubb_exposure;Username=chubb;Password=chubb_dev"

    $names = @('ConnectionStrings__ClaimsDb', 'ConnectionStrings__ExposureDb', 'Kafka__BootstrapServers',
               'Kafka__Topic', 'Outbox__Enabled', 'Urls', 'ASPNETCORE_ENVIRONMENT')
    $saved = @{}
    foreach ($name in $names) { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

    $apiLog = Join-Path $e2eDir 'api.log'
    $apiErr = Join-Path $e2eDir 'api.err.log'
    $workerLog = Join-Path $e2eDir 'worker.log'
    $workerErr = Join-Path $e2eDir 'worker.err.log'
    foreach ($logPath in @($apiLog, $apiErr, $workerLog, $workerErr)) {
        if (Test-Path $logPath) { Remove-Item $logPath -Force }
    }

    # API process: claims DB, exposure DB (manager reads), Kafka producer, port.
    $env:ConnectionStrings__ClaimsDb = $claimsConn
    $env:ConnectionStrings__ExposureDb = $exposureConn
    $env:Kafka__BootstrapServers = "localhost:$KafkaPort"
    $env:Kafka__Topic = 'claim-events'
    $env:Outbox__Enabled = 'true'
    $env:Urls = "http://127.0.0.1:$ApiPort"
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    $apiProcess = Start-Process -FilePath 'dotnet' -ArgumentList @($apiDll) -WorkingDirectory $apiProjectDir `
        -PassThru -RedirectStandardOutput $apiLog -RedirectStandardError $apiErr -WindowStyle Hidden

    # Worker process: exposure DB and Kafka consumer only.
    $env:ConnectionStrings__ClaimsDb = $null
    $env:Urls = $null
    $workerProcess = Start-Process -FilePath 'dotnet' -ArgumentList @($workerDll) -WorkingDirectory $workerProjectDir `
        -PassThru -RedirectStandardOutput $workerLog -RedirectStandardError $workerErr -WindowStyle Hidden

    # Restore the caller's environment so child-process settings do not leak.
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') }

    Write-Host "3/4 Waiting for the Claims API on http://127.0.0.1:$ApiPort/health ..."
    if (-not (Wait-ForHttp -Url "http://127.0.0.1:$ApiPort/health" -TimeoutSeconds 120)) {
        throw "Claims API did not become healthy. See $apiLog and $apiErr."
    }
    if ($apiProcess.HasExited) { throw "Claims API exited early. See $apiLog and $apiErr." }
    Start-Sleep -Seconds 3
    if ($workerProcess.HasExited) { throw "Exposure Worker exited early. See $workerLog and $workerErr." }

    $env:CHUBB_E2E_BASE_URL = "http://127.0.0.1:$ApiPort"
    $env:CHUBB_TEST_ADMIN_CONN = "Host=localhost;Port=$PostgresPort;Database=postgres;Username=chubb;Password=chubb_dev"
    Write-Host '4/4 Running the xUnit suite (includes the Docker Compose full-lifecycle e2e test) ...'
    $testLog = Join-Path $e2eDir 'test.log'
    Push-Location $backendDir
    try {
        # backend/global.json opts into the Microsoft.Testing.Platform runner, so run from this directory.
        $previousPreference = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try { & dotnet test Chubb.Claims.sln --no-build --no-restore *> $testLog } finally { $ErrorActionPreference = $previousPreference }
        $exitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }
    if (Test-Path $testLog) { Get-Content $testLog -Tail 12 }

    if ($exitCode -ne 0) {
        foreach ($log in @($apiLog, $apiErr, $workerLog, $workerErr)) {
            if (Test-Path $log) {
                Write-Host "--- $log (last 30 lines) ---"
                Get-Content $log -Tail 30
            }
        }
    }
}
catch {
    Write-Host "E2E run failed: $($_.Exception.Message)"
    throw
}
finally {
    [Environment]::SetEnvironmentVariable('CHUBB_E2E_BASE_URL', $null, 'Process')
    [Environment]::SetEnvironmentVariable('CHUBB_TEST_ADMIN_CONN', $null, 'Process')
    foreach ($process in @($workerProcess, $apiProcess)) {
        if ($null -ne $process -and -not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        }
    }
    if (-not $KeepUp) {
        $previousPreference = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try { & docker compose -f $composeFile -p $projectName down -v *> $null } finally { $ErrorActionPreference = $previousPreference }
    }
    else {
        Write-Host "Keeping the stack up. API logs: $apiLog ; Worker logs: $workerLog"
    }
}

exit $exitCode
