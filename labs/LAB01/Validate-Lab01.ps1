# LAB01 validation. Start CarrierMock.Api (5002) and ShipmentTracking.Api (5001) first.
#   ./labs/LAB01/Validate-Lab01.ps1          classroom comparison
#   ./labs/LAB01/Validate-Lab01.ps1 -Full    all LAB01 tests
# No other client may use the APIs during the run.
param([switch]$Full)

$ErrorActionPreference = 'Stop'
$api = 'http://localhost:5001'
$mock = 'http://localhost:5002'
$invariant = [Globalization.CultureInfo]::InvariantCulture

# Windows PowerShell allows only 2 connections per server by default. That would hide overlap.
Add-Type -AssemblyName System.Net.Http
[Net.ServicePointManager]::DefaultConnectionLimit = 100
[Net.ServicePointManager]::Expect100Continue = $false
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(60)

$rows = New-Object System.Collections.ArrayList
$tests = [ordered]@{}

function Assert-That($condition, $message) { if (-not $condition) { throw $message } }

# SHP-0001..SHP-0012 with carriers A, B, C in repeating order.
function New-Items([int[]]$numbers) {
    foreach ($n in $numbers) { @{ shipmentId = 'SHP-{0:D4}' -f $n; carrier = @('A', 'B', 'C')[($n - 1) % 3] } }
}

function ConvertTo-Body($items) { ConvertTo-Json @{ shipments = @($items) } -Depth 4 -Compress }

function Start-Post($path, $json, $token = [Threading.CancellationToken]::None) {
    $content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
    $client.PostAsync("$api$path", $content, $token)
}

function Get-Metrics($base) { Invoke-RestMethod "$base/metrics" -TimeoutSec 5 }

# Polls until the condition is true. Returns $false when the time limit passes.
function Wait-Until([scriptblock]$condition, [int]$milliseconds = 10000) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 20
    } while ($timer.ElapsedMilliseconds -lt $milliseconds)
    return $false
}

function Wait-Idle {
    $idle = Wait-Until { (Get-Metrics $api).activeCalls -eq 0 -and (Get-Metrics $mock).activeCalls -eq 0 }
    Assert-That $idle 'The APIs did not become idle. Is another client using them?'
}

function Reset-Metrics {
    Wait-Idle
    foreach ($base in $api, $mock) { Invoke-RestMethod "$base/metrics/reset" -Method Post -TimeoutSec 5 | Out-Null }
}

