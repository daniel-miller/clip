param(
    # Clip.Api, and the web dev server once web/ exists.
    [int[]]$Ports = @(5155, 5175)
)

$ErrorActionPreference = 'Continue'

$repoRoot = Split-Path -Parent $PSScriptRoot

# Snapshot every process once. Used three ways: matching launcher wrappers,
# walking descendant trees, and protecting this script's own ancestor chain.
$all = Get-CimInstance Win32_Process |
    Select-Object ProcessId, ParentProcessId, Name, CommandLine

$byId = @{}
$byParent = @{}
foreach ($p in $all) {
    $procId = [int]$p.ProcessId
    $parentId = [int]$p.ParentProcessId
    $byId[$procId] = $p
    if (-not $byParent.ContainsKey($parentId)) {
        $byParent[$parentId] = [System.Collections.Generic.List[int]]::new()
    }
    $byParent[$parentId].Add($procId)
}

# Never kill this script's own process or anything above it, even if it
# matches the launcher signature (e.g. stop.ps1 invoked via pwsh -Command).
$protected = [System.Collections.Generic.HashSet[int]]::new()
$cursor = $PID
while ($cursor -and $byId.ContainsKey($cursor) -and $protected.Add($cursor)) {
    $cursor = [int]$byId[$cursor].ParentProcessId
}

$seeds = [System.Collections.Generic.HashSet[int]]::new()

# Launcher wrappers from tools/start.ps1: hidden pwsh -NonInteractive whose
# command references this repo. Catches orphaned stacks even after vite has
# drifted off its default port.
foreach ($p in $all) {
    if ($p.Name -notin @('pwsh.exe', 'powershell.exe')) { continue }
    if (-not $p.CommandLine) { continue }
    if ($p.CommandLine -notmatch '(?i)-NonInteractive') { continue }
    if ($p.CommandLine.IndexOf($repoRoot, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
    [void]$seeds.Add([int]$p.ProcessId)
}

# Port listeners, as a fallback for anything started outside start.ps1.
foreach ($port in $Ports) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty OwningProcess -Unique |
        ForEach-Object { [void]$seeds.Add([int]$_) }
}

# Expand each seed to its full descendant tree (npm shim, cmd, vite,
# esbuild service, dotnet children) so nothing survives holding log handles.
$targets = [System.Collections.Generic.HashSet[int]]::new()
$queue = [System.Collections.Generic.Queue[int]]::new()
foreach ($s in $seeds) { $queue.Enqueue($s) }
while ($queue.Count -gt 0) {
    $current = $queue.Dequeue()
    if ($protected.Contains($current)) {
        Write-Warning "Skipping pid $current - it is this script's own process chain."
        continue
    }
    if (-not $targets.Add($current)) { continue }
    if ($byParent.ContainsKey($current)) {
        foreach ($child in $byParent[$current]) { $queue.Enqueue($child) }
    }
}

if ($targets.Count -eq 0) {
    Write-Host 'Nothing running.' -ForegroundColor DarkGray
    return
}

foreach ($targetId in $targets) {
    $name = if ($byId.ContainsKey($targetId)) { $byId[$targetId].Name } else { 'unknown' }
    if (-not (Get-Process -Id $targetId -ErrorAction SilentlyContinue)) {
        Write-Host "Pid $targetId ($name) already exited." -ForegroundColor DarkGray
        continue
    }
    Stop-Process -Id $targetId -Force -ErrorAction SilentlyContinue
    if ($?) {
        Write-Host "Stopped pid $targetId ($name)" -ForegroundColor Green
    } else {
        Write-Warning "Failed to stop pid $targetId ($name)"
    }
}
