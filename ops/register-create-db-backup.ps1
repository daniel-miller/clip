# Registers the nightly database backup as a scheduled task.
#
# Owner and environment come from this script's own location: Clip's scripts deploy to
# c:\srv\opt\<owner>\<environment>\scripts\clip\, so the path already names both.
#
# Nightly backups run in live and in test. Test is backed up because, until Clip is live, test
# is where the data worth debugging against is, and a workstation refreshes its own database
# from it with tools\fetch-db-backup.ps1. The script ships to every environment because
# Clip.Ops is one package, so the guard below is what keeps any other copy from registering a
# task.
#
# The task goes in the Task Scheduler folder -TaskFolder names, \Clip\ unless told otherwise.
# A server that groups its tasks by owner passes that folder instead. A task of the same name
# in a different folder stops the script, because registering it again would run it twice.
#
# Run elevated: Register-ScheduledTask needs administrator rights.
[CmdletBinding()]
param(
    [string] $Owner,
    [string] $Environment,
    # 05:30 in live and 05:45 in test unless told otherwise: the two share a server, and so
    # must not share a time.
    [string] $At,

    # The off-host copy's config, holding the R2 write token and the age recipient. See
    # db-backup.example.json. Omitted, the task dumps to the local folder and ships nothing.
    [string] $ConfigPath,

    # The data volume's folder. The same one setup-environment.ps1 was given.
    [string] $DataRoot = 'e:\srv\host',

    [string] $TaskFolder = '\Clip\'
)

$ErrorActionPreference = 'Stop'

# ...\<owner>\<environment>\scripts\clip -> ...\<owner>\<environment>
$envRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

if (-not $Environment) { $Environment = Split-Path -Leaf $envRoot }
if (-not $Owner) { $Owner = Split-Path -Leaf (Split-Path -Parent $envRoot) }

# A closing backslash would escape the quote after it in the task's command line.
$DataRoot = $DataRoot.TrimEnd('\')

# Deliberately no bypass switch. Registering this anywhere else is a decision, and a decision
# should look like an edit to this list rather than a flag somebody passes once at 2am.
$allowedEnvironments = @('live', 'test')

if ($Environment -notin $allowedEnvironments) {
    throw "Refusing to register: nightly backups run in $($allowedEnvironments -join ', ') only, " +
          "and this copy resolves to '$Environment' from $PSScriptRoot."
}

if (-not $At) { $At = if ($Environment -eq 'live') { '05:30' } else { '05:45' } }

$scriptPath = Join-Path $PSScriptRoot 'create-db-backup.ps1'
if (-not (Test-Path $scriptPath)) { throw "Not found: $scriptPath" }

# Scheduled task labels are owner-first: <owner>-<environment>-<job>. The job names Clip,
# because the owner's other apps can have database backups of their own.
$taskName = "$Owner-$Environment-create_clip_db_backup"

# Task Scheduler wants the folder with a backslash at each end.
$TaskFolder = '\' + $TaskFolder.Trim('\') + '\'

$elsewhere = @(Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue |
        Where-Object TaskPath -ne $TaskFolder)
if ($elsewhere) {
    throw ("{0} is already registered in {1}. Pass -TaskFolder '{1}' to replace it there, " +
        "or unregister it first.") -f $taskName, $elsewhere[0].TaskPath
}

Write-Host "Owner   : $Owner"
Write-Host "Env     : $Environment"
Write-Host "Script  : $scriptPath"
Write-Host "Data    : $DataRoot"
Write-Host "Task    : $TaskFolder$taskName"

# Checked here rather than left to fail at 05:30 in a task nobody is watching. A task
# registered without the config dumps locally and ships nothing while reporting success.
if ($ConfigPath) {
    if (-not (Test-Path $ConfigPath)) { throw "Config not found: $ConfigPath" }
    $ConfigPath = (Resolve-Path $ConfigPath).Path
    Write-Host "Copy    : $ConfigPath"
}
else {
    Write-Host "Copy    : none - the backup stays on this host"
}
Write-Host ""

$copyArgument = if ($ConfigPath) { " -ConfigPath `"$ConfigPath`"" } else { '' }

# PowerShell 7 by full path, never powershell.exe: these scripts use 7+ syntax and Windows
# PowerShell 5.1 fails them only at run time.
$action = New-ScheduledTaskAction `
    -Execute 'C:\Program Files\PowerShell\7\pwsh.exe' `
    -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$scriptPath`" -DataRoot `"$DataRoot`"$copyArgument" `
    -WorkingDirectory $PSScriptRoot

# Local time, on the server's clock. Pick a time clear of any other backup on the same server,
# so the two do not compete for the disk.
$trigger = New-ScheduledTaskTrigger -Daily -At $At

$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -RunOnlyIfNetworkAvailable `
    -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit ([TimeSpan]::FromHours(1))

$principal = New-ScheduledTaskPrincipal `
    -UserId 'SYSTEM' `
    -LogonType ServiceAccount `
    -RunLevel Highest

Register-ScheduledTask `
    -TaskPath $TaskFolder `
    -TaskName $taskName `
    -Action $action `
    -Trigger $trigger `
    -Settings $settings `
    -Principal $principal `
    -Description "Backs up the $Owner $Environment Clip database to $DataRoot\$Owner\$Environment\backups\clip with 10-day retention. Fires daily at $At local." `
    -Force | Out-Null

Write-Host "Registered $TaskFolder$taskName" -ForegroundColor Green

# Prerequisites on the server:
#   1. create-db-backup.ps1 sits beside this script - both ship in Clip.Ops
#   2. pg_dump is on PATH and PGPASSWORD is available to the SYSTEM account
#   3. for the off-host copy, age.exe and rclone.exe beside the scripts
#
# Verification:
#   Start-ScheduledTask -TaskPath '\Clip\' -TaskName '<owner>-<env>-create_clip_db_backup'
#   Get-ScheduledTask   -TaskPath '\Clip\' -TaskName '<owner>-<env>-create_clip_db_backup' | Get-ScheduledTaskInfo | Select-Object LastRunTime, LastTaskResult, NextRunTime
#
# To remove later:
#   Unregister-ScheduledTask -TaskPath '\Clip\' -TaskName '<owner>-<env>-create_clip_db_backup' -Confirm:$false