# Checks status code, every item, and input order. Expected outcomes depend on the shipment ID.
function Test-Response($task, $items) {
    $response = $task.GetAwaiter().GetResult()
    Assert-That ([int]$response.StatusCode -eq 200) "Batch returned HTTP $([int]$response.StatusCode)."
    $results = @(($response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json).results)
    $items = @($items)
    Assert-That ($results.Count -eq $items.Count) "Expected $($items.Count) results, got $($results.Count)."

    for ($i = 0; $i -lt $items.Count; $i++) {
        $id = $items[$i].shipmentId
        $carrier = $items[$i].carrier
        $status = @{ A = 'InTransit'; B = 'Delivered'; C = 'Pending' }[$carrier]
        $errorName = $null
        if ($id -eq 'SHP-0011') { $status = $null; $errorName = 'CarrierUnavailable' }
        if ($id -eq 'SHP-0012') { $status = $null; $errorName = 'Timeout' }

        $actual = $results[$i]
        $names = ($actual.PSObject.Properties.Name | Sort-Object) -join ','
        Assert-That ($names -ceq 'carrier,error,shipmentId,status') "Unexpected response fields: $names"
        Assert-That ($actual.shipmentId -ceq $id -and $actual.carrier -ceq $carrier) "Wrong order or identity at index $i."
        Assert-That ($actual.status -ceq $status -and $actual.error -ceq $errorName) `
            "$id : status '$($actual.status)', error '$($actual.error)'."
    }
    $results
}

# Sends the batches together, measures them, and validates results and call counts.
function Measure-Scenario($name, $batches, $path, $minPeak, $maxPeak) {
    Reset-Metrics
    $bodies = @(foreach ($batch in $batches) { ConvertTo-Body $batch }) # Built before the timer starts.

    $timer = [Diagnostics.Stopwatch]::StartNew()
    $tasks = @(foreach ($body in $bodies) { Start-Post $path $body })
    Assert-That ([Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]$tasks, 60000)) "$name did not finish."
    $timer.Stop()

    $results = @()
    $calls = 0
    for ($i = 0; $i -lt $tasks.Count; $i++) {
        $results += , @(Test-Response $tasks[$i] $batches[$i])
        $calls += @($batches[$i]).Count
    }

    Wait-Idle
    $apiMetrics = Get-Metrics $api
    $mockMetrics = Get-Metrics $mock
    Assert-That ($apiMetrics.startedCalls -eq $calls -and $apiMetrics.activeCalls -eq 0) `
        "$name : API startedCalls=$($apiMetrics.startedCalls), expected $calls."
    Assert-That ($mockMetrics.startedCalls -eq $calls) "$name : mock startedCalls=$($mockMetrics.startedCalls), expected $calls."

    $peak = $apiMetrics.peakActiveCalls
    $status = if ($peak -gt $maxPeak) { 'LIMIT VIOLATED' } elseif ($peak -lt $minPeak) { 'INCONCLUSIVE' } else { 'PASS' }

    $row = [pscustomobject]@{
        Name = $name; Batches = @($batches).Count; Calls = $calls; Ms = $timer.Elapsed.TotalMilliseconds
        PerSecond = $calls / $timer.Elapsed.TotalSeconds; ApiPeak = $peak; MockPeak = $mockMetrics.peakActiveCalls
        Status = $status; Results = $results
    }
    [void]$rows.Add($row)
    $row
}

# Runs one test. A failure is recorded and the next test still runs.
function Invoke-Test($id, [scriptblock]$body) {
    try {
        $outcome = & $body
        $tests[$id] = $outcome
    } catch {
        $tests[$id] = @('FAIL', $_.Exception.Message)
    }
}

# Fills all three shared permits with slow carrier calls (each is held until its 2 s timeout).
function Start-PermitHolders([int]$batchCount) {
    $body = ConvertTo-Body (New-Items 12)
    @(1..$batchCount | ForEach-Object { Start-Post '/tracking/concurrent?sharedLimit=true' $body })
}

try {
    foreach ($base in $api, $mock) {
        try { Invoke-RestMethod "$base/health" -TimeoutSec 5 | Out-Null }
        catch { throw "The API at $base is not available. Start both APIs first. $($_.Exception.Message)" }
    }

    $all = @(New-Items (1..12))
    $slowFirst = @(New-Items (@(12) + (1..11)))
    $concurrent = '/tracking/concurrent'
    $shared = '/tracking/concurrent?sharedLimit=true'

    # Warm-up: not measured. Healthy shipments only.
    $warm = ConvertTo-Body (New-Items (1..6))
    foreach ($path in '/tracking/sequential', $concurrent, $shared) {
        $warmTasks = @((Start-Post $path $warm), (Start-Post $path $warm))
        foreach ($task in $warmTasks) { Test-Response $task (New-Items (1..6)) | Out-Null }
    }

    'Running LAB01 scenarios...'

    Invoke-Test 'T01' {
        $script:sequential = Measure-Scenario 'Sequential' (, $all) '/tracking/sequential' 1 1
        @($sequential.Status, "peak $($sequential.ApiPeak), 10 success, 1 unavailable, 1 timeout")
    }
    Invoke-Test 'T02' {
        $script:parallel = Measure-Scenario 'Concurrent (slow last)' (, $all) $concurrent 3 3
        Assert-That ($sequential -ne $null) 'No sequential baseline to compare.'
        $a = $sequential.Results[0] | ConvertTo-Json -Compress
        $b = $parallel.Results[0] | ConvertTo-Json -Compress
        Assert-That ($a -ceq $b) 'Concurrent results differ from sequential results.'
        @($parallel.Status, "peak $($parallel.ApiPeak), same results and order as T01")
    }
    Invoke-Test 'T03' {
        $results = @($parallel.Results[0])
        Assert-That ($results[10].error -ceq 'CarrierUnavailable') 'SHP-0011 is not CarrierUnavailable.'
        Assert-That (@($results | Where-Object { $_.status }).Count -eq 10) 'Other shipments did not continue.'
        @('PASS', 'HTTP 200; SHP-0011 unavailable, 10 others succeeded')
    }
    Invoke-Test 'T04' {
        $timeouts = @($parallel.Results[0] | Where-Object { $_.error -ceq 'Timeout' })
        Assert-That ($timeouts.Count -eq 1 -and $timeouts[0].shipmentId -ceq 'SHP-0012') 'Wrong timeout results.'
        @('PASS', 'only SHP-0012 timed out')
    }
    Invoke-Test 'T06' {
        $row = Measure-Scenario 'Two batches, own limits' @($all, $all) $concurrent 4 6
        @($row.Status, "combined peak $($row.ApiPeak) of at most 6")
    }
    Invoke-Test 'T07' {
        $row = Measure-Scenario 'Two batches, shared limit' @($all, $all) $shared 3 3
        @($row.Status, "combined peak $($row.ApiPeak)")
    }
    Invoke-Test 'ORDER' {
        $row = Measure-Scenario 'Concurrent (slow first)' (, $slowFirst) $concurrent 3 3
        @($row.Status, 'same outcomes by ID; response follows its own input order')
    }

    if ($Full) {
        Invoke-Test 'T05' {
            Reset-Metrics
            $source = New-Object System.Threading.CancellationTokenSource
            $task = Start-Post $concurrent (ConvertTo-Body $all) $source.Token
            $started = Wait-Until { (Get-Metrics $api).startedCalls -ge 1 } 3000
            $finishedEarly = $task.IsCompleted
            $source.Cancel()
            try { [void]$task.Wait(5000) } catch { }
            Wait-Idle
            $first = (Get-Metrics $api).startedCalls
            Start-Sleep -Seconds 1
            $later = Get-Metrics $api
            $mockLater = Get-Metrics $mock
            if (-not $started -or $finishedEarly) { return @('INCONCLUSIVE', 'could not cancel while the batch was running') }
            Assert-That $task.IsCanceled 'The client request was not cancelled.'
            Assert-That ($later.startedCalls -lt 12) "All 12 calls started."
            Assert-That ($later.startedCalls -eq $first) 'Calls started after cleanup.'
            Assert-That ($later.activeCalls -eq 0 -and $mockLater.activeCalls -eq 0) 'Calls are still active.'
            @('PASS', "client cancelled; $($later.startedCalls) of 12 calls started; both APIs idle")
        }

        Invoke-Test 'T09' {
            $ok = '{"shipmentId":"SHP-0001","carrier":"A"}'
            $invalid = [ordered]@{
                'empty'          = '{"shipments":[]}'
                'missing'        = '{}'
                'null list'      = '{"shipments":null}'
                'null item'      = '{"shipments":[null]}'
                'blank ID'       = '{"shipments":[{"shipmentId":"  ","carrier":"A"}]}'
                'duplicate'      = "{`"shipments`":[$ok,$ok]}"
                'duplicate case' = "{`"shipments`":[$ok,{`"shipmentId`":`" shp-0001 `",`"carrier`":`"B`"}]}"
                'bad carrier'    = '{"shipments":[{"shipmentId":"SHP-0001","carrier":"D"}]}'
                '13 items'       = ConvertTo-Body (@($all) + @{ shipmentId = 'SHP-0013'; carrier = 'A' })
            }
            Reset-Metrics
            foreach ($path in '/tracking/sequential', $concurrent, $shared) {
                foreach ($case in $invalid.Keys) {
                    $code = [int](Start-Post $path $invalid[$case]).GetAwaiter().GetResult().StatusCode
                    Assert-That ($code -eq 400) "$path '$case' returned HTTP $code."
                }
            }
            Assert-That ((Get-Metrics $api).startedCalls -eq 0 -and (Get-Metrics $mock).startedCalls -eq 0) `
                'An invalid request reached a carrier.'
            @('PASS', "$($invalid.Count) cases x 3 endpoint modes: HTTP 400, zero carrier calls")
        }

        Invoke-Test 'T10' {
            Reset-Metrics
            $holders = Start-PermitHolders 6 # Two rounds of three: about 4 s of queue.
            Assert-That (Wait-Until { (Get-Metrics $api).activeCalls -eq 3 } 3000) 'The permits were not filled.'
            Start-Sleep -Milliseconds 200
            $timer = [Diagnostics.Stopwatch]::StartNew()
            $healthy = Start-Post $shared (ConvertTo-Body (New-Items 1))
            Test-Response $healthy (New-Items 1) | Out-Null # Must be a success, not Timeout.
            $timer.Stop()
            foreach ($task in $holders) { Test-Response $task (New-Items 12) | Out-Null }
            Wait-Idle
            Assert-That ((Get-Metrics $api).startedCalls -eq 7) 'Not every queued call reached the carrier.'
            # A timer that started before the wait would have fired after 2 s.
            if ($timer.Elapsed.TotalSeconds -le 2) { return @('INCONCLUSIVE', 'the healthy call did not queue long enough') }
            @('PASS', [string]::Format($invariant, 'healthy call queued and succeeded after {0:F0} ms', $timer.Elapsed.TotalMilliseconds))
        }

        Invoke-Test 'T11' {
            $row = Measure-Scenario 'Four batches, shared limit' @($all, $all, $all, $all) $shared 3 3
            @($row.Status, "peak $($row.ApiPeak); 40 success, 4 unavailable, 4 timeout")
        }

        Invoke-Test 'T13' {
            Reset-Metrics
            $holders = Start-PermitHolders 3
            Assert-That (Wait-Until { (Get-Metrics $api).activeCalls -eq 3 } 3000) 'The permits were not filled.'
            $source = New-Object System.Threading.CancellationTokenSource
            $waiter = Start-Post $shared (ConvertTo-Body (New-Items 1)) $source.Token
            Start-Sleep -Milliseconds 500 # The API has no queue counter, so the wait is inferred.
            $queued = -not $waiter.IsCompleted -and (Get-Metrics $api).activeCalls -eq 3
            $source.Cancel()
            try { [void]$waiter.Wait(5000) } catch { }
            foreach ($task in $holders) { Test-Response $task (New-Items 12) | Out-Null }
            Wait-Idle
            Start-Sleep -Milliseconds 700
            if (-not $queued) { return @('INCONCLUSIVE', 'the permits were free before cancellation') }
            Assert-That $waiter.IsCanceled 'The waiting request was not cancelled.'
            Assert-That ((Get-Metrics $api).startedCalls -eq 3 -and (Get-Metrics $mock).startedCalls -eq 3) `
                'The cancelled request started a carrier call.'
            # A leaked permit lowers this peak; an extra release raises it.
            $after = Measure-Scenario 'After cancelled wait' @($all, $all) $shared 3 3
            @($after.Status, "no call from cancelled waiter; later shared peak $($after.ApiPeak) (queue wait inferred)")
        }
    }

    ''
    'Scenario                   | Batches | Calls | Elapsed ms | Calls/s | Speedup | API peak | Mock peak | Status'
    '---------------------------|---------|-------|------------|---------|---------|----------|-----------|-------'
    foreach ($row in $rows) {
        # Only one batch of the same 12 shipments is comparable with the sequential baseline.
        $speedup = if ($sequential -and $row.Batches -eq 1) { [string]::Format($invariant, '{0:F2}x', $sequential.Ms / $row.Ms) } else { '-' }
        [string]::Format($invariant, '{0,-26} | {1,7} | {2,5} | {3,10:F0} | {4,7:F2} | {5,7} | {6,8} | {7,9} | {8}',
            $row.Name, $row.Batches, $row.Calls, $row.Ms, $row.PerSecond, $speedup, $row.ApiPeak, $row.MockPeak, $row.Status)
    }
    'Speedup = sequential elapsed time / concurrent elapsed time. Shown only for one batch of 12 shipments.'
    ''
    'Test  | Status         | Detail'
    '------|----------------|-------'
    foreach ($id in $tests.Keys) { '{0,-5} | {1,-14} | {2}' -f $id, $tests[$id][0], $tests[$id][1] }
    ''

    $problems = @($tests.Keys | Where-Object { $tests[$_][0] -ne 'PASS' })
    if ($problems.Count -gt 0) {
        "RESULT: NOT PASSED ($($problems -join ', ')). For INCONCLUSIVE, reduce other load and run again."
        exit 1
    }
    if ($Full) { 'RESULT: FULL PASS (T01-T07, T09-T11, T13).' }
    else { 'RESULT: CLASSROOM PASS. T05, T09, T10, T11 and T13 were not run; use -Full.' }
    exit 0
} catch {
    [Console]::Error.WriteLine("FAIL: $($_.Exception.Message)")
    exit 1
} finally {
    $client.Dispose()
}
