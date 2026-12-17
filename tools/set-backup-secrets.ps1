<#
.SYNOPSIS
    Writes the workstation's R2 read credentials for tools/fetch-db-backup.ps1,
    from a Cloudflare account API token.

.DESCRIPTION
    R2's S3 interface does not take a Cloudflare API token as it is. It takes an
    access key id, which is the token's id, and a secret access key, which is
    the SHA-256 of the token's value. This asks Cloudflare for the id, works out
    the hash, writes both with the endpoint to <SecretsPath>\clip-secrets.json,
    and then lists the bucket to prove they work.

    Give it the reader token, never the writer: a workstation only ever reads
    the bucket.

.EXAMPLE
    ./tools/set-backup-secrets.ps1 -AccountId 0123456789abcdef0123456789abcdef

.NOTES
    Asks for the token's value with the input hidden when -Token is not given,
    so the value stays out of shell history. This is a one-time setup script run
    by a person, which is why it may ask.
#>
[CmdletBinding()]
param(
    # The Cloudflare account id: 32 hex characters, in the dashboard's URL and
    # on the R2 overview page.
    [string]$AccountId,

    # The reader token's value. Asked for, hidden, when left out.
    [string]$Token,

    [string]$Bucket      = 'clip-db-backups',
    [string]$SecretsPath = 'C:\base\me\secrets',
    [string]$ConfigPath
)

$ErrorActionPreference = 'Stop'

if ($AccountId -notmatch '^[0-9a-f]{32}$') {
    throw 'Pass -AccountId: the 32 hex characters of the Cloudflare account id.'
}

if (-not $ConfigPath) { $ConfigPath = Join-Path $SecretsPath 'clip-secrets.json' }
if (-not (Test-Path $SecretsPath)) { throw "Secrets folder not found: $SecretsPath" }

if (-not (Get-Command rclone -ErrorAction SilentlyContinue)) {
    throw 'rclone not found on PATH. Install and rerun.'
}

if (-not $Token) { $Token = Read-Host 'Reader token value' -MaskInput }
$Token = $Token.Trim()
if (-not $Token) { throw 'No token given.' }

# An account API token is verified under its account. The answer carries the
# token's id, which is the S3 access key id.
$verifyUrl = "https://api.cloudflare.com/client/v4/accounts/$AccountId/tokens/verify"
try {
    $verified = Invoke-RestMethod -Uri $verifyUrl -Headers @{ Authorization = "Bearer $Token" }
}
catch {
    throw "Cloudflare did not accept the token for account $AccountId`: $($_.Exception.Message)"
}

if (-not $verified.success -or $verified.result.status -ne 'active') {
    throw "The token is not active. Cloudflare says: $($verified.result.status)"
}

$accessKeyId = $verified.result.id
$hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($Token))
$secretAccessKey = [System.Convert]::ToHexStringLower($hash)
$endpoint = "https://$AccountId.r2.cloudflarestorage.com"

# Proved before anything is written, so a token with the wrong scope leaves no
# file that looks finished.
$errPath = [System.IO.Path]::GetTempFileName()
try {
    $env:RCLONE_S3_PROVIDER          = 'Cloudflare'
    $env:RCLONE_S3_ENDPOINT          = $endpoint
    $env:RCLONE_S3_ACCESS_KEY_ID     = $accessKeyId
    $env:RCLONE_S3_SECRET_ACCESS_KEY = $secretAccessKey

    $listing = & rclone lsjson ":s3:$Bucket/daily" --config '' 2>$errPath
    if ($LASTEXITCODE -ne 0) {
        $err = (Get-Content $errPath -Raw -ErrorAction SilentlyContinue) ?? ''
        throw "The token was accepted by Cloudflare but could not list '$Bucket/daily': $($err.Trim())"
    }
}
finally {
    Remove-Item $errPath -Force -ErrorAction SilentlyContinue
    Remove-Item Env:RCLONE_S3_PROVIDER,
                Env:RCLONE_S3_ENDPOINT,
                Env:RCLONE_S3_ACCESS_KEY_ID,
                Env:RCLONE_S3_SECRET_ACCESS_KEY `
                -ErrorAction SilentlyContinue
}

$count = @(($listing -join "`n") | ConvertFrom-Json).Count

[ordered]@{
    destination = [ordered]@{ remote = ":s3:$Bucket" }
    r2          = [ordered]@{
        endpoint        = $endpoint
        accessKeyId     = $accessKeyId
        secretAccessKey = $secretAccessKey
    }
} | ConvertTo-Json | Set-Content -LiteralPath $ConfigPath -Encoding utf8

Write-Host "Wrote $ConfigPath." -ForegroundColor Green
Write-Host "The token lists '$Bucket/daily': $count object(s) there now."
if ($count -eq 0) {
    Write-Warning 'The bucket holds no backup yet. The live server ships one nightly once its task is registered with -ConfigPath.'
}
