// M05: cancellation, timeouts and error handling.
// Start CarrierMock.Api on port 5002, then run from the repository root:
//   dotnet run -c Release --file demos/M05/CancellationAndTimeouts.cs
// No other client may use the mock during the run.

// File-based apps use Native AOT settings by default. These turn off reflection-based JSON.
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var carrierTimeout = TimeSpan.FromSeconds(2);

// One client. HttpClient.Timeout is off, so our tokens are the only timeouts.
using var client = new HttpClient
{
    BaseAddress = new Uri("http://localhost:5002"),
    Timeout = Timeout.InfiniteTimeSpan
};

// Safety limit for the whole demo, and Ctrl+C. Scenarios use their own sources.
using var overall = new CancellationTokenSource(TimeSpan.FromSeconds(60));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; overall.Cancel(); };

try
{
    using var health = await client.GetAsync("health", overall.Token);
    health.EnsureSuccessStatusCode();
}
catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
{
    Console.Error.WriteLine($"ERROR: CarrierMock.Api is unavailable at {client.BaseAddress}");
    Console.Error.WriteLine("Start it in another terminal:");
    Console.Error.WriteLine("  dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002");
    Console.Error.WriteLine($"Details: {ex.Message}");
    return 1;
}

try
{
    // Warm-up: not measured.
    var warmUp = await CallCarrierAsync("A", "SHP-0001", overall.Token);
    Require(warmUp is { Status: "InTransit", Error: null }, $"Warm-up failed: {warmUp}");

    Row[] rows =
    [
        await RunPartialFailureAsync(),
        await RunClientCancellationAsync(),
        await RunCancellationWhileWaitingAsync(),
        await RunTimeoutBoundaryAsync()
    ];

    Print(rows);
    return rows.All(row => row.Validation == "PASS") ? 0 : 1;
}
catch (OperationCanceledException) when (overall.IsCancellationRequested)
{
    Console.Error.WriteLine("ERROR: The demonstration was cancelled (Ctrl+C or the 60-second limit).");
    return 1;
}
catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"ERROR: Validation failed. {ex.Message}");
    return 1;
}

// ---------- Shared carrier call ----------

// Expected failures become results. Caller cancellation and unexpected exceptions propagate.
async Task<CarrierResult> CallCarrierAsync(string carrier, string shipmentId, CancellationToken callerToken)
{
    var stopwatch = Stopwatch.StartNew();
    CarrierResult Result(string? status, string? error) =>
        new(shipmentId, carrier, status, error, stopwatch.Elapsed);

    // Two sources: the caller's token and our own two-second timeout.
    using var timeoutSource = new CancellationTokenSource();
    timeoutSource.CancelAfter(carrierTimeout);
    using var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken, timeoutSource.Token);

    try
    {
        using var response = await client.GetAsync($"carriers/{carrier}/track/{shipmentId}", linked.Token);
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable) return Result(null, "CarrierUnavailable");
        if (!response.IsSuccessStatusCode) return Result(null, "CarrierError");

        var body = await response.Content.ReadFromJsonAsync<TrackingResponse>(linked.Token);
        return body?.ShipmentId == shipmentId && body.Carrier == carrier && body.Status is not null
            ? Result(body.Status, null)
            : Result(null, "CarrierError");
    }
    // A timeout only if OUR source fired and the caller did not cancel. The caller has priority.
    catch (OperationCanceledException) when (!callerToken.IsCancellationRequested
        && timeoutSource.IsCancellationRequested)
    {
        return Result(null, "Timeout");
    }
    catch (HttpRequestException) { return Result(null, "CarrierError"); }
    catch (JsonException) { return Result(null, "CarrierError"); }
}

async Task<CarrierResult> CallWithGateAsync(
    SemaphoreSlim gate, string carrier, string shipmentId, GateProbe probe, CancellationToken callerToken)
{
    var queue = Stopwatch.StartNew();
    Task permit = gate.WaitAsync(callerToken);
    probe.HadToWait = !permit.IsCompleted; // Set before this method first returns to its caller.
    await permit;                          // Outside try: a cancelled wait has no permit to release.
    try
    {
        probe.QueueTime = queue.Elapsed;
        probe.EnteredProtectedCall = true;
        // The carrier timeout starts inside this call, so queue time does not use it.
        return await CallCarrierAsync(carrier, shipmentId, callerToken);
    }
    finally
    {
        gate.Release();
    }
}

