# M02: compare the blocking and async endpoints, one request at a time.
# Start CarrierMock.Api (port 5002) and ShipmentTracking.Api (port 5001) first.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$api = 'http://localhost:5001'
$mock = 'http://localhost:5002'
$runs = 3

function Get-Tracking($endpoint) {
    $url = "$api/demo/m02/$endpoint/SHP-0001"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $response = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 10
    $timer.Stop()
    if ([int]$response.StatusCode -ne 200) { throw "$url returned HTTP $([int]$response.StatusCode)" }

    # Normalize the JSON so that two bodies can be compared by content, not by property order.
    $body = $response.Content | ConvertFrom-Json
    $content = ($body.PSObject.Properties | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ';'
    if ($content -cne 'carrier=A;error=;shipmentId=SHP-0001;status=InTransit') { throw "$url returned unexpected content: $content" }

    [pscustomobject]@{ Content = $content; Milliseconds = $timer.Elapsed.TotalMilliseconds }
}

function Format-Row($run, $blocking, $async) {
    [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0,-7} | {1,11:F0} | {2,8:F0}', $run, $blocking, $async)
}

try {
    foreach ($url in $api, $mock) {
        try { Invoke-WebRequest "$url/health" -UseBasicParsing -TimeoutSec 5 | Out-Null }
        catch { throw "The API at $url is not available. Start both APIs first. $($_.Exception.Message)" }
    }

    # Warm-up: not measured.
    Get-Tracking 'blocking' | Out-Null
    Get-Tracking 'async' | Out-Null

    $blocking = @()
    $async = @()
    foreach ($run in 1..$runs) {
        $blocking += Get-Tracking 'blocking'
        $async += Get-Tracking 'async'
        if ($blocking[-1].Content -cne $async[-1].Content) { throw "Run $run returned different response bodies." }
    }

    'Run     | Blocking ms | Async ms'
    '--------|-------------|---------'
    for ($i = 0; $i -lt $runs; $i++) { Format-Row ($i + 1) $blocking[$i].Milliseconds $async[$i].Milliseconds }
    Format-Row 'Average' ($blocking | Measure-Object Milliseconds -Average).Average ($async | Measure-Object Milliseconds -Average).Average
    ''
    'PASS: all responses were HTTP 200 with equal content.'
    'Similar times are normal here. These times do not show thread usage or ThreadPool starvation.'
    exit 0
} catch {
    [Console]::Error.WriteLine("FAIL: $($_.Exception.Message)")
    exit 1
}
