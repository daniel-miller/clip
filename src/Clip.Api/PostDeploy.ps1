# Run by Octopus on the web server, from the folder it has just deployed this package to, after
# it has configured the site's /api application. Octopus runs a PostDeploy.ps1 it finds at the
# root of a package without being told to.
#
# The Octopus IIS step creates the application and its pool, but it cannot set the three things
# that keep Clip's worker alive, so this sets them on every deploy:
#
#   the pool starts with IIS and never stops for being idle
#   the application starts as soon as the pool does, without waiting for a request
#   the pool recycles once a day at 04:00, in place of every 29 hours through the working day
#
# The worker that sends scheduled mail lives in this process. A pool that stops when nobody is
# calling is a mailout that does not go.
#
# It also lets the pool write the folders the deployed appsettings.json names for logs,
# attachments and the shredder, creating any that are missing. That happens here and not at
# setup, because the pool's identity exists only once Octopus has created the pool.

$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot.TrimEnd('\')

# Loaded directly: the IISAdministration module can fail to import under pwsh 7.
Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
$manager = [Microsoft.Web.Administration.ServerManager]::new()

# The application is the one IIS serves from this folder. Found that way, the script needs no
# site or pool name from Octopus, and cannot touch an application it was not deployed as.
$served = @(foreach ($site in $manager.Sites) {
        foreach ($application in $site.Applications) {
            $path = [Environment]::ExpandEnvironmentVariables($application.VirtualDirectories['/'].PhysicalPath)
            if ($path.TrimEnd('\') -eq $here) {
                [pscustomobject]@{ Site = $site.Name; Application = $application }
            }
        }
    })
if ($served.Count -ne 1) {
    throw "Expected one IIS application served from $here, found $($served.Count)."
}

$application = $served[0].Application
$poolName = $application.ApplicationPoolName
$pool = $manager.ApplicationPools[$poolName]
if (-not $pool) { throw "The application $($served[0].Site)$($application.Path) names pool '$poolName', which does not exist." }

$pool.ManagedRuntimeVersion = ''
$pool.StartMode = 'AlwaysRunning'
$pool.ProcessModel.IdleTimeout = [TimeSpan]::Zero
$pool.Recycling.PeriodicRestart.Time = [TimeSpan]::Zero
if ($pool.Recycling.PeriodicRestart.Schedule.Count -eq 0) {
    [void]$pool.Recycling.PeriodicRestart.Schedule.Add([TimeSpan]::FromHours(4))
}
$application.SetAttributeValue('preloadEnabled', $true)
$manager.CommitChanges()

Write-Host "Pool $poolName always running, never idle, recycled at 04:00; $($served[0].Site)$($application.Path) preloaded."

# The folders come from the settings Octopus has just written, so they are always the ones the
# API will use.
$settings = Get-Content -LiteralPath (Join-Path $here 'appsettings.json') -Raw | ConvertFrom-Json
$folders = @(
    (Split-Path -Parent $settings.Serilog.WriteTo[0].Args.path),
    $settings.Clip.Attachments.Path,
    $settings.Clip.Couriers.Shredder.Path
) | Where-Object { $_ }

foreach ($folder in $folders) {
    if (-not (Test-Path $folder)) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
    & icacls $folder /grant "IIS AppPool\${poolName}:(OI)(CI)M" /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not let IIS AppPool\$poolName write $folder." }
    Write-Host "Pool $poolName may write $folder"
}
