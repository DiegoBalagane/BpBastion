<#
.SYNOPSIS
    Creates the settings file of the public demo (deploy/.env.demo) with new random secrets.
.DESCRIPTION
    Nothing secret is printed. An existing file is never overwritten.
.EXAMPLE
    ./deploy/new-demo-env.ps1 -PublicHost machine.tailnet.ts.net
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9.-]+$')][string]$PublicHost,
    [string]$Path = (Join-Path $PSScriptRoot '.env.demo'),
    # Loopback port of the site; change it when 8080 is taken.
    [int]$WebPort = 8080
)

$ErrorActionPreference = 'Stop'

if (Test-Path $Path) { throw "$Path already exists. Delete it first to generate new secrets." }

# The prefix satisfies the SQL Server password policy; hex has no character that breaks a connection string.
function New-Secret {
    $bytes = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    'Aa1-' + [BitConverter]::ToString($bytes).Replace('-', '')
}

@(
    "MSSQL_SA_PASSWORD=$(New-Secret)"
    "DB_MIGRATOR_PASSWORD=$(New-Secret)"
    "DB_APP_PASSWORD=$(New-Secret)"
    'RABBITMQ_DEFAULT_USER=bpbastion'
    "RABBITMQ_DEFAULT_PASS=$(New-Secret)"
    "JWT_SIGNING_KEY=$(New-Secret)"
    "PUBLIC_HOST=$PublicHost"
    "WEB_PORT=$WebPort"
    # Required by the production compose file; the demo sends to Mailpit and never uses them.
    'SMTP_HOST=unused.invalid'
    'SMTP_USERNAME=unused'
    'SMTP_PASSWORD=unused'
    'SMTP_FROM_ADDRESS=demo@bpbastion.local'
) | Set-Content -Path $Path

Write-Host "Written: $Path"
