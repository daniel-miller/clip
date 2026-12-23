# Nightly PostgreSQL backup of a Clip database, with a 10-day retention sweep, and an
# encrypted off-host copy when a config is given.
#
# Owner and environment come from this script's own location rather than from constants.
# Clip's scripts deploy to c:\srv\opt\<owner>\<environment>\scripts\clip\, so the path already
# names both, and the database and backup folder follow from them: clip_<environment> under
# e:\srv\host\<owner>\<environment>\backups\clip, or under another folder with -DataRoot.
#
# Registered by register-create-db-backup.ps1, in live and in test.
[CmdletBinding()]
param(
    [string] $Owner,
    [string] $Environment,
    [string] $Database,
    [string] $BackupFolder,

    # The data volume's folder. The same one setup-environment.ps1 was given.
    [string] $DataRoot = 'e:\srv\host',

    [string] $Server = 'localhost',
    [int]    $Port = 5432,
    [string] $Username = 'postgres',
    [string] $Password = $env:PGPASSWORD,

    [int]    $RetentionDays = 10,

    # The off-host copy. Absent, the dump stays on this host. See db-backup.example.json.
    [string] $ConfigPath,

    # Resolved from here, then beside this script, then PATH: one static binary beside the
    # script is the smallest thing that can be deployed.
    [string] $AgePath,
    [string] $RclonePath
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Password)) {
    throw 'Password required via -Password parameter or PGPASSWORD environment variable.'
}

# ...\<owner>\<environment>\scripts\clip -> ...\<owner>\<environment>
$envRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

if (-not $Environment) { $Environment = Split-Path -Leaf $envRoot }
if (-not $Owner) { $Owner = Split-Path -Leaf (Split-Path -Parent $envRoot) }

if (-not $Database) { $Database = "clip_$Environment" }
if (-not $BackupFolder) {
    $BackupFolder = Join-Path $DataRoot (Join-Path $Owner (Join-Path $Environment 'backups\clip'))
}

# pg_dump reads the password from PGPASSWORD. It is deliberately not cleared on exit: a .ps1
# mutating Env: mutates the caller's session, and the next script run in the same window
# would lose its password.
$env:PGPASSWORD = $Password

Write-Host "Owner    : $Owner"
Write-Host "Env      : $Environment"
Write-Host "Database : $Database"
Write-Host "Folder   : $BackupFolder"
Write-Host ""

if (-not (Test-Path $BackupFolder)) {
    New-Item -ItemType Directory -Path $BackupFolder -Force | Out-Null
    Write-Host "Created backup directory: $BackupFolder"
}

# Seconds resolution so two runs on one day never overwrite each other.
$timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$backupFile = Join-Path $BackupFolder "${Database}_$timestamp.backup"

Write-Host "Backing up '$Database' -> $backupFile" -ForegroundColor Cyan

# Custom format: compressed, and pg_restore can run it in parallel.
& pg_dump -h $Server -p $Port -U $Username -d $Database -F c -f $backupFile
if ($LASTEXITCODE -ne 0) { throw "pg_dump failed with exit code $LASTEXITCODE" }

$sizeMb = [math]::Round((Get-Item $backupFile).Length / 1MB, 2)
Write-Host "  Wrote $sizeMb MB" -ForegroundColor Green

# Retention sweep. Scoped to this database's own files so a shared backup folder never has
# one environment expiring another's archives.
$cutoff = (Get-Date).AddDays(-$RetentionDays)
$expired = Get-ChildItem $BackupFolder -Filter "$Database`_*.backup" -File |
    Where-Object { $_.LastWriteTime -lt $cutoff }

