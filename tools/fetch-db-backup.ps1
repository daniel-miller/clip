<#
.SYNOPSIS
    Downloads the newest encrypted database backup of test, or of live, from
    Cloudflare R2 and decrypts it, and with -Restore rebuilds the local work
    database from it.

.DESCRIPTION
    The reverse of the off-host copy in ops/create-db-backup.ps1. Lists daily/
    in the backup bucket, picks the newest clip_<environment>_yyyyMMdd_HHmmss
    .backup.age object, downloads it, decrypts it with the age private key, and
    validates the result is a readable pg_restore archive.

    Without -Restore it stops there. restore-database.ps1 drops the target
    database before it restores, so nothing reaches it until the archive has
    been checked here: a download that silently produced a truncated file would
    otherwise destroy the local database before anything noticed. -Restore
    hands the checked file straight on, so one command takes you from test to a
    rebuilt local database:

        ./tools/fetch-db-backup.ps1 -Restore

    Test and live are both backed up nightly into the one bucket, and their
    objects are told apart by the database's name. Test is the default.

.EXAMPLE
    # Newest test backup, downloaded, decrypted and restored into the local database.
    ./tools/fetch-db-backup.ps1 -Restore

.EXAMPLE
    # The same from live.
    ./tools/fetch-db-backup.ps1 -Environment live -Restore

.EXAMPLE
    # Download and decrypt only.
    ./tools/fetch-db-backup.ps1

.EXAMPLE
    # See what the bucket holds for test without downloading anything.
    ./tools/fetch-db-backup.ps1 -List

.EXAMPLE
    # A specific day, when the newest is not the one wanted.
    ./tools/fetch-db-backup.ps1 -ObjectName 'clip_test_20261213_054500.backup.age' -Restore

.NOTES
    Requires age.exe, rclone.exe and pg_restore on PATH.

    The age private key is the hard prerequisite. The server encrypts to its
    public key and cannot decrypt; the private key is kept off the server and
    out of the bucket and the repo. Without it nothing in the bucket can be
    read.

    The R2 credentials are a read token, not the server's write token. They are
    read from the environment or from -ConfigPath and passed to rclone through
    environment variables, never on the command line, so they stay out of the
    process list and out of shell history. -ConfigPath has the same shape as
    ops/db-backup.example.json; only r2 and destination.remote are read.

    The decrypted output is a full copy of the environment's data: every
    recipient's address and, for as long as the bodies are retained, the mail
    sent to them. From live those are real people.
    It is written unencrypted because pg_restore cannot read anything else.
    Delete it when the work that needed it is done.
#>
[CmdletBinding()]
param(
    # Whose backup to fetch: the server names each database clip_<environment>.
    [ValidateSet('test', 'live')]
    [string]$Environment     = 'test',

    [string]$SecretsPath     = 'C:\base\me\secrets',

    # Read after $SecretsPath so it can default beneath it. Explicit parameters
    # and the environment both win over this file.
    [string]$ConfigPath,

    [string]$Endpoint        = $env:R2_ENDPOINT,
    # Defaulted after the config file is read, not here: a non-empty default
    # would make the config's own bucket name unreachable and ignore it in
    # silence.
    [string]$Bucket,
    [string]$AccessKeyId     = $env:R2_ACCESS_KEY_ID,
    [string]$SecretAccessKey = $env:R2_SECRET_ACCESS_KEY,

    # age identity (private key) file. Defaults beneath $SecretsPath.
    [string]$IdentityFile,

    # Defaults to tmp\data\backups in this clone, which is ignored by git.
    [string]$OutputFolder,

    # Fetch one named object instead of the newest.
    [string]$ObjectName,

    # List the bucket and exit. Downloads nothing, decrypts nothing.
    [switch]$List,

    # Re-download even when a ciphertext of the right size is already present.
    [switch]$Force,

    # Keep the .age file after a successful decrypt. Off by default: it is
    # re-downloadable, and a second copy of live data on disk is a second thing
    # to remember to delete.
    [switch]$KeepEncrypted,

    # Hand the validated file to tools/restore-database.ps1, which rebuilds the
    # local database from it and applies any newer migrations.
    [switch]$Restore,

    # Passed through to restore-database.ps1 with -Restore. Checked before the
    # download, so a missing password costs nothing but a message.
    [string]$Password        = $env:PGPASSWORD
)

$ErrorActionPreference = 'Stop'

# The prefix create-db-backup.ps1 ships into. Structural there, so fixed here.
$Prefix = 'daily'

# Only the environment is pinned, because test and live share the bucket. The
# rest of the database's name is matched on shape: a pinned prefix would not
# fail loudly after a rename; it would match nothing and report an empty bucket,
# which reads as a missing backup rather than as a filter that stopped matching.
$ObjectRegex = "^[A-Za-z0-9_]+_${Environment}_\d{8}_\d{6}\.backup\.age`$"

function Assert-Executable {
    param([string]$Name)
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if (-not $cmd) {
        throw "$Name not found on PATH. Install and rerun."
    }
    Write-Host ("{0,-10} -> {1}" -f $Name, $cmd.Source)
}

