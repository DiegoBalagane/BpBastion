<#
.SYNOPSIS
    Uploads artifacts/lite to the website root of the shared host over FTPS (ADR 0044).
.DESCRIPTION
    The password is asked for and handed to curl on standard input: it is not stored and not on a command line.
    app_offline.htm stops the site while files are replaced and is removed at the end.
.EXAMPLE
    ./deploy/upload-lite.ps1 -Server site123.siteasp.net -Login site123
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9.-]+$')][string]$Server,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Login,
    [string]$Source = (Join-Path (Split-Path $PSScriptRoot) 'artifacts/lite')
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 can put a byte order mark in front of piped text, which curl rejects.
$OutputEncoding = New-Object Text.UTF8Encoding $false

if (-not (Test-Path (Join-Path $Source 'web.config'))) { throw "No package in $Source. Run publish-lite.ps1 first." }

$secure = Read-Host 'FTP password' -AsSecureString
$password = (New-Object System.Net.NetworkCredential('', $secure)).Password
$user = "${Login}:$password".Replace('\', '\\').Replace('"', '\"')
$root = "ftp://$Server/wwwroot"

# Runs curl once; every line of the configuration goes through standard input.
function Invoke-Ftp([string[]]$Lines) {
    (@("user = `"$user`"", 'ssl-reqd', 'ftp-create-dirs', 'silent', 'show-error', 'fail-early') + $Lines) | curl.exe -K -
    if ($LASTEXITCODE -ne 0) { throw "Upload failed (curl exit code $LASTEXITCODE)." }
}

$offline = Join-Path ([IO.Path]::GetTempPath()) 'app_offline.htm'
Set-Content $offline '<p>Updating.</p>'
Invoke-Ftp @("upload-file = `"$($offline.Replace('\', '/'))`"", "url = `"$root/app_offline.htm`"")

$base = (Resolve-Path $Source).Path
$files = @(Get-ChildItem $base -Recurse -File)
$done = 0
for ($i = 0; $i -lt $files.Count; $i += 20) {
    $batch = $files[$i..([Math]::Min($i + 19, $files.Count - 1))]
    $lines = foreach ($file in $batch) {
        $relative = $file.FullName.Substring($base.Length + 1).Replace('\', '/')
        "upload-file = `"$($file.FullName.Replace('\', '/'))`""
        "url = `"$root/$relative`""
    }
    Invoke-Ftp $lines
    $done += $batch.Count
    Write-Host "Uploaded $done of $($files.Count) files."
}

Invoke-Ftp @("url = `"ftp://$Server/`"", 'quote = "-DELE /wwwroot/app_offline.htm"', 'list-only', 'output = "NUL"')
Write-Host 'Upload finished.'
