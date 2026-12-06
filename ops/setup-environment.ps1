# Creates what one Clip environment needs on this server before Octopus can deploy it: the data
# folders, and the database with a role of its own, in a tablespace on E:. Run once per
# environment, in an elevated pwsh on the server, before the first deploy. Running it again is
# safe: everything that exists is left as it is.
#
# Octopus does the rest: the IIS site and pools, the program files, the scripts, and the
# settings, which come from the Clip project's variables. The folders the API writes are
# granted to its pool by the API's own PostDeploy.ps1, because the pool exists only once
# Octopus has created it.
#
# After it, the layout is:
#
#   E:\srv\host\<owner>\<env>\logs\clip\            the API's log files
#   E:\srv\host\<owner>\<env>\logs\clip-watchdog\   the watchdog's log files
#   E:\srv\host\<owner>\<env>\attachments\clip\     files sent with dispatches
#   E:\srv\host\<owner>\<env>\shredder\clip\        mail the shredder kept
#   E:\srv\host\<owner>\<env>\backups\clip\         database dumps
#   E:\srv\host\<owner>\<env>\pgdata\clip\          the tablespace holding clip_<env>
#
# A new role's password is shown once, at the end, inside the connection string that goes into
# the Octopus variable Clip:Database:ConnectionString for this environment. It is written
# nowhere else.
[CmdletBinding()]
param(
    [string] $Environment,
    [string] $Owner = 'example',
    [string] $DataRoot = 'E:\srv\host',

    # The account the Postgres service runs as. It has to be able to write the tablespace
    # folder. Check with: (Get-CimInstance Win32_Service -Filter "Name like 'postgresql%'").StartName
    [string] $PostgresServiceAccount = 'NT AUTHORITY\NetworkService',

    [string] $Server = 'localhost',
    [int]    $Port = 5432,
    [string] $Username = 'postgres',
    [string] $Password = $env:PGPASSWORD
)

$ErrorActionPreference = 'Stop'

if ($Environment -notin @('test', 'live')) { throw "Pass -Environment test or -Environment live. Got '$Environment'." }
if ([string]::IsNullOrWhiteSpace($Password)) {
    throw 'Password required via -Password parameter or PGPASSWORD environment variable.'
}

# psql reads the password from PGPASSWORD. It is deliberately not cleared on exit: a .ps1
# mutating Env: mutates the caller's session.
$env:PGPASSWORD = $Password

$database = "clip_$Environment"      # the database, its owner role, and its tablespace
$dataDir = Join-Path $DataRoot (Join-Path $Owner $Environment)
$tablespaceDir = Join-Path $dataDir 'pgdata\clip'

Write-Host "Setting up Clip '$Environment' under $dataDir" -ForegroundColor Green
Write-Host ''

# ── Folders ──────────────────────────────────────────────────────────────────

$folders = 'logs\clip', 'logs\clip-watchdog', 'attachments\clip', 'shredder\clip', 'backups\clip', 'pgdata\clip' |
    ForEach-Object { Join-Path $dataDir $_ }
foreach ($folder in $folders) {
    if (-not (Test-Path $folder)) {
        New-Item -ItemType Directory -Path $folder -Force | Out-Null
        Write-Host "  Created $folder"
    }
}

# ── Database ─────────────────────────────────────────────────────────────────

$psql = @('-h', $Server, '-p', $Port, '-U', $Username, '-d', 'postgres',
    '-v', 'ON_ERROR_STOP=1', '--quiet', '--no-psqlrc', '--tuples-only', '--no-align')

function Invoke-Sql {
    param([string] $Sql)
    $result = & psql @psql -c $Sql
    if ($LASTEXITCODE -ne 0) { throw "psql failed: $Sql" }
    return ($result | Select-Object -First 1)
}

Write-Host ''
Write-Host "Database $database..." -ForegroundColor Cyan

# The tablespace puts this database's files on the data volume, and not on C: with the rest
# of the cluster. Postgres itself has to be able to write the folder.
& icacls $tablespaceDir /grant "${PostgresServiceAccount}:(OI)(CI)F" /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Could not grant $PostgresServiceAccount access to $tablespaceDir." }

if ((Invoke-Sql "select count(*) from pg_tablespace where spcname = '$database'") -eq '0') {
    Invoke-Sql "create tablespace $database location '$($tablespaceDir -replace '\\', '/')'" | Out-Null
    Write-Host "  Created tablespace $database at $tablespaceDir"
}

# The API signs in as a role of its own that owns its database and nothing else.
$rolePassword = $null
if ((Invoke-Sql "select count(*) from pg_roles where rolname = '$database'") -eq '0') {
    $rolePassword = -join ((1..40) | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
    Invoke-Sql "create role $database login password '$rolePassword'" | Out-Null
    Write-Host "  Created role $database"
}
else {
    Write-Host "  Role $database exists; its password is the one in the Octopus variable."
}

if ((Invoke-Sql "select count(*) from pg_database where datname = '$database'") -eq '0') {
    Invoke-Sql "create database $database owner $database tablespace $database" | Out-Null
    Write-Host "  Created database $database in tablespace $database"
}

Write-Host ''
Write-Host "Clip '$Environment' is ready for its first deploy." -ForegroundColor Green

if ($rolePassword) {
    Write-Host ''
    Write-Host "Set Clip:Database:ConnectionString for $Environment in the Octopus project Clip to:" -ForegroundColor Yellow
    Write-Host "  Host=$Server;Port=$Port;Database=$database;Username=$database;Password=$rolePassword"
    Write-Host 'It is shown only this once.' -ForegroundColor Yellow
}