# rclone writes NOTICE lines to stderr on a perfectly good run. Merging them
# into stdout turns valid JSON into something ConvertFrom-Json rejects, so
# stderr goes to its own file and is only read when the exit code is non-zero.
function Invoke-Rclone {
    param(
        [string[]] $Arguments,
        [string]   $FailureContext
    )
    $errPath = [System.IO.Path]::GetTempFileName()
    try {
        $out  = & rclone @Arguments 2>$errPath
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            $err = (Get-Content $errPath -Raw -ErrorAction SilentlyContinue) ?? ''
            throw "$FailureContext failed with exit code $code`: $($err.Trim())"
        }
        return $out
    }
    finally {
        Remove-Item $errPath -Force -ErrorAction SilentlyContinue
    }
}

if (-not $ConfigPath)   { $ConfigPath   = Join-Path $SecretsPath 'clip-secrets.json' }
if (-not $IdentityFile) { $IdentityFile = Join-Path $SecretsPath 'clip-backup.key' }
if (-not $OutputFolder) {
    $OutputFolder = Join-Path (Split-Path -Parent $PSScriptRoot) 'tmp\data\backups'
}

if ($Restore -and $List) {
    throw '-Restore and -List cannot be combined: -List downloads nothing to restore.'
}
if ($Restore -and [string]::IsNullOrWhiteSpace($Password)) {
    throw 'Password required via -Password parameter or PGPASSWORD environment variable.'
}

Assert-Executable -Name 'rclone'
if (-not $List) {
    Assert-Executable -Name 'age'
    # Checked here rather than after the download. pg_restore is what validates
    # the decrypted archive at the end, and discovering it is missing after the
    # transfer wastes the transfer.
    Assert-Executable -Name 'pg_restore'
}

# Only fills what is still empty, so the parameters and the environment keep
# precedence over the file.
if (Test-Path $ConfigPath) {
    $fileConfig = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json
    $r2 = $fileConfig.PSObject.Properties['r2']?.Value
    if ($r2) {
        if (-not $Endpoint)        { $Endpoint        = $r2.endpoint }
        if (-not $AccessKeyId)     { $AccessKeyId     = $r2.accessKeyId }
        if (-not $SecretAccessKey) { $SecretAccessKey = $r2.secretAccessKey }
    }
    # The server's config names the bucket as an rclone remote, ':s3:<bucket>'.
    $remote = $fileConfig.PSObject.Properties['destination']?.Value?.remote
    if (-not $Bucket -and $remote -match '^:s3:(.+)$') { $Bucket = $Matches[1] }
    Write-Host "Credentials taken from $ConfigPath."
}
elseif (-not ($Endpoint -and $AccessKeyId -and $SecretAccessKey)) {
    throw "Config file not found: $ConfigPath. Supply -Endpoint, -AccessKeyId and -SecretAccessKey, or set R2_ENDPOINT, R2_ACCESS_KEY_ID and R2_SECRET_ACCESS_KEY."
}

if (-not $Bucket) { $Bucket = 'clip-db-backups' }

foreach ($pair in @(
    @{ Name = 'Endpoint';        Value = $Endpoint },
    @{ Name = 'AccessKeyId';     Value = $AccessKeyId },
    @{ Name = 'SecretAccessKey'; Value = $SecretAccessKey })) {
    if (-not $pair.Value) {
        throw "$($pair.Name) is empty. Pass it, set the matching R2_* environment variable, or populate $ConfigPath."
    }
}

# Checked before the download rather than before the decrypt, so a missing key
# costs nothing but a message. Without it the ciphertext is inert.
if (-not $List -and -not (Test-Path $IdentityFile)) {
    throw "age identity file not found: $IdentityFile. Pass -IdentityFile. The private key is not in the repo or the bucket, and without it nothing in the bucket can be read."
}

$plainPath = $null

