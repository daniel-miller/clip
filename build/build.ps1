# Builds a release of Clip and deploys it through Octopus.
#
#   .\build\build.ps1                            build the four packages into dist\ and stop
#   .\build\build.ps1 -Environment test          ...then deploy them to the test deployment
#   .\build\build.ps1 -Version 0.6.0 -Environment live
#                                                deploy a version already built, as it is,
#                                                with the project's current variables
#
# The four packages:
#
#   Clip.Api.<version>.zip   the web API, published
#   Clip.Web.<version>.zip   the operator web app, built
#   Clip.Cli.<version>.zip   the command-line tool, published, with the migrations
#   Clip.Ops.<version>.zip   the server scripts from ops\
#
# The Octopus project installs all four on the web server. It migrates the database with the
# CLI, deploys the web app as the site and the API as the site's /api application, and puts the
# scripts in the environment's scripts\clip folder. Its variables hold each environment's
# settings and secrets, which Octopus writes into appsettings.json at deploy time, so no
# package carries any. docs\deployment.md describes the deployment.
#
# Which Octopus, space, project, tenant and environment each deployment uses, and where it
# answers, is kept out of this repo, in the file -DeploymentsPath names.
# build\deployments.example.psd1 shows its shape. The project's lifecycle should run test before
# live, so live takes a version that test has run.
[CmdletBinding()]
param(
    # Where to deploy, by its name in the deployments file. Leave it out to build the packages
    # and stop.
    [string] $Environment,

    # The deployments file. It names the server and Octopus project Clip runs on, so it lives
    # outside this repo.
    [string] $DeploymentsPath = (Join-Path $PSScriptRoot '..\..\infra\clip\deployments.psd1'),

    # Give a version to build exactly that. Otherwise the next one is requested from Bump.
    # A version whose four zips are already in dist\ is deployed as it is, without a rebuild,
    # so live runs the bytes test ran.
    [string] $Version,

    [ValidateSet('major', 'minor', 'patch')]
    [string] $BumpLevel = 'patch',
    [string] $AppHandle = 'clip',

    # The Bump server that hands out versions, and the folder that holds its key
    # (bump-api-key.txt) and each deployment's Octopus address and key. Both defaults are
    # placeholders: set your own once, in your profile, with $PSDefaultParameterValues.
    [string] $BumpUrl = 'https://bump.example.com',
    [string] $SecretsPath = 'c:\temp\secrets',

    # A release is built from code whose tests pass. Skip only to rebuild a version that
    # was already tested.
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'

# The deployment, read before anything is built, so a name that is not in the file fails at
# once rather than after the tests and the publish.
$Octopus = $null
if ($Environment) {
    if (-not (Test-Path $DeploymentsPath)) {
        throw ("No deployments file at {0}. Pass -DeploymentsPath; build\deployments.example.psd1 " +
            "shows its shape.") -f $DeploymentsPath
    }
    $deployments = Import-PowerShellDataFile $DeploymentsPath
    if (-not $deployments.ContainsKey($Environment)) {
        throw "'$Environment' is not a deployment in $DeploymentsPath. It has: $($deployments.Keys -join ', ')."
    }
    $Octopus = $deployments[$Environment]
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repoRoot 'dist'
$solution = Join-Path $repoRoot 'clip.sln'
$webDir = Join-Path $repoRoot 'web'
$projects = [ordered]@{
    'Clip.Api' = Join-Path $repoRoot 'src\Clip.Api\Clip.Api.csproj'
    'Clip.Cli' = Join-Path $repoRoot 'src\Clip.Cli\Clip.Cli.csproj'
}
$packageIds = 'Clip.Api', 'Clip.Web', 'Clip.Cli', 'Clip.Ops'

# Run from web\ and stop at the first failure. npm is a script on Windows, so its exit code is
# the only thing that says it failed.
function Invoke-Web {
    param([string[]] $Arguments, [string] $Failure)
    Push-Location $webDir
    try {
        & npm @Arguments
        if ($LASTEXITCODE -ne 0) { throw $Failure }
    }
    finally {
        Pop-Location
    }
}

# Tests, then the four zips. Returns nothing; the zips are the result.
function Build-Packages {
    if (-not $SkipTests) {
        Write-Host ''
        Write-Host 'Running the tests...' -ForegroundColor Cyan
        dotnet test $solution --nologo --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed. Nothing was built.' }

        Write-Host ''
        Write-Host 'Checking the web app...' -ForegroundColor Cyan
        Invoke-Web -Arguments 'ci' -Failure 'npm ci failed. Is FONTAWESOME_NPM_AUTH_TOKEN set?'
        Invoke-Web -Arguments 'run', 'lint' -Failure 'The web app does not pass lint. Nothing was built.'
        Invoke-Web -Arguments 'test' -Failure 'The web app tests failed. Nothing was built.'
    }

    # Only this version's own files are replaced. Earlier versions stay in dist\.
    Get-ChildItem $distDir -Filter "Clip.*.$Version.zip" -File | Remove-Item -Force

    foreach ($name in $projects.Keys) {
        $publishDir = Join-Path $distDir "$name.publish"
        $zipPath = Join-Path $distDir "$name.$Version.zip"

        if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

        Write-Host ''
        Write-Host "Publishing $name..." -ForegroundColor Cyan
        dotnet publish $projects[$name] `
            --configuration Release `
            --output $publishDir `
            --nologo `
            --verbosity quiet `
            -p:Version=$Version
        if ($LASTEXITCODE -ne 0) { throw "Publish failed for $name." }

        # The local override holds this workstation's database password. It is excluded from
        # publishing by the project file; this is the second lock on the same door.
        foreach ($leaked in Get-ChildItem $publishDir -Filter 'appsettings.*work*.json' -File) {
            Write-Host "  Removing $($leaked.Name) from the publish output." -ForegroundColor Yellow
            Remove-Item $leaked.FullName -Force
        }

        Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath
        Remove-Item $publishDir -Recurse -Force

        Write-Host ("  -> {0} ({1:n1} MB)" -f $zipPath, ((Get-Item $zipPath).Length / 1MB)) -ForegroundColor Green
    }

    # The web app. The build typechecks first, and APP_VERSION is what the app shows as its own
    # version. It is put back afterwards: a script that changes Env: changes the caller's session.
    Write-Host ''
    Write-Host 'Building Clip.Web...' -ForegroundColor Cyan
    if (-not (Test-Path (Join-Path $webDir 'node_modules'))) {
        Invoke-Web -Arguments 'ci' -Failure 'npm ci failed. Is FONTAWESOME_NPM_AUTH_TOKEN set?'
    }

    $previousAppVersion = $env:APP_VERSION
    $env:APP_VERSION = $Version
    try {
        Invoke-Web -Arguments 'run', 'build' -Failure 'The web app did not build.'
    }
    finally {
        $env:APP_VERSION = $previousAppVersion
    }

    $webDist = Join-Path $webDir 'dist'
    if (-not (Test-Path (Join-Path $webDist 'web.config'))) {
        throw "The web build has no web.config in $webDist. It comes from web\public\web.config."
    }

    $webZip = Join-Path $distDir "Clip.Web.$Version.zip"
    Compress-Archive -Path (Join-Path $webDist '*') -DestinationPath $webZip
    Write-Host ("  -> {0} ({1:n1} MB)" -f $webZip, ((Get-Item $webZip).Length / 1MB)) -ForegroundColor Green

    # The server scripts and the examples of the files they read. Real configuration is never in
    # ops\, so there is nothing here to leak.
    $opsFiles = Get-ChildItem -Path (Join-Path $repoRoot 'ops') -File |
        Where-Object { $_.Extension -eq '.ps1' -or $_.Name -like '*.example.json' }
    if (-not $opsFiles) { throw 'No scripts found in ops\.' }

    $opsZip = Join-Path $distDir "Clip.Ops.$Version.zip"
    Compress-Archive -Path $opsFiles.FullName -DestinationPath $opsZip
    Write-Host ''
    Write-Host ("  -> {0} ({1} files)" -f $opsZip, $opsFiles.Count) -ForegroundColor Green
}

# Uploads the four packages, creates the release, deploys it to one environment, waits for the
# deployment, and then asks the API itself which version it is running.
function Publish-Release([string[]] $zipPaths) {
    $hostName = $Octopus.HostName

    Write-Host ''
    Write-Host "Deploying Clip $Version to $Environment ($hostName), through the $($Octopus.Space) space in Octopus" -ForegroundColor Green

    # The CLI reads its address and key from the environment. Both are put back afterwards,
    # because a script that changes Env: changes the session that ran it.
    $saved = @{}
    foreach ($key in 'OCTOPUS_URL', 'OCTOPUS_API_KEY', 'OCTOPUS_SPACE') {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key)
    }

    try {
        $env:OCTOPUS_URL = (Get-Content (Join-Path $SecretsPath "$($Octopus.SecretsFile)-url.txt") -TotalCount 1).Trim()
        $env:OCTOPUS_API_KEY = (Get-Content (Join-Path $SecretsPath "$($Octopus.SecretsFile)-key.txt") -TotalCount 1).Trim()
        $env:OCTOPUS_SPACE = $Octopus.Space

        # A version's packages never change once Octopus has them, because a release may
        # already point at them.
        foreach ($zipPath in $zipPaths) {
            Write-Host "  Uploading $(Split-Path $zipPath -Leaf)..." -ForegroundColor Cyan
            octopus package upload --package $zipPath --overwrite-mode IgnoreIfExists --no-prompt
            if ($LASTEXITCODE -ne 0) { throw "octopus package upload failed with exit code $LASTEXITCODE." }
        }

        # A release keeps the variables it was created with. So a release that exists is deployed
        # again with its variables refreshed, which is how a changed setting reaches Clip without
        # a new version, and how live gets live's current settings when a version is promoted.
        $releases = octopus release list --project $Octopus.Project --output-format json --no-prompt
        if ($LASTEXITCODE -ne 0) { throw "octopus release list failed with exit code $LASTEXITCODE." }
        $exists = [bool](($releases | Out-String | ConvertFrom-Json) | Where-Object Version -eq $Version)

        $deployArgs = @('--project', $Octopus.Project, '--version', $Version,
            '--environment', $Octopus.Environment, '--tenant', $Octopus.Tenant)
        if ($exists) {
            Write-Host "  Release $Version of $($Octopus.Project) exists; its variables will be refreshed." -ForegroundColor Cyan
            $deployArgs += '--update-variables'
        }
        else {
            Write-Host "  Creating release $Version of $($Octopus.Project)..." -ForegroundColor Cyan
            octopus release create --project $Octopus.Project --version $Version --package-version $Version --no-prompt
            if ($LASTEXITCODE -ne 0) { throw "octopus release create failed with exit code $LASTEXITCODE." }
        }

        # --no-prompt, because without it the CLI asks "Change additional options?" and waits.
        # The basic output is the deployment's task ID, which is what the wait below needs.
        Write-Host "  Deploying to $($Octopus.Environment) for tenant $($Octopus.Tenant)..." -ForegroundColor Cyan
        $output = octopus release deploy @deployArgs --no-prompt --output-format basic
        if ($LASTEXITCODE -ne 0) { throw "octopus release deploy failed with exit code $LASTEXITCODE." }

        $tasks = @($output | Select-String -Pattern 'ServerTasks-\d+' -AllMatches |
                ForEach-Object { $_.Matches.Value } | Select-Object -Unique)
        if ($tasks) {
            Write-Host "  Waiting for $($tasks -join ', ')..." -ForegroundColor Cyan
            octopus task wait @tasks --timeout 900
            if ($LASTEXITCODE -ne 0) { throw "The deployment did not succeed. See $($tasks -join ', ') in Octopus." }
        }
        else {
            Write-Host '  The CLI named no task to wait for, so the version check below waits instead.' -ForegroundColor Yellow
        }
    }
    finally {
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
    }

    # Octopus reports success when the files are in place and IIS is configured. Only the API
    # can say it started on its settings, and which version it is.
    $base = "https://$hostName/api"
    Write-Host "  Checking $base/diagnostic/version..." -ForegroundColor Cyan
    $deadline = (Get-Date).AddMinutes(3)
    $running = $null
    $lastError = $null
    do {
        try {
            $running = (Invoke-RestMethod "$base/diagnostic/version" -TimeoutSec 20).version
            if ($running -eq $Version) { break }
            $lastError = "it reports version $running"
        }
        catch {
            $lastError = $_.Exception.Message
        }
        Start-Sleep -Seconds 10
    } while ((Get-Date) -lt $deadline)

    if ($running -ne $Version) {
        throw ("Clip did not report version {0} within 3 minutes; {1}. The previous release can be " +
            "redeployed from the {2} project in Octopus.") -f $Version, $lastError, $Octopus.Project
    }
    Write-Host "  -> $base is running $Version." -ForegroundColor Green

    # Readiness is reported and not enforced: a full disk or an overdue dispatch is not something
    # a deploy caused or a rollback fixes, but whoever is deploying should see it.
    try {
        $ready = Invoke-WebRequest "$base/diagnostic/ready" -TimeoutSec 15 -SkipHttpErrorCheck
        $body = $ready.Content | ConvertFrom-Json
        Write-Host "  Readiness: $($body.status)" -ForegroundColor ($ready.StatusCode -eq 200 ? 'Green' : 'Yellow')
        foreach ($check in $body.checks) {
            Write-Host ("    {0,-12} {1} {2}" -f $check.name, ($check.ok ? 'ok ' : 'NOT'), $check.detail)
        }
    }
    catch {
        Write-Warning "Could not read readiness: $($_.Exception.Message)"
    }
}

if (-not $Version) {
    $keyFile = Join-Path $SecretsPath 'bump-api-key.txt'
    if (-not (Test-Path $keyFile)) {
        throw "No -Version given and no Bump key at $keyFile. Pass -Version, for example -Version 0.6.0."
    }

    $bump = $BumpUrl.TrimEnd('/')
    Write-Host "Requesting $BumpLevel bump for $AppHandle from $bump..." -ForegroundColor Cyan
    $headers = @{
        Authorization     = "Bearer $((Get-Content -Path $keyFile -TotalCount 1).Trim())"
        'Idempotency-Key' = [guid]::NewGuid().ToString()
    }
    $response = Invoke-RestMethod -Method Post `
        -Uri "$bump/api/apps/$AppHandle/version/bumps" `
        -Headers $headers -ContentType 'application/json' `
        -Body (@{ level = $BumpLevel } | ConvertTo-Json -Compress)

    $Version = $response.version
    if ([string]::IsNullOrWhiteSpace($Version)) { throw 'Bump API returned an empty version.' }
}

# Three parts, because Octopus and the version check both take the version exactly as given.
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "'$Version' is not a version. Pass one like 0.6.0." }

if (-not (Test-Path $distDir)) { New-Item -ItemType Directory -Path $distDir | Out-Null }
$zipPaths = $packageIds | ForEach-Object { Join-Path $distDir "$_.$Version.zip" }

if (-not ($zipPaths | Where-Object { -not (Test-Path $_) })) {
    Write-Host "Clip $Version is already built in $distDir" -ForegroundColor Green
}
else {
    Write-Host "Building Clip $Version" -ForegroundColor Green
    Build-Packages
}

if ($Environment) {
    Publish-Release $zipPaths
}
else {
    Write-Host ''
    Write-Host "Clip $Version is built. To deploy it:" -ForegroundColor Green
    Write-Host "  .\build\build.ps1 -Version $Version -Environment test" -ForegroundColor DarkGray
}