// ---------- Scenarios ----------

async Task<Row> RunPartialFailureAsync()
{
    Heading("01 Partial failure");
    await ResetMockAsync();
    var stopwatch = Stopwatch.StartNew();

    Task<CarrierResult>[] calls =
    [
        CallCarrierAsync("A", "SHP-0001", overall.Token),
        CallCarrierAsync("B", "SHP-0011", overall.Token),
        CallCarrierAsync("C", "SHP-0012", overall.Token)
    ];
    Task<CarrierResult[]> all = Task.WhenAll(calls);
    var results = await all; // No exception: each expected failure is already a result.
    stopwatch.Stop();

    for (var i = 0; i < results.Length; i++)
    {
        var r = results[i];
        Console.WriteLine($"  {r.ShipmentId} carrier {r.Carrier}: task {calls[i].Status}, " +
            $"result {r.Status ?? "-"}, error {r.Error ?? "-"}, {r.Elapsed.TotalMilliseconds:F0} ms");
    }

    var successes = results.Count(r => r.Error is null);
    var unavailable = results.Count(r => r.Error == "CarrierUnavailable");
    var timeouts = results.Count(r => r.Error == "Timeout");
    Console.WriteLine($"  Combined task: {all.Status}. Total {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
    Console.WriteLine($"  Successes {successes}, carrier failures {unavailable}, timeouts {timeouts}");

    var tracked = (await ReadIdleMetricsAsync()).StartedCalls;
    var passed = results.Length == 3 && successes == 1 && unavailable == 1 && timeouts == 1
        && results[0] is { Status: "InTransit", Error: null }
        && results[1].Error == "CarrierUnavailable" && results[2].Error == "Timeout"
        && calls.All(call => call.IsCompletedSuccessfully) && tracked == 3;

    return new Row("01 Partial failure", "1 ok, 1 unavailable, 1 timeout",
        $"{successes} ok, {unavailable} unavailable, {timeouts} timeout", tracked, null, Validation(passed));
}

// Simulated caller cancellation with a token source. This is not a real ASP.NET Core disconnect.
async Task<Row> RunClientCancellationAsync()
{
    Heading("02 Caller cancellation during HTTP I/O");
    await ResetMockAsync();
    using var gate = new SemaphoreSlim(1, 1);
    using var caller = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
    var probe = new GateProbe();
    var stopwatch = Stopwatch.StartNew();

    Task<CarrierResult> operation = CallWithGateAsync(gate, "C", "SHP-0012", probe, caller.Token);
    var started = false;
    var outcome = "No cancellation observed";
    try
    {
        // Wait until the mock reports the call, for at most 1.5 s (less than the carrier timeout).
        started = await PollMetricsAsync(m => m.StartedCalls == 1 && m.ActiveCalls == 1,
            TimeSpan.FromSeconds(1.5), overall.Token) is not null;
        Console.WriteLine($"  Operation started on the mock: {started}");

        caller.Cancel();
        Console.WriteLine("  Caller cancellation requested");
        try
        {
            var result = await operation;
            outcome = $"Result returned: {result.Error ?? result.Status}";
        }
        catch (OperationCanceledException ex)
            when (caller.IsCancellationRequested && !overall.IsCancellationRequested)
        {
            outcome = "Caller cancellation";
            Console.WriteLine($"  Exception type: {ex.GetType().Name}");
        }
    }
    finally
    {
        caller.Cancel();
        await ObserveAsync(operation); // Never leave the operation running.
    }
    stopwatch.Stop();

    // Cancelling the client does not stop the server instantly, so we poll.
    var metrics = await ReadIdleMetricsAsync();
    Console.WriteLine($"  Classification: {outcome}");
    Console.WriteLine($"  Elapsed: {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
    Console.WriteLine($"  Final permit count: {gate.CurrentCount}");
    Console.WriteLine($"  Mock active calls after cleanup: {metrics.ActiveCalls}");

    var passed = outcome == "Caller cancellation" && operation.IsCanceled
        && gate.CurrentCount == 1 && metrics.StartedCalls == 1;

    return new Row("02 Cancel during HTTP", "Caller cancellation", outcome, metrics.StartedCalls,
        gate.CurrentCount, started ? Validation(passed) : "INCONCLUSIVE");
}

async Task<Row> RunCancellationWhileWaitingAsync()
{
    Heading("03 Cancellation while waiting for a permit");
    await ResetMockAsync();
    using var gate = new SemaphoreSlim(1, 1);
    using var caller = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
    var probe = new GateProbe();

    await gate.WaitAsync(overall.Token); // The controller takes the only permit.
    var controllerHoldsPermit = true;
    Console.WriteLine($"  Controller holds the permit. CurrentCount = {gate.CurrentCount}");

    Task<CarrierResult>? waiter = null;
    var cancelled = false;
    var countWhileHeld = -1;
    try
    {
        waiter = CallWithGateAsync(gate, "A", "SHP-0001", probe, caller.Token);
        Console.WriteLine($"  Second operation is waiting in WaitAsync: {probe.HadToWait && !waiter.IsCompleted}");

        caller.Cancel();
        Console.WriteLine("  Caller cancellation requested");
        try
        {
            await waiter;
        }
        catch (OperationCanceledException ex)
            when (caller.IsCancellationRequested && !overall.IsCancellationRequested)
        {
            cancelled = true;
            Console.WriteLine($"  Exception type: {ex.GetType().Name}");
        }

        countWhileHeld = gate.CurrentCount;
        Console.WriteLine($"  Entered the protected call: {probe.EnteredProtectedCall}");
        Console.WriteLine($"  CurrentCount while the controller still holds the permit = {countWhileHeld}");
    }
    finally
    {
        caller.Cancel();
        if (waiter is not null) await ObserveAsync(waiter);
        if (controllerHoldsPermit) gate.Release();
    }
    Console.WriteLine($"  Controller released the permit. CurrentCount = {gate.CurrentCount}");

    var tracked = (await ReadIdleMetricsAsync()).StartedCalls;
    Console.WriteLine($"  Carrier tracking calls: {tracked}");

    var passed = probe.HadToWait && cancelled && !probe.EnteredProtectedCall
        && countWhileHeld == 0 && gate.CurrentCount == 1 && tracked == 0;

    return new Row("03 Cancel while waiting", "Cancelled, no HTTP call",
        cancelled ? "Cancelled" : "Not cancelled", tracked, gate.CurrentCount, Validation(passed));
}

async Task<Row> RunTimeoutBoundaryAsync()
{
    Heading("04 Timeout boundary");
    await ResetMockAsync();
    using var gate = new SemaphoreSlim(1, 1);
    using var caller = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
    var probe = new GateProbe();

    await gate.WaitAsync(overall.Token);
    var controllerHoldsPermit = true;
    Task<CarrierResult>? operation = null;
    CarrierResult result;
    var waited = false;
    var callsWhileQueued = -1;
    var total = Stopwatch.StartNew();
    try
    {
        operation = CallWithGateAsync(gate, "A", "SHP-0001", probe, caller.Token);
        Console.WriteLine($"  Healthy operation is waiting in WaitAsync: {probe.HadToWait}");

        // Intentional: hold the permit longer than the two-second carrier timeout.
        await Task.Delay(TimeSpan.FromMilliseconds(2500), overall.Token);
        waited = probe.HadToWait && !operation.IsCompleted;
        callsWhileQueued = (await ReadIdleMetricsAsync()).StartedCalls;
        Console.WriteLine($"  Carrier calls started while queued: {callsWhileQueued}");

        gate.Release();
        controllerHoldsPermit = false;
        Console.WriteLine("  Controller released the permit");
        result = await operation;
    }
    finally
    {
        if (controllerHoldsPermit)
        {
            caller.Cancel(); // Stop the waiter before the permit becomes free.
            if (operation is not null) await ObserveAsync(operation);
            gate.Release();
        }
    }
    total.Stop();

    var tracked = (await ReadIdleMetricsAsync()).StartedCalls;
    Console.WriteLine($"  Queue waiting time:     {probe.QueueTime.TotalMilliseconds,6:F0} ms");
    Console.WriteLine($"  Carrier operation time: {result.Elapsed.TotalMilliseconds,6:F0} ms");
    Console.WriteLine($"  Total elapsed time:     {total.Elapsed.TotalMilliseconds,6:F0} ms");
    Console.WriteLine($"  Result: {result.Error ?? result.Status}");
    Console.WriteLine($"  Final permit count: {gate.CurrentCount}");

    var passed = waited && callsWhileQueued == 0 && probe.QueueTime > carrierTimeout
        && result is { Status: "InTransit", Error: null } && gate.CurrentCount == 1 && tracked == 1;

    return new Row("04 Timeout boundary", "Success after long queue",
        result.Error is null ? "Success after long queue" : result.Error, tracked, gate.CurrentCount, Validation(passed));
}

// ---------- Mock metrics and helpers ----------

// Confirms that the mock is idle, then resets its counters.
async Task ResetMockAsync()
{
    var metrics = await client.GetFromJsonAsync<Metrics>("metrics", overall.Token);
    Require(metrics?.ActiveCalls == 0, "The mock is busy. Stop other clients and run again.");

    using var reset = await client.PostAsync("metrics/reset", content: null, overall.Token);
    Require(reset.StatusCode != HttpStatusCode.Conflict,
        "Metrics reset returned HTTP 409: the mock is busy. Stop other clients and run again.");
    reset.EnsureSuccessStatusCode();
}

// Polls until the condition is true. Returns null if the time limit passes first.
async Task<Metrics?> PollMetricsAsync(Func<Metrics, bool> condition, TimeSpan limit, CancellationToken token)
{
    using var bounded = CancellationTokenSource.CreateLinkedTokenSource(token);
    bounded.CancelAfter(limit);
    try
    {
        while (true)
        {
            var metrics = await client.GetFromJsonAsync<Metrics>("metrics", bounded.Token);
            if (metrics is not null && condition(metrics)) return metrics;
            await Task.Delay(20, bounded.Token);
        }
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested)
    {
        return null;
    }
}

// Cleanup uses its own time limit, never a scenario token that may already be cancelled.
async Task<Metrics> ReadIdleMetricsAsync()
{
    var metrics = await PollMetricsAsync(m => m.ActiveCalls == 0, TimeSpan.FromSeconds(5), CancellationToken.None);
    Require(metrics is not null, "The mock did not become idle within five seconds.");
    return metrics!;
}

// Waits for a task to end without throwing, and marks any exception as observed.
static async Task ObserveAsync(Task task)
{
    await Task.WhenAny(task);
    _ = task.Exception;
}

static void Heading(string title) => Console.WriteLine($"{Environment.NewLine}=== {title} ===");

static string Validation(bool passed) => passed ? "PASS" : "FAIL";

static void Print(Row[] rows)
{
    Heading("Validation");
    Console.WriteLine("Scenario                | Expected                       | Actual                         | Calls | Permits | Status");
    Console.WriteLine("------------------------|--------------------------------|--------------------------------|-------|---------|-------");
    foreach (var row in rows)
    {
        Console.WriteLine($"{row.Scenario,-23} | {row.Expected,-30} | {row.Actual,-30} | {row.Calls,5} | " +
            $"{row.Permits?.ToString() ?? "-",7} | {row.Validation}");
    }
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class GateProbe
{
    public bool HadToWait { get; set; }
    public bool EnteredProtectedCall { get; set; }
    public TimeSpan QueueTime { get; set; }
}

record TrackingResponse(string ShipmentId, string Carrier, string Status);
record CarrierResult(string ShipmentId, string Carrier, string? Status, string? Error, TimeSpan Elapsed);
record Metrics(int StartedCalls, int ActiveCalls, int PeakActiveCalls);
record Row(string Scenario, string Expected, string Actual, int Calls, int? Permits, string Validation);
