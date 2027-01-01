// M04: bounded concurrency. Start CarrierMock.Api on port 5002, then run from the repository root:
//   dotnet run -c Release --file demos/M04/BoundedConcurrency.cs
// No other client may use the mock during the run.

// File-based apps use Native AOT settings by default. These turn off reflection-based JSON.
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const int Limit = 3;

// 12 different shipments. The mock fails SHP-0011 and delays SHP-0012, so they are not used.
var shipments = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 13, 14 }
    .Select((number, index) => (Id: $"SHP-{number:D4}", Carrier: "ABC"[index % 3].ToString()))
    .ToArray();

// One client for the whole demo. The overall token below is the only timeout.
using var client = new HttpClient
{
    BaseAddress = new Uri("http://localhost:5002"),
    Timeout = Timeout.InfiniteTimeSpan
};

using var overall = new CancellationTokenSource(TimeSpan.FromSeconds(60));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; overall.Cancel(); }; // Ctrl+C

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
    // Warm-up: open the connections and compile the code paths. Nothing here is measured.
    Validate(await RunUnboundedAsync(overall.Token), batches: 1);
    using (var warmUpGate = new SemaphoreSlim(Limit, Limit))
    {
        Validate(await RunParallelBatchAsync(warmUpGate, overall.Token), batches: 1);
    }

    // MinPeak and MaxPeak describe the peak that proves the point of each scenario.
    Measurement[] rows =
    [
        await MeasureAsync("01 Unbounded WhenAll", 1, RunUnboundedAsync, minPeak: Limit + 1, maxPeak: 12),
        await MeasureAsync("02 SemaphoreSlim", 1, RunSemaphoreAsync, minPeak: Limit, maxPeak: Limit),
        await MeasureAsync("03 Parallel.ForEachAsync", 1,
            token => RunParallelBatchAsync(sharedGate: null, token), minPeak: Limit, maxPeak: Limit),
        await MeasureAsync("04 Independent limits", 2, RunIndependentBatchesAsync, minPeak: Limit + 1, maxPeak: 2 * Limit),
        await MeasureAsync("05 Shared limit", 2, RunSharedLimitAsync, minPeak: Limit, maxPeak: Limit)
    ];

    Print(rows);
    return rows.All(row => row.Status == "PASS") ? 0 : 1;
}
catch (OperationCanceledException) when (overall.IsCancellationRequested)
{
    Console.Error.WriteLine("ERROR: Cancelled (Ctrl+C or the 60-second demo limit). No valid results to report.");
    return 1;
}
catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"ERROR: Validation failed. No valid results to report. {ex.Message}");
    return 1;
}

// 01: no limit. All 12 calls start at once. Task.WhenAll only waits for them.
Task<TrackingResponse[]> RunUnboundedAsync(CancellationToken token) =>
    Task.WhenAll(shipments.Select(shipment => TrackAsync(shipment, token)));

// 02: a semaphore limits the HTTP calls to three.
async Task<TrackingResponse[]> RunSemaphoreAsync(CancellationToken token)
{
    using var gate = new SemaphoreSlim(Limit, Limit);

    // This still creates 12 tasks at once. Nine of them wait for a permit and use memory.
    // "return await" keeps the semaphore alive until every task has finished.
    return await Task.WhenAll(shipments.Select(shipment => TrackWithGateAsync(shipment, gate, token)));
}

// 03: one loop runs at most three bodies at a time.
// Scenarios 04 and 05 reuse it. Only 05 passes a shared gate.
async Task<TrackingResponse[]> RunParallelBatchAsync(SemaphoreSlim? sharedGate, CancellationToken token)
{
    var results = new TrackingResponse[shipments.Length];
    var options = new ParallelOptions { MaxDegreeOfParallelism = Limit, CancellationToken = token };

    await Parallel.ForEachAsync(Enumerable.Range(0, shipments.Length), options, async (index, loopToken) =>
    {
        // Each iteration writes only its own index, so input order is kept.
        results[index] = sharedGate is null
            ? await TrackAsync(shipments[index], loopToken)
            : await TrackWithGateAsync(shipments[index], sharedGate, loopToken);
    });

    return results;
}

// 04: two batches, each with its own limit of three. Together they can reach six.
async Task<TrackingResponse[]> RunIndependentBatchesAsync(CancellationToken token)
{
    var batches = await Task.WhenAll(
        RunParallelBatchAsync(sharedGate: null, token),
        RunParallelBatchAsync(sharedGate: null, token));

    return [.. batches[0], .. batches[1]];
}

// 05: two batches share ONE semaphore. This limits this process only, not other processes.
async Task<TrackingResponse[]> RunSharedLimitAsync(CancellationToken token)
{
    using var sharedGate = new SemaphoreSlim(Limit, Limit);

    var batches = await Task.WhenAll(
        RunParallelBatchAsync(sharedGate, token),
        RunParallelBatchAsync(sharedGate, token));

    return [.. batches[0], .. batches[1]];
}

async Task<TrackingResponse> TrackWithGateAsync(
    (string Id, string Carrier) shipment, SemaphoreSlim gate, CancellationToken token)
{
    await gate.WaitAsync(token); // Outside try: if the wait is cancelled, there is no permit to release.
    try
    {
        return await TrackAsync(shipment, token);
    }
    finally
    {
        gate.Release();
    }
}

