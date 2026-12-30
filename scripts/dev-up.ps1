param(
    [switch]$SkipSetup
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$localDotnet = Join-Path $repoRoot '.dotnet\dotnet.exe'
if (Test-Path $localDotnet) {
    $env:DOTNET_ROOT = Join-Path $repoRoot '.dotnet'
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $dotnet = $localDotnet
} else {
    $dotnet = 'dotnet'
}

function New-RandomSqlPassword {
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'
    $bytes = New-Object byte[] 24
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $pw = -join ($bytes | ForEach-Object { $chars[$_ % $chars.Length] })
    return "Ic1!$pw"
}

$envPath = Join-Path $repoRoot '.env'
if (-not (Test-Path $envPath)) {
    $sa = New-RandomSqlPassword
    $diag = New-RandomSqlPassword
    $app = New-RandomSqlPassword
    @(
        "SA_PASSWORD=$sa"
        "DIAG_READER_PASSWORD=$diag"
        "COPILOT_APP_PASSWORD=$app"
    ) | Set-Content -Path $envPath -Encoding ascii
    Write-Host 'Created .env with random local passwords.'
}

docker compose up -d
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$containerName = if ($env:SQL_CONTAINER_NAME) { $env:SQL_CONTAINER_NAME } else { 'incident-copilot-sqlserver' }
Write-Host "Waiting for SQL Server container health ($containerName)..."
for ($i = 0; $i -lt 40; $i++) {
    $health = docker inspect --format='{{.State.Health.Status}}' $containerName 2>$null
    if ($health -eq 'healthy') {
        Write-Host 'SQL Server is healthy.'
        break
    }
    Start-Sleep -Seconds 3
}

if ($health -ne 'healthy') {
    throw "SQL Server did not become healthy in time (last status: $health)."
}

if (-not $SkipSetup) {
    $evalsProj = Join-Path $repoRoot 'src\IncidentCopilot.Evals\IncidentCopilot.Evals.csproj'
    if (Test-Path $evalsProj) {
        Get-Content $envPath | ForEach-Object {
            if ($_ -match '^([^#=]+)=(.*)$') {
                [Environment]::SetEnvironmentVariable($matches[1].Trim(), $matches[2].Trim(), 'Process')
            }
        }
        if ($env:SQL_PORT -and -not $env:SQL_HOST) {
            $env:SQL_HOST = "127.0.0.1,$($env:SQL_PORT)"
        }
        & $dotnet run --project $evalsProj -- setup
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}
