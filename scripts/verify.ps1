param(
    [Parameter(Mandatory = $true)]
    [int]$Sprint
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

$dirty = git status --short
if ($dirty) {
    Write-Error "Working tree is not clean. Commit or discard changes before running verify.ps1.`n$dirty"
    exit 1
}

$commitSha = (git rev-parse HEAD).Trim()
$sdkVersion = (& $dotnet --version).Trim()
$timestamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$cloneDir = Join-Path $repoRoot "artifacts\verify\sprint-$Sprint-$timestamp"
$evidenceDir = Join-Path $repoRoot 'docs\evidence'
$evidenceFile = Join-Path $evidenceDir "sprint-$Sprint.txt"

New-Item -ItemType Directory -Force -Path $evidenceDir | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cloneDir) | Out-Null

$lines = New-Object System.Collections.Generic.List[string]
function Add-Line([string]$text) {
    $lines.Add($text)
    Write-Host $text
}

Add-Line "=== incident-copilot verification ==="
Add-Line "Sprint: $Sprint"
Add-Line "DateUtc: $((Get-Date).ToUniversalTime().ToString('o'))"
Add-Line "Commit: $commitSha"
Add-Line "DotnetSdk: $sdkVersion"
Add-Line "CloneDir: $cloneDir"
Add-Line ""

$failed = $false

function Run-Step([string]$title, [scriptblock]$cmd) {
    Add-Line ">>> $title"
    $global:LASTEXITCODE = 0
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $cmd 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $prevEap
    }
    foreach ($line in $output) {
        Add-Line $line
    }
    Add-Line "EXIT_CODE=$code"
    Add-Line ""
    if ($code -ne 0) {
        $script:failed = $true
    }
}

try {
    Run-Step "git clone --no-hardlinks . $cloneDir" { git clone --no-hardlinks $repoRoot $cloneDir }
    if (-not $failed) {
        Push-Location $cloneDir
        try {
            Run-Step 'dotnet restore --locked-mode' { & $dotnet restore --locked-mode }
            if (-not $failed) {
                Run-Step 'dotnet build -warnaserror --no-restore' { & $dotnet build -warnaserror --no-restore }
            }
            if (-not $failed) {
                Run-Step 'dotnet test --no-build' { & $dotnet test --no-build }
            }
            Run-Step 'git status --short' { git status --short }
        }
        finally {
            Pop-Location
        }
    }
}
finally {
    $lines | Set-Content -Path $evidenceFile -Encoding utf8
    if (Test-Path $cloneDir) {
        Remove-Item -Path $cloneDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "Evidence written to $evidenceFile"
if ($failed) {
    exit 1
}
exit 0
