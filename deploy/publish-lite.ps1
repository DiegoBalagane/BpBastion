<#
.SYNOPSIS
    Builds the single-process package for a small shared Windows host (ADR 0044) into artifacts/lite.
.DESCRIPTION
    The settings live in deploy/lite.settings.json (gitignored). The first run creates it with random secrets and
    placeholders for the database and the site address; fill those in and run again. Nothing secret is printed.
.EXAMPLE
    ./deploy/publish-lite.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$settings = Join-Path $PSScriptRoot 'lite.settings.json'
$output = Join-Path $repo 'artifacts/lite'

function New-Secret {
    $bytes = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    'Aa1-' + [BitConverter]::ToString($bytes).Replace('-', '')
}

if (-not (Test-Path $settings)) {
    [ordered]@{
        ConnectionStrings = @{ BpBastion = 'PASTE-THE-CONNECTION-STRING-OF-THE-HOSTED-DATABASE' }
        App               = @{ PublicBaseUrl = 'https://PASTE-THE-SITE-ADDRESS' }
        Jwt               = @{ SigningKey = New-Secret }
        Demo              = @{ AccountPassword = New-Secret }
        Hosting           = @{ DemoNotice = $true }
        Registration      = @{ Enabled = $false }
    } | ConvertTo-Json | Set-Content $settings
    Write-Host "Created $settings. Fill in the two PASTE values and run this script again."
    return
}

if ((Get-Content $settings -Raw) -match 'PASTE-') { throw "$settings still has a PASTE placeholder." }

if (Test-Path $output) { Remove-Item $output -Recurse -Force }

Push-Location (Join-Path $repo 'web')
try {
    if (-not (Test-Path node_modules)) { npm ci; if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' } }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'The web build failed.' }
}
finally { Pop-Location }

dotnet publish (Join-Path $repo 'src/BpBastion.Api') -c Release -p:BpSingleProcess=true -r win-x64 --self-contained false -o $output
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

New-Item -ItemType Directory -Force (Join-Path $output 'wwwroot') | Out-Null
Copy-Item (Join-Path $repo 'web/dist/*') (Join-Path $output 'wwwroot') -Recurse -Force
Remove-Item (Join-Path $output 'appsettings.Development.json') -ErrorAction SilentlyContinue
Copy-Item $settings (Join-Path $output 'appsettings.Production.json')

Write-Host "Package ready: $output (contains secrets; upload it, never commit or share it)."
