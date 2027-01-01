$ErrorActionPreference = 'Stop'
$api = 'http://localhost:5001'
$mock = 'http://localhost:5002'
$services = @()
try {
    foreach ($name in 'CarrierMock.Api','ShipmentTracking.Api') {
        $url = if ($name -eq 'CarrierMock.Api') { $mock } else { $api }
        $services += Start-Process dotnet -ArgumentList "src/$name/bin/Release/net10.0/$name.dll --urls $url" -WindowStyle Hidden -PassThru
        for ($i=0; $i -lt 30; $i++) {
            if ($services[-1].HasExited) { throw "Cannot start $name" }
            try { Invoke-RestMethod "$url/health" -TimeoutSec 1 | Out-Null; break }
            catch { Start-Sleep -Milliseconds 200 }
        }
        Invoke-RestMethod "$url/metrics/reset" -Method Post | Out-Null
    }
    function Submit-TrackingBatch($items) {
        $body = @{ shipments = $items } | ConvertTo-Json -Depth 4
        Invoke-RestMethod "$api/tracking/sequential" -Method Post -ContentType application/json -Body $body
    }
    $items = @(1..12 | ForEach-Object { @{shipmentId='SHP-{0:D4}' -f $_; carrier=@('A','B','C')[($_-1)%3]} })
    foreach ($bad in @(@{data=@()},@{data=@($null)},@{data=@(@{shipmentId=' ';carrier='A'})},
        @{data=@($items[0],@{shipmentId=' shp-0001 ';carrier='A'})},@{data=@(@{shipmentId='x';carrier='D'})},
        @{data=$items+@(@{shipmentId='extra';carrier='C'})})) {
        try { Submit-TrackingBatch $bad.data; throw 'Expected HTTP 400' }
        catch { if ([int]$_.Exception.Response.StatusCode -ne 400) { throw } }
    }
    if ((Invoke-RestMethod "$mock/metrics").startedCalls -ne 0) { throw 'Invalid request reached mock' }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $results = (Submit-TrackingBatch $items).results
    $timer.Stop()
    if ($results.Count -ne 12 -or $results[10].error -ne 'CarrierUnavailable' -or $results[11].error -ne 'Timeout') { throw 'Wrong outcomes' }
    for ($i=0; $i -lt 12; $i++) {
        if ($items[$i].shipmentId -ne $results[$i].shipmentId) { throw 'Wrong order' }
        if ($i -lt 10 -and !$results[$i].status) { throw 'Missing success' }
    }
    foreach ($url in $api,$mock) {
        $m = Invoke-RestMethod "$url/metrics"
        if ($m.peakActiveCalls -ne 1 -or $m.startedCalls -ne 12) { throw 'Wrong counters' }
    }
    "PASS: 10 successes, 1 failure, 1 timeout, peak 1, six invalid requests rejected. $($timer.ElapsedMilliseconds) ms"
} finally {
    foreach ($service in $services) { if (!$service.HasExited) { $service.Kill() } }
}
