# Rebuild the local work database. Terminates existing connections, then drops
# and creates the database, restores a backup into it (pg_dump custom format),
# and applies any migrations newer than the backup.
#
#   -BackupFile    restore this file
#   -BackupFolder  restore the newest <SourceDatabase>_yyyyMMdd_HHmmss.backup in this folder
#   -Fresh         restore nothing: an empty database built from db/migrations alone
[CmdletBinding()]
param(
    [string] $BackupFile,
    [string] $BackupFolder,
    [switch] $Fresh,
    [string] $Database = 'clip_work',

    # The name the backups were taken under, which is the live database's and
    # not the local one's.
    [string] $SourceDatabase = 'clip_live',
    [string] $Server = 'localhost',
    [int]    $Port = 5432,
    [string] $Username = 'postgres',
    [string] $Password = $env:PGPASSWORD
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Password)) {
    throw 'Password required via -Password parameter or PGPASSWORD environment variable.'
}

# psql, pg_dump, and pg_restore all read the password from PGPASSWORD. The
# variable stays set in the caller's session afterward: it is the developer's
# own local password, and every db script in every repo reads the same source.
$env:PGPASSWORD = $Password

# Note: $BackupFile (the [string] parameter) and $backupFile are the same
# case-insensitive variable, so the FileInfo object goes in a differently named
# variable or it silently degrades to a string with no .FullName.
$backup = $null

if ($Fresh) {
    if ($BackupFile -or $BackupFolder) { throw '-Fresh restores nothing, so it cannot be combined with -BackupFile or -BackupFolder.' }
}
elseif ($BackupFile) {
    if (-not (Test-Path $BackupFile)) { throw "Backup file not found: $BackupFile" }
    $backup = Get-Item $BackupFile
}
elseif ($BackupFolder) {
    if (-not (Test-Path $BackupFolder)) { throw "Backup folder not found: $BackupFolder" }
    $pattern = '^' + [regex]::Escape($SourceDatabase) + '_\d{8}_\d{6}\.backup$'
    $backup = Get-ChildItem -Path $BackupFolder -Filter '*.backup' |
        Where-Object { $_.Name -match $pattern } |
        Sort-Object Name -Descending |
        Select-Object -First 1

    if (-not $backup) {
        throw "No backup file matching '${SourceDatabase}_yyyyMMdd_HHmmss.backup' found in $BackupFolder"
    }
}
else {
    throw 'Nothing to restore. Pass -BackupFile, -BackupFolder, or -Fresh for an empty database built from the migrations.'
}

if ($backup) {
    Write-Host "Restoring '$Database' from $($backup.FullName)..." -ForegroundColor Cyan

    # Validate the archive before dropping anything; a bad file caught after the
    # drop would leave an empty database.
    pg_restore -l $backup.FullName > $null
    if ($LASTEXITCODE -ne 0) {
        throw "Not a valid pg_restore archive: $($backup.FullName)"
    }
}
else {
    Write-Host "Rebuilding '$Database' from the migrations..." -ForegroundColor Cyan
}

$psqlBase = @('-h', $Server, '-p', $Port, '-U', $Username,
    '-v', 'ON_ERROR_STOP=1', '--quiet', '--no-psqlrc')

# Every psql call must be checked: an unnoticed DROP failure lets the restore
# run against the surviving database and merge into its data.
function Invoke-Psql {
    param(
        [string] $Sql,
        [string] $OnDatabase = 'postgres'
    )
    psql @psqlBase '-d' $OnDatabase '-c' $Sql
    if ($LASTEXITCODE -ne 0) { throw "psql failed against '$OnDatabase': $Sql" }
}

Invoke-Psql "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$Database' AND pid <> pg_backend_pid();" > $null
Invoke-Psql "DROP DATABASE IF EXISTS $Database;"
Invoke-Psql "CREATE DATABASE $Database;"

if ($backup) {
    # --no-owner / --no-privileges: the backup comes from the live server and
    # references roles that do not exist on a developer machine.
    pg_restore -h $Server -p $Port -U $Username -d $Database -F c --no-owner --no-privileges -j 4 $backup.FullName
    if ($LASTEXITCODE -ne 0) {
        throw "pg_restore failed with exit code $LASTEXITCODE"
    }
}

# The CLI owns migrations; the API never migrates on startup. It reads its
# connection string from config\appsettings.work.json, which has to name the
# same database this script just rebuilt.
$repoRoot = Split-Path -Parent $PSScriptRoot
$cliProject = Join-Path $repoRoot 'src\Clip.Cli\Clip.Cli.csproj'

Write-Host ""
Write-Host "Applying migrations via the CLI..." -ForegroundColor Cyan
dotnet run --project $cliProject -- migrate
if ($LASTEXITCODE -ne 0) {
    throw "migrate failed with exit code $LASTEXITCODE"
}

Write-Host ""
Write-Host "Database '$Database' is ready." -ForegroundColor Green
