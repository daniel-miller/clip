# Registers the watchdog, check-clip.ps1, as a scheduled task that runs every five minutes.
#
# Owner and environment come from this script's own location: Clip's scripts deploy to
# c:\srv\opt\<owner>\<environment>\scripts\clip\, so the path already names both. Register it
# in every environment: test needs watching as much as live, since it is where a broken
# release shows first.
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
    [int]    $EveryMinutes = 5,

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

if ($Environment -notin @('test', 'live')) {
    throw "This copy resolves to environment '$Environment' from $PSScriptRoot, which is not test or live."
}

$scriptPath = Join-Path $PSScriptRoot 'check-clip.ps1'
if (-not (Test-Path $scriptPath)) { throw "Not found: $scriptPath" }

# Scheduled task labels are owner-first: <owner>-<environment>-<job>.
$taskName = "$Owner-$Environment-check_clip"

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
Write-Host "Task    : $TaskFolder$taskName, every $EveryMinutes minutes"
Write-Host ""

# PowerShell 7 by full path, never powershell.exe: these scripts use 7+ syntax and Windows
# PowerShell 5.1 fails them only at run time.
$action = New-ScheduledTaskAction `
    -Execute 'C:\Program Files\PowerShell\7\pwsh.exe' `
    -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$scriptPath`" -DataRoot `"$DataRoot`"" `
    -WorkingDirectory $PSScriptRoot

# Once, starting now, repeating for ever. A daily trigger with a repetition would stop
# repeating at midnight on some Windows versions; this form does not.
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).Date `
    -RepetitionInterval (New-TimeSpan -Minutes $EveryMinutes)

# A check that hangs is ended before the next one is due, and two never run together.
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit ([TimeSpan]::FromMinutes([Math]::Max($EveryMinutes - 1, 2)))

# SYSTEM, because recycling an application pool needs administrator rights.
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
    -Description "Asks the $Owner $Environment Clip API whether it is ready every $EveryMinutes minutes, logs the answer under $DataRoot\$Owner\$Environment\logs\clip-watchdog, and restarts the API's application pool if the API or its worker has stopped." `
    -Force | Out-Null

Write-Host "Registered $TaskFolder$taskName" -ForegroundColor Green

# Verification:
#   & .\check-clip.ps1 -NoRestart
#   Start-ScheduledTask -TaskPath '\Clip\' -TaskName '<owner>-test-check_clip'
#   Get-ScheduledTask   -TaskPath '\Clip\' -TaskName '<owner>-test-check_clip' | Get-ScheduledTaskInfo | Select-Object LastRunTime, LastTaskResult, NextRunTime
#
# LastTaskResult 0 is ready; 1 is not ready, 2 is no answer, 3 is an unreadable answer, 4 is
# no host name to ask.
#
# To remove later:
#   Unregister-ScheduledTask -TaskPath '\Clip\' -TaskName '<owner>-test-check_clip' -Confirm:$false
