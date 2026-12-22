# Load loop for the read endpoints (ADR 0014): N sequential requests per endpoint and range profile after a 15-request warm-up,
# prints p50/p95/p99. The API must run as the perf user (DevAuth__UserId=33333333-0000-0000-0000-000000000001) on a
# database loaded with 10_perf_dataset.sql and with RateLimiting__Reads__PermitLimit=100000 (one user, ADR 0037). Usage: pwsh db/reference/perf/20_read_api_load.ps1 -Base http://127.0.0.1:5104 -N 300
param([string]$Base = 'http://127.0.0.1:5104', [int]$N = 300)
$client = [System.Net.Http.HttpClient]::new()
$client.DefaultRequestHeaders.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('DevAuth')
$rng = [System.Random]::new(42)
$last = [datetime]'2026-12-19'
function Measure-Endpoint([string]$name, [string]$path, [scriptblock]$range) {
    for ($i = 0; $i -lt 15; $i++) { $r = & $range; $null = $client.GetStringAsync("${Base}${path}?from=$($r[0])&to=$($r[1])").GetAwaiter().GetResult() }
    $times = New-Object System.Collections.Generic.List[double]
    $bytes = 0
    for ($i = 0; $i -lt $N; $i++) {
        $r = & $range
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $resp = $client.GetAsync("${Base}${path}?from=$($r[0])&to=$($r[1])").GetAwaiter().GetResult()
        $body = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $sw.Stop()
        if (-not $resp.IsSuccessStatusCode) { throw "HTTP $($resp.StatusCode) for $path" }
        $bytes = $body.Length
        $times.Add($sw.Elapsed.TotalMilliseconds)
    }
    $s = $times | Sort-Object
    $p = { param($q) $s[[math]::Min($s.Count - 1, [math]::Ceiling($q * $s.Count) - 1)] }
    [pscustomobject]@{ Endpoint = $name; Profile = $script:profile; N = $s.Count; P50 = [math]::Round((& $p 0.5), 1); P95 = [math]::Round((& $p 0.95), 1); P99 = [math]::Round((& $p 0.99), 1); Max = [math]::Round($s[-1], 1); Bytes = $bytes }
}
$profiles = [ordered]@{
    '5y'     = { , @('2021-12-20', '2026-12-19') }
    '30d'    = { , @($last.AddDays(-29).ToString('yyyy-MM-dd'), '2026-12-19') }
    'random' = { $d = $rng.Next(7, 1826); , @($last.AddDays(-$d).ToString('yyyy-MM-dd'), $last.AddDays(-$rng.Next(0, [math]::Min($d, 30))).ToString('yyyy-MM-dd')) }
}
$out = foreach ($e in @(@('stats/summary', '/api/stats/summary'), @('stats/variability', '/api/stats/variability'), @('history', '/api/history'))) {
    foreach ($k in $profiles.Keys) { $script:profile = $k; Measure-Endpoint $e[0] $e[1] $profiles[$k] }
}
$out | Format-Table -AutoSize | Out-String -Width 200
