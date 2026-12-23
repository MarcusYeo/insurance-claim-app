param(
    [int]$Port = 5433,
    [string]$PgBin = "C:\Program Files\PostgreSQL\18\bin"
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = Split-Path -Parent $PSScriptRoot
$localDir = Join-Path $repo '.local'
$dataDir = Join-Path $localDir 'pgdata'
$logFile = Join-Path $localDir 'pg.log'
$pgCtl = Join-Path $PgBin 'pg_ctl.exe'
$initdb = Join-Path $PgBin 'initdb.exe'
$psql = Join-Path $PgBin 'psql.exe'
$createdb = Join-Path $PgBin 'createdb.exe'

if (-not (Test-Path $pgCtl)) {
    throw "PostgreSQL binaries were not found at '$PgBin'. Pass -PgBin with your PostgreSQL bin folder."
}

New-Item -ItemType Directory -Force -Path $localDir | Out-Null

if (-not (Test-Path (Join-Path $dataDir 'PG_VERSION'))) {
    Write-Host "Initialising a workspace-local PostgreSQL cluster in $dataDir ..."
    $passwordFile = Join-Path $localDir 'pgpass.tmp'
    Set-Content -Path $passwordFile -Value 'chubb_dev' -NoNewline -Encoding ascii
    try {
        & $initdb -D $dataDir -U chubb --auth=scram-sha-256 --pwfile=$passwordFile -E UTF8 --locale=C | Out-Null
    }
    finally {
        Remove-Item $passwordFile -Force -ErrorAction SilentlyContinue
    }
}

$listening = Test-NetConnection -ComputerName 127.0.0.1 -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue
if (-not $listening) {
    Write-Host "Starting PostgreSQL on port $Port ..."
    # Launch in a separate hidden console so the server is not tied to this
    # shell (closing the terminal or pressing Ctrl+C must not stop Postgres),
    # and avoid piping pg_ctl output (the server would keep the pipe open).
    $pgCtlArgs = @('start', '-D', "`"$dataDir`"", '-l', "`"$logFile`"", '-o', "`"-p $Port`"", '-w')
    $startProcess = Start-Process -FilePath $pgCtl -ArgumentList $pgCtlArgs -WindowStyle Hidden -PassThru
    $startProcess.WaitForExit()
    if ($startProcess.ExitCode -ne 0) {
        throw "PostgreSQL failed to start (pg_ctl exit code $($startProcess.ExitCode)). See '$logFile' for details."
    }
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        if (Test-NetConnection -ComputerName 127.0.0.1 -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue) { break }
    }
}

$env:PGPASSWORD = 'chubb_dev'
$existing = & $psql -h localhost -p $Port -U chubb -d postgres -Atc "select datname from pg_database where datname in ('chubb_claims','chubb_exposure');"
foreach ($db in @('chubb_claims', 'chubb_exposure')) {
    if ($existing -notcontains $db) {
        & $createdb -h localhost -p $Port -U chubb $db
        Write-Host "Created database $db"
    }
}

Write-Host "PostgreSQL is ready on localhost:$Port (databases: chubb_claims, chubb_exposure)."
