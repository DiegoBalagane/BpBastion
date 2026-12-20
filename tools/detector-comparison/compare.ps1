# Seeds each scenario for the DevAuth user of a running Development API, runs the ML.NET detectors, waits for the Worker
# and stores GET /api/analysis/detector-comparison as <scenario>.json in -Out. Replaces the DevAuth user's data.
# The API must run with RateLimiting__AnalysisRun__PermitLimit=50 (seven runs exceed the default 3 per 10 minutes).
param([string]$Out = '.')
$api = 'http://127.0.0.1:5103'
$h = @{ Authorization = 'DevAuth' }
foreach ($s in 'stable','single-spike','critical-reading','rising-trend','level-shift','high-variability','missing-days') {
    $seed = Invoke-RestMethod -Method Post -Headers $h "$api/api/dev/seed?scenario=$s"
    Invoke-RestMethod -Method Post -Headers $h -ContentType 'application/json' -Body '{"days":90}' "$api/api/analysis/run" | Out-Null
    $url = "$api/api/analysis/detector-comparison?from=$($seed.from)&to=$($seed.to)"
    $prev = ''
    for ($i = 0; $i -lt 30; $i++) {   # wait until the Worker has finished (two identical reads, 3 s apart)
        Start-Sleep -Seconds 3
        $json = (Invoke-RestMethod -Headers $h $url | ConvertTo-Json -Depth 10 -Compress)
        if ($i -ge 2 -and $json -eq $prev) { break }
        $prev = $json
    }
    Invoke-RestMethod -Headers $h $url | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $Out "$s.json")
    "{0}: {1}..{2}" -f $s, $seed.from, $seed.to
}