foreach ($old in $expired) {
    Remove-Item $old.FullName -Force
    Write-Host "  Removed old backup: $($old.Name)" -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "Backup complete. $($expired.Count) archive(s) older than $RetentionDays days removed." -ForegroundColor Green

# ── The off-host copy ────────────────────────────────────────────────────────
#
# A backup on the disk it protects is lost with that disk. The copy is encrypted before it
# leaves the host, with a public key: the dump holds every recipient's address and, for
# thirty days, the mail sent to them. The host can encrypt and ship; it cannot read the
# bucket back or decrypt anything, so a leaked token or a breached storage account yields
# nothing readable.

function Resolve-Tool {
    param([string] $Name, [string] $Explicit)

    if ($Explicit) {
        if (-not (Test-Path $Explicit)) { throw "No $Name at '$Explicit'." }
        return (Resolve-Path $Explicit).Path
    }

    $sidecar = Join-Path $PSScriptRoot "$Name.exe"
    if (Test-Path $sidecar) { return $sidecar }

    $found = Get-Command $Name -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }

    throw "$Name not found. Looked beside this script ($sidecar) and on PATH."
}

if (-not $ConfigPath) {
    Write-Host "No -ConfigPath, so the backup stays on this host." -ForegroundColor DarkGray
    return
}

if (-not (Test-Path $ConfigPath)) { throw "Config not found: $ConfigPath" }

$config = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json

foreach ($required in 'destination', 'age') {
    if (-not $config.PSObject.Properties[$required]) { throw "Config is missing '$required'." }
}
if (-not $config.destination.remote) { throw "Config is missing 'destination.remote'." }

# One recipient or several. age encrypts to every recipient given and any one of their keys
# decrypts. It has to be decided before the first dump, because re-encrypting a bucket of old
# backups later is not practical.
$recipients = @($config.age.recipient) | Where-Object { $_ }
if (-not $recipients) { throw "Config is missing 'age.recipient'." }

$age = Resolve-Tool -Name 'age' -Explicit $AgePath
$rclone = Resolve-Tool -Name 'rclone' -Explicit $RclonePath

# Encrypted beside the dump and removed afterwards. The plaintext .backup stays with its
# retention sweep, because that is what a local restore reads.
$encrypted = "$backupFile.age"

$recipientArgs = @()
foreach ($recipient in $recipients) { $recipientArgs += '--recipient'; $recipientArgs += $recipient }

Write-Host "Encrypting to $($recipients.Count) recipient(s) -> $(Split-Path -Leaf $encrypted)" -ForegroundColor Cyan
& $age --encrypt @recipientArgs --output $encrypted $backupFile
if ($LASTEXITCODE -ne 0) { throw "age failed with exit code $LASTEXITCODE" }

try {
    # Inline S3 configuration, so no rclone.conf holding a key lands on the host. Omitted
    # when the remote is a plain path, which is how the round trip is proved without
    # touching Cloudflare.
    if ($config.PSObject.Properties['r2'] -and $config.r2) {
        $env:RCLONE_S3_PROVIDER = 'Cloudflare'
        $env:RCLONE_S3_ENDPOINT = $config.r2.endpoint
        $env:RCLONE_S3_ACCESS_KEY_ID = $config.r2.accessKeyId
        $env:RCLONE_S3_SECRET_ACCESS_KEY = $config.r2.secretAccessKey
        $env:RCLONE_S3_ACL = 'private'
    }

    # The sub-prefix is structural, not configured: the lifecycle rule in Cloudflare is
    # written against daily/ by name, so a config that spelled it differently would ship
    # into a prefix nothing expires.
    $base = $config.destination.prefix
    $prefix = if ($base) { "$base/daily" } else { 'daily' }

    $target = "$($config.destination.remote)/$prefix/$(Split-Path -Leaf $encrypted)"

    # copyto, not copy: an exact destination name. Every object is new and dated, never
    # rewritten, which is what lets the bucket carry a lock.
    Write-Host "Shipping -> $target" -ForegroundColor Cyan
    & $rclone copyto $encrypted $target --s3-no-check-bucket --config ""
    if ($LASTEXITCODE -ne 0) { throw "rclone failed with exit code $LASTEXITCODE" }

    $shippedMb = [math]::Round((Get-Item $encrypted).Length / 1MB, 2)
    Write-Host "  Shipped $shippedMb MB" -ForegroundColor Green
}
finally {
    # The encrypted copy is a transfer artefact. Leaving it would double the disk this
    # script uses on the volume it is trying to protect.
    Remove-Item $encrypted -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Off-host copy complete." -ForegroundColor Green
