$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$apiProj = Join-Path $repoRoot 'src\Clip.Api\Clip.Api.csproj'
$cliProj = Join-Path $repoRoot 'src\Clip.Cli\Clip.Cli.csproj'
$workConfig = Join-Path $repoRoot 'config\appsettings.work.json'
$apiUrl = 'http://localhost:5155'
$webDir = Join-Path $repoRoot 'web'
$webUrl = 'http://localhost:5175'
# Logs under tmp/logs/<subsystem>/ (one directory per subsystem), gitignored
# via tmp/; tools/ stays clean of runtime files.
$logDir = Join-Path $repoRoot 'tmp\logs'

function Start-Background {
    param(
        [string]$Title,
        [string]$Subsystem,
        [string]$WorkDir,
        [string]$Command
    )
    $subsystemDir = Join-Path $logDir $Subsystem
    if (-not (Test-Path $subsystemDir)) { New-Item -ItemType Directory -Path $subsystemDir -Force | Out-Null }
    $stdout = Join-Path $subsystemDir 'out.log'
    $stderr = Join-Path $subsystemDir 'err.log'
    $script = "Set-Location '$WorkDir'; $Command"
    $proc = Start-Process -FilePath 'pwsh' `
        -ArgumentList '-NoLogo', '-NonInteractive', '-Command', $script `
        -WindowStyle Hidden `
        -RedirectStandardOutput $stdout `
        -RedirectStandardError $stderr `
        -PassThru
    Write-Host "  $Title pid $($proc.Id), log $stdout" -ForegroundColor Green
}

# Clip.Api refuses to start without its connection string, which is the right
# behaviour for the app and the wrong thing to discover from a log file. Check
# first and stop with an explanation instead.
function Test-ClipConfigured {
    if (-not (Test-Path $workConfig)) {
        Write-Warning "Not starting Clip.Api - config\appsettings.work.json not found. See README.md, 'Running locally'."
        return $false
    }

    try {
        $work = Get-Content -LiteralPath $workConfig -Raw | ConvertFrom-Json
    } catch {
        Write-Warning "Not starting Clip.Api - config\appsettings.work.json is not valid JSON."
        return $false
    }

    if ([string]::IsNullOrWhiteSpace($work.Clip.Database.ConnectionString)) {
        Write-Warning "Not starting Clip.Api - Clip:Database:ConnectionString (PostgreSQL) is not set in config\appsettings.work.json."
        return $false
    }

    return $true
}

if (-not (Test-ClipConfigured)) { return }

Write-Host ""
Write-Host "Applying pending migrations..." -ForegroundColor Cyan
dotnet run --project $cliProj -- migrate
if ($LASTEXITCODE -ne 0) { throw "Migration failed (exit $LASTEXITCODE). Clip.Api not started." }

Write-Host ""
Write-Host "Starting services (hidden)..." -ForegroundColor Cyan

# launchSettings.json is per-developer and gitignored, so the port is set here
# and a fresh clone listens where stop.ps1 expects it.
#
# The log path is set here too. appsettings.json names it relative, and dotnet run
# starts the app in the project folder, which would put the file under src\.
$apiLog = Join-Path $logDir 'api\serilog-.log'
Start-Background -Title 'Clip.Api' -Subsystem 'api' -WorkDir $repoRoot `
    -Command "`$env:Serilog__WriteTo__0__Args__path = '$apiLog'; dotnet run --project '$apiProj' --no-launch-profile --urls $apiUrl"

# The web app, once its packages are installed. --strictPort makes a taken port an error in
# the log and not a quiet move to another one, which is where stop.ps1 would lose it.
if (Test-Path (Join-Path $webDir 'node_modules')) {
    Start-Background -Title 'Clip web' -Subsystem 'web' -WorkDir $webDir `
        -Command "npm run dev -- --strictPort"
} else {
    Write-Warning "Not starting the web app - run 'npm install' in web\ first."
}

Write-Host ""
Write-Host "URLs:" -ForegroundColor Green
Write-Host "  Clip web   $webUrl"
Write-Host "  Clip API   $apiUrl/diagnostic/health"
Write-Host ""
Write-Host "Logs in $logDir" -ForegroundColor DarkGray
Write-Host "Tail with: Get-Content '$logDir\api\out.log' -Wait" -ForegroundColor DarkGray
Write-Host "Stop with: .\tools\stop.ps1" -ForegroundColor DarkGray
