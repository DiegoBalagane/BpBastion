<#
.SYNOPSIS
    Starts or stops the public demo (ADR 0039, ADR 0041). Synthetic data only.
.DESCRIPTION
    start: closes the tunnel, recreates the demo volumes, seeds prepared accounts while the stack is private and in
    Development, switches to Production, checks it and only then opens Tailscale Funnel.
    stop: closes the tunnel and deletes the demo stack with its volumes.
.EXAMPLE
    ./deploy/demo.ps1 start
    ./deploy/demo.ps1 start -NoPublish
    ./deploy/demo.ps1 stop
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('start', 'stop')][string]$Action,
    [string]$EnvFile = (Join-Path $PSScriptRoot '.env.demo'),
    [switch]$NoPublish
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $EnvFile)) { throw "Missing $EnvFile (copy deploy/.env.example and replace every placeholder)." }

$settings = @{}
foreach ($line in Get-Content $EnvFile) {
    if ($line -match '^\s*([A-Z_0-9]+)=(.*)$') { $settings[$Matches[1]] = $Matches[2].Trim() }
}
$webPort = if ($settings.WEB_PORT) { $settings.WEB_PORT } else { '8080' }
$mailPort = if ($settings.MAILPIT_UI_PORT) { $settings.MAILPIT_UI_PORT } else { '8026' }
$web = "http://localhost:$webPort"
$mail = "http://127.0.0.1:$mailPort"

$compose = @('compose', '-f', (Join-Path $PSScriptRoot 'docker-compose.prod.yml'),
    '-f', (Join-Path $PSScriptRoot 'docker-compose.demo.yml'), '--env-file', $EnvFile)

function Invoke-Compose {
    docker @compose @args
    if ($LASTEXITCODE -ne 0) { throw "docker compose $args failed." }
}

function Close-Tunnel {
    if (Get-Command tailscale -ErrorAction SilentlyContinue) {
        tailscale funnel reset
        if ($LASTEXITCODE -ne 0) { throw 'The tunnel could not be closed. Nothing else was changed.' }
    }
}

function Invoke-Api([string]$Method, [string]$Path, $Body, [string]$Token) {
    $request = @{ Method = $Method; Uri = "$web$Path" }
    if ($Body) { $request.Body = ($Body | ConvertTo-Json); $request.ContentType = 'application/json' }
    if ($Token) { $request.Headers = @{ Authorization = "Bearer $Token" } }
    Invoke-RestMethod @request
}

function Get-ConfirmationToken([string]$Email) {
    foreach ($attempt in 1..60) {
        $found = Invoke-RestMethod "$mail/api/v1/search?query=$([uri]::EscapeDataString("to:$Email"))"
        if ($found.messages.Count -gt 0) {
            $message = Invoke-RestMethod "$mail/api/v1/message/$($found.messages[0].ID)"
            if ($message.Text -match '#token=(\S+)') { return $Matches[1] }
        }
        Start-Sleep -Seconds 1
    }
    throw 'No confirmation e-mail arrived in Mailpit.'
}

Close-Tunnel

if ($Action -eq 'stop') {
    Invoke-Compose down -v
    return
}

if (-not $NoPublish -and -not (Get-Command tailscale -ErrorAction SilentlyContinue)) {
    throw 'Tailscale is not installed. Use -NoPublish to try the demo locally.'
}

$password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(18))
$accounts = [ordered]@{
    'demo-stable@example.test' = 'stable'
    'demo-spike@example.test'  = 'single-spike'
    'demo-trend@example.test'  = 'rising-trend'
}

try {
    Invoke-Compose down -v

    # Stage 1: private (loopback only, tunnel closed), Development for the seed endpoint.
    $env:BP_ENVIRONMENT = 'Development'
    $env:REGISTRATION_ENABLED = 'true'
    Invoke-Compose up -d --build --wait
    foreach ($email in $accounts.Keys) {
        # The version must match HealthDataConsentPolicy.CurrentVersion (ADR 0042).
        Invoke-Api POST '/api/auth/register' @{ email = $email; displayName = 'Demo'; password = $password; healthConsentVersion = '2026-12-22' } | Out-Null
        $token = Get-ConfirmationToken $email
        Invoke-Api POST '/api/auth/confirm-email' @{ token = $token; password = $password } | Out-Null
        $session = Invoke-Api POST '/api/auth/login' @{ email = $email; password = $password }
        Invoke-Api POST "/api/dev/seed?scenario=$($accounts[$email])" $null $session.accessToken | Out-Null
        Write-Host "Prepared $email ($($accounts[$email]))."
    }

    # Stage 2: Production, then prove it before anything is published.
    $env:BP_ENVIRONMENT = 'Production'
    $env:REGISTRATION_ENABLED = 'false'
    Invoke-Compose up -d --wait --force-recreate api worker web

    $seed = Invoke-WebRequest -Method Post -Uri "$web/api/dev/seed?scenario=stable" -SkipHttpErrorCheck
    if ($seed.StatusCode -ne 404) { throw "The seed endpoint still answers ($($seed.StatusCode)). Not publishing." }
    $config = Invoke-RestMethod "$web/api/auth/config"
    if ($config.registrationEnabled -or -not $config.demoNotice) {
        throw 'Registration is open or the demo notice is off. Not publishing.'
    }

    if (-not $NoPublish) {
        tailscale funnel --bg $webPort
        if ($LASTEXITCODE -ne 0) { throw 'tailscale funnel failed.' }
    }
}
finally {
    Remove-Item Env:BP_ENVIRONMENT, Env:REGISTRATION_ENABLED -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "Demo ready: $(if ($NoPublish) { $web } else { "https://$($settings.PUBLIC_HOST)" })"
Write-Host "Accounts: $($accounts.Keys -join ', ')"
Write-Host "Password (all three, shown once): $password"
