param(
    [string]$KafkaHome = "C:\Kafka",
    [int]$Port = 9092
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = Split-Path -Parent $PSScriptRoot
$localKafka = Join-Path $repo '.local\kafka'
$dataDir = Join-Path $repo '.local\kafka-data'
$config = Join-Path $localKafka 'server.properties'
$template = Join-Path $KafkaHome 'config\server.properties'
$startScript = Join-Path $KafkaHome 'bin\windows\kafka-server-start.bat'
$storageScript = Join-Path $KafkaHome 'bin\windows\kafka-storage.bat'

if (-not (Test-Path $template)) {
    throw "Kafka server.properties was not found under '$KafkaHome'. Pass -KafkaHome with your Kafka installation folder."
}

New-Item -ItemType Directory -Force -Path $localKafka | Out-Null

# Use a workspace-local log directory so an existing Kafka data directory is never touched.
$logDirValue = ($dataDir -replace '\\', '/')
$content = Get-Content $template -Raw
$content = [regex]::Replace($content, '(?m)^log\.dirs=.*$', [System.Text.RegularExpressions.MatchEvaluator] { param($m) "log.dirs=$logDirValue" })
Set-Content -Path $config -Value $content -Encoding ascii

$listening = Test-NetConnection -ComputerName 127.0.0.1 -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue
if (-not $listening) {
    if (-not (Test-Path (Join-Path $dataDir 'meta.properties'))) {
        Write-Host 'Formatting workspace-local Kafka KRaft storage ...'
        $uuidOutput = & $storageScript random-uuid 2>$null
        $clusterId = ($uuidOutput | Where-Object { $_ -match '^[A-Za-z0-9_-]{20,}$' } | Select-Object -Last 1)
        if (-not $clusterId) { throw 'Could not generate a Kafka cluster id.' }
        & $storageScript format -t $clusterId -c $config --standalone --ignore-formatted | Out-Null
    }

    Write-Host "Starting Kafka on port $Port ..."
    $env:KAFKA_HEAP_OPTS = '-Xmx1G -Xms1G'
    Start-Process -FilePath 'cmd.exe' `
        -ArgumentList '/c', "`"$startScript`" `"$config`"" `
        -WorkingDirectory $KafkaHome `
        -WindowStyle Minimized

    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Seconds 1
        if (Test-NetConnection -ComputerName 127.0.0.1 -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue) { break }
    }
}

if (-not (Test-NetConnection -ComputerName 127.0.0.1 -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue)) {
    throw "Kafka did not start on localhost:$Port. Check the minimised Kafka window for details."
}

Write-Host "Kafka is ready on localhost:$Port (topic claim-events is created automatically)."