async Task<TrackingResponse> TrackAsync((string Id, string Carrier) shipment, CancellationToken token)
{
    using var response = await client.GetAsync($"carriers/{shipment.Carrier}/track/{shipment.Id}", token);
    Require(response.StatusCode == HttpStatusCode.OK, $"{shipment.Id} returned HTTP {(int)response.StatusCode}.");

    var body = await response.Content.ReadFromJsonAsync<TrackingResponse>(token);
    Require(body is not null, $"{shipment.Id} returned an empty body.");
    return body!;
}

// Checks the count, and the shipment and carrier at every position (input order).
void Validate(TrackingResponse[] results, int batches)
{
    Require(results.Length == batches * shipments.Length,
        $"Expected {batches * shipments.Length} results. Actual: {results.Length}.");

    for (var i = 0; i < results.Length; i++)
    {
        var (id, carrier) = shipments[i % shipments.Length];
        var status = carrier switch { "A" => "InTransit", "B" => "Delivered", _ => "Pending" };
        Require(results[i] == new TrackingResponse(id, carrier, status), $"Unexpected result at {i}: {results[i]}");
    }
}

async Task<Measurement> MeasureAsync(string scenario, int batches,
    Func<CancellationToken, Task<TrackingResponse[]>> run, int minPeak, int maxPeak)
{
    // Confirm that the mock is idle, then reset its counters.
    var before = await client.GetFromJsonAsync<Metrics>("metrics", overall.Token);
    Require(before?.ActiveCalls == 0, "The mock is busy. Stop other clients and run again.");
    using (var reset = await client.PostAsync("metrics/reset", content: null, overall.Token))
    {
        Require(reset.StatusCode != HttpStatusCode.Conflict,
            "Metrics reset returned HTTP 409: the mock is busy. Stop other clients and run again.");
        reset.EnsureSuccessStatusCode();
    }

    var stopwatch = Stopwatch.StartNew(); // Only the tracking workload is measured.
    var results = await run(overall.Token);
    stopwatch.Stop();

    var metrics = await client.GetFromJsonAsync<Metrics>("metrics", overall.Token);
    Validate(results, batches);
    var calls = batches * shipments.Length;
    Require(metrics?.StartedCalls == calls && metrics.ActiveCalls == 0,
        $"{scenario}: expected startedCalls={calls} and activeCalls=0. Actual: {metrics}");

    var peak = metrics!.PeakActiveCalls;
    var status = peak > maxPeak ? "LIMIT VIOLATED" : peak < minPeak ? "INCONCLUSIVE" : "PASS";

    return new Measurement(scenario, batches, calls, results.Length, stopwatch.Elapsed, peak, minPeak, maxPeak, status);
}

static void Print(Measurement[] rows)
{
    Console.WriteLine("Scenario                 | Batches | Total calls | Successful | Elapsed ms | Calls/s | Peak | Status");
    Console.WriteLine("-------------------------|---------|-------------|------------|------------|---------|------|-------");
    foreach (var row in rows)
    {
        Console.WriteLine(
            $"{row.Scenario,-24} | {row.Batches,7} | {row.Calls,11} | {row.Successful,10} | " +
            $"{row.Elapsed.TotalMilliseconds,10:F0} | {row.Calls / row.Elapsed.TotalSeconds,7:F2} | {row.Peak,4} | {row.Status}");
    }
    Console.WriteLine();

    var problems = rows.Where(row => row.Status != "PASS").ToArray();
    foreach (var row in problems)
    {
        Console.WriteLine(row.Status == "INCONCLUSIVE"
            ? $"INCONCLUSIVE {row.Scenario}: peak {row.Peak}, needed at least {row.MinPeak}. The calls did not overlap enough. " +
              "This is not a limit violation. Close other load on this computer and run again."
            : $"LIMIT VIOLATED {row.Scenario}: peak {row.Peak}, maximum {row.MaxPeak}. Check the code and other mock clients.");
    }
    if (problems.Length > 0) return;

    Console.WriteLine("Observations:");
    if (rows[0].Elapsed < rows[1].Elapsed && rows[0].Elapsed < rows[2].Elapsed)
    {
        Console.WriteLine("- Unbounded concurrency was the fastest single batch in this controlled mock. This says nothing about production.");
    }
    Console.WriteLine("- SemaphoreSlim protects the operation inside its permit boundary.");
    Console.WriteLine("- Parallel.ForEachAsync limits one loop invocation.");
    Console.WriteLine($"- Two independent limits of {Limit} reached a combined peak of {rows[3].Peak}.");
    Console.WriteLine("- A shared semaphore protected both batches inside this one process.");
    Console.WriteLine("- A concurrency limit does not guarantee a fixed requests-per-second rate.");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

record TrackingResponse(string ShipmentId, string Carrier, string Status);
record Metrics(int StartedCalls, int ActiveCalls, int PeakActiveCalls);
record Measurement(string Scenario, int Batches, int Calls, int Successful, TimeSpan Elapsed,
    int Peak, int MinPeak, int MaxPeak, string Status);
