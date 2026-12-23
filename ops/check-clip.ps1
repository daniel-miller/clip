# The watchdog: asks Clip whether it can do its job, writes the answer down, and restarts the
# application pool in the two cases where a restart is the cure.
#
# Run every five minutes by the task register-check-clip.ps1 creates. Owner and environment
# come from this script's own location, c:\srv\opt\<owner>\<environment>\scripts\clip\.
#
# What it does about each answer:
#
#   ready                          one line in the log
#   no answer at all               the pool is started, or recycled if it claims to be running
#   the worker has stopped         the pool is recycled
#   anything else is not ready     logged, and nothing is restarted
#
# The last case is deliberate. A full disk, a database that is down, or mail overdue because
# the courier is refusing it are not fixed by a restart, and a restart in the middle of a
# batch is how a message gets sent twice. Those need a person, and this script's job is to
# make sure the log and the task's last result say so.
#
# Exit code 0 means ready. Anything else shows as a failed run in Task Scheduler.
[CmdletBinding()]
param(
    [string] $Owner,
    [string] $Environment,
    [string] $HostName,
    [string] $LogFolder,

    # The data volume's folder. The same one setup-environment.ps1 was given.
    [string] $DataRoot = 'e:\srv\host',

    # Ask somewhere other than the environment's own host name. For rehearsing.
    [string] $Url,

    # Report only. For running by hand to see what the watchdog sees.
    [switch] $NoRestart
)

$ErrorActionPreference = 'Stop'

# ...\<owner>\<environment>\scripts\clip -> ...\<owner>\<environment>
$envRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

if (-not $Environment) { $Environment = Split-Path -Leaf $envRoot }
if (-not $Owner) { $Owner = Split-Path -Leaf (Split-Path -Parent $envRoot) }
if (-not $LogFolder) {
    $LogFolder = Join-Path $DataRoot (Join-Path $Owner (Join-Path $Environment 'logs\clip-watchdog'))
}

# The API's own pool, which Octopus names <owner>.<environment>.clip.api. The site's pool only
# serves the web app's files, and restarting it cures nothing here.
$poolName = "$Owner.$Environment.clip.api"

if (-not (Test-Path $LogFolder)) { New-Item -ItemType Directory -Path $LogFolder -Force | Out-Null }
$logFile = Join-Path $LogFolder "watchdog-$(Get-Date -Format 'yyyyMMdd').log"

function Write-Log {
    param([string] $Message)
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $Message"
    Add-Content -Path $logFile -Value $line -Encoding utf8
    Write-Host $line
}

# The host name IIS answers on for this environment: the https binding of the site whose
# application runs in the API's pool. Read that way, the script names no host of its own. A
# site that answers on several names is asked on the first.
function Find-HostName {
    # Loaded directly: the IISAdministration module can fail to import under pwsh 7.
    Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $manager = [Microsoft.Web.Administration.ServerManager]::new()

    foreach ($site in $manager.Sites) {
        if (-not ($site.Applications | Where-Object ApplicationPoolName -eq $poolName)) { continue }

        $binding = $site.Bindings |
            Where-Object { $_.Protocol -eq 'https' -and $_.Host } |
            Select-Object -First 1
        if ($binding) { return $binding.Host }
    }

    return $null
}

if (-not $Url -and -not $HostName) {
    try {
        $HostName = Find-HostName
    }
    catch {
        Write-Log "CANNOT READ IIS for the host name: $($_.Exception.Message) Run elevated, or pass -HostName."
        exit 4
    }

    if (-not $HostName) {
        Write-Log "NO HOST NAME: no site with an https binding runs an application in the $poolName pool. Pass -HostName."
        exit 4
    }
}

$url = if ($Url) { $Url } else { "https://$HostName/api/diagnostic/ready" }

# A month of daily files is enough to see when something started.
Get-ChildItem $LogFolder -Filter 'watchdog-*.log' -File |
    Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-31) } |
    Remove-Item -Force -ErrorAction SilentlyContinue

function Restart-Pool {
    param([string] $Why)

    if ($NoRestart) {
        Write-Log "WOULD RESTART the $poolName pool: $Why (-NoRestart)"
        return
    }

    # Loaded directly: the IISAdministration module can fail to import under pwsh 7.
    Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $pool = [Microsoft.Web.Administration.ServerManager]::new().ApplicationPools[$poolName]
    if (-not $pool) {
        Write-Log "CANNOT RESTART: there is no application pool called $poolName."
        return
    }

    if ($pool.State -eq 'Started') {
        [void]$pool.Recycle()
        Write-Log "RECYCLED the $poolName pool: $Why"
    }
    else {
        [void]$pool.Start()
        Write-Log "STARTED the $poolName pool, which was $($pool.State): $Why"
    }
}

# Asked twice, a few seconds apart, before anything is restarted: one slow answer during a
# recycle or a busy moment is not an outage.
$response = $null
$failure = $null

foreach ($attempt in 1..2) {
    try {
        $response = Invoke-WebRequest $url -TimeoutSec 20 -SkipHttpErrorCheck
        $failure = $null
        break
    }
    catch {
        $failure = $_.Exception.Message
        Start-Sleep -Seconds 10
    }
}

if ($failure) {
    Write-Log "NO ANSWER from ${url}: $failure"
    Restart-Pool -Why 'the API did not answer'
    exit 2
}

try {
    $body = $response.Content | ConvertFrom-Json
}
catch {
    Write-Log "UNREADABLE answer from $url (HTTP $($response.StatusCode))."
    exit 3
}

if ($response.StatusCode -eq 200) {
    Write-Log "ready"
    exit 0
}

$failed = @($body.checks | Where-Object { -not $_.ok })
foreach ($check in $failed) {
    Write-Log "NOT READY $($check.name): $($check.detail)"
}

if ($failed.name -contains 'worker') {
    Restart-Pool -Why 'the worker has stopped going round'
}

exit 1