try {
    $env:RCLONE_S3_PROVIDER          = 'Cloudflare'
    $env:RCLONE_S3_ENDPOINT          = $Endpoint
    $env:RCLONE_S3_ACCESS_KEY_ID     = $AccessKeyId
    $env:RCLONE_S3_SECRET_ACCESS_KEY = $SecretAccessKey

    $source = ":s3:$Bucket/$Prefix"

    Write-Host "Listing $source ..."
    $listing = Invoke-Rclone -Arguments @('lsjson', $source, '--config', '') `
        -FailureContext "rclone lsjson against '$Bucket/$Prefix'"

    $objects = @(($listing -join "`n") | ConvertFrom-Json)
    $backups = @($objects |
        Where-Object { $_.Name -match $ObjectRegex } |
        Sort-Object Name -Descending)

    if (-not $backups) {
        throw "No $Environment backup in '$Bucket/$Prefix': $($objects.Count) object(s) there, none named <database>_${Environment}_yyyyMMdd_HHmmss.backup.age. A nightly backup has to be registered in $Environment and have run once."
    }

    Write-Host "Found $($backups.Count) $Environment backup object(s)."

    if ($List) {
        $backups |
            Select-Object @{ n = 'Name'; e = { $_.Name } },
                          @{ n = 'SizeMB'; e = { [Math]::Round($_.Size / 1MB, 1) } },
                          @{ n = 'Modified'; e = { $_.ModTime } } |
            Format-Table -AutoSize
        return
    }

    if ($ObjectName) {
        $target = $backups | Where-Object { $_.Name -eq $ObjectName } | Select-Object -First 1
        if (-not $target) {
            throw "Object '$ObjectName' is not among the $Environment backups in '$Bucket/$Prefix'. Run with -List to see what is, and pass -Environment for the other environment's."
        }
    }
    else {
        $target = $backups[0]
    }

    $targetMB = [Math]::Round($target.Size / 1MB, 1)
    Write-Host "Selected $($target.Name) ($targetMB MB, modified $($target.ModTime))."

    if (-not (Test-Path $OutputFolder)) {
        New-Item -ItemType Directory -Path $OutputFolder -Force | Out-Null
    }
    $OutputFolder = (Resolve-Path $OutputFolder).Path

    $cipherPath = Join-Path $OutputFolder $target.Name
    $plainPath  = Join-Path $OutputFolder ($target.Name -replace '\.age$', '')

    # Ciphertext and plaintext both land here, and pg_dump custom format is
    # already compressed so age adds almost nothing: budget two copies.
    $needBytes = $target.Size * 2
    $drive = Get-PSDrive -Name (Split-Path -Qualifier $OutputFolder).TrimEnd(':') -ErrorAction SilentlyContinue
    if ($drive -and $drive.Free -lt $needBytes) {
        throw "Not enough free space on $($drive.Name): needs about $([Math]::Round($needBytes / 1MB, 1)) MB for the encrypted and decrypted copies, $([Math]::Round($drive.Free / 1MB, 1)) MB free."
    }

    $haveCipher = (Test-Path $cipherPath) -and ((Get-Item $cipherPath).Length -eq $target.Size)
    if ($haveCipher -and -not $Force) {
        Write-Host "Ciphertext already present at full size; skipping download. Pass -Force to re-download."
    }
    else {
        Write-Host "Downloading to $cipherPath ..."
        Invoke-Rclone `
            -Arguments @('copyto', "$source/$($target.Name)", $cipherPath,
                         '--s3-no-check-bucket', '--config', '') `
            -FailureContext "rclone download of '$($target.Name)'"

        # A short read decrypts to a truncated archive that restores dead, and
        # the restore is what drops the local database.
        $got = (Get-Item $cipherPath).Length
        if ($got -ne $target.Size) {
            throw "Downloaded $got bytes but the bucket reports $($target.Size). The transfer was short; the file has been left in place for inspection."
        }
        Write-Host "Downloaded $targetMB MB, size matches the bucket."
    }

    if (Test-Path $plainPath) { Remove-Item $plainPath -Force }
    Write-Host "Decrypting to $plainPath ..."
    & age --decrypt --identity $IdentityFile --output $plainPath $cipherPath
    if ($LASTEXITCODE -ne 0) {
        throw "age decryption failed with exit code $LASTEXITCODE. The key at $IdentityFile may not be the one the server encrypts to."
    }
    if (-not (Test-Path $plainPath)) { throw 'age reported success but produced no output file.' }

    # Validate before handing off. restore-database.ps1 runs the same check, but
    # it runs it in the script that drops the database, so failing here names
    # the download as the culprit instead.
    pg_restore -l $plainPath > $null
    if ($LASTEXITCODE -ne 0) {
        throw "Decrypted file is not a valid pg_restore archive: $plainPath"
    }

    if (-not $KeepEncrypted) {
        Remove-Item $cipherPath -Force -ErrorAction SilentlyContinue
    }

    $plainMB = [Math]::Round((Get-Item $plainPath).Length / 1MB, 1)
    Write-Host ''
    Write-Host "Ready: $plainPath ($plainMB MB), validated as a pg_restore archive." -ForegroundColor Green
}
finally {
    # Only the variables this script set. A .ps1 that clears an inherited
    # credential variable breaks the next script in the same session.
    Remove-Item Env:RCLONE_S3_PROVIDER,
                Env:RCLONE_S3_ENDPOINT,
                Env:RCLONE_S3_ACCESS_KEY_ID,
                Env:RCLONE_S3_SECRET_ACCESS_KEY `
                -ErrorAction SilentlyContinue
}

if ($Restore) {
    Write-Host ''
    # By path, never by "newest in the folder": an older -ObjectName fetch would
    # otherwise restore whatever newer file was already lying there.
    & (Join-Path $PSScriptRoot 'restore-database.ps1') -BackupFile $plainPath -Password $Password
}
else {
    Write-Host ''
    Write-Host 'Restore it with:' -ForegroundColor Cyan
    Write-Host "  ./tools/restore-database.ps1 -BackupFile '$plainPath'"
}

Write-Host ''
Write-Warning "$plainPath is unencrypted $Environment data: recipients' addresses and the mail sent to them. Delete it when you are done with it."
