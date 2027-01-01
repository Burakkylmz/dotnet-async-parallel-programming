// M01: compare sequential and concurrent HTTP calls to CarrierMock.Api.
// Start the mock on port 5002, then run from the repository root:
//   dotnet run -c Release --file demos/M01/SequentialVsConcurrent.cs

// File-based apps use Native AOT settings by default. These turn off reflection-based JSON.
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

(string Carrier, string ShipmentId, string Status)[] shipments =
[
    ("A", "SHP-0001", "InTransit"),
    ("B", "SHP-0002", "Delivered"),
    ("C", "SHP-0003", "Pending")
];

using var client = new HttpClient
{
    BaseAddress = new Uri("http://localhost:5002"),
    Timeout = TimeSpan.FromSeconds(10)
};

try
{
    using var health = await client.GetAsync("health");
    health.EnsureSuccessStatusCode();
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
{
    Console.Error.WriteLine($"ERROR: CarrierMock.Api is unavailable at {client.BaseAddress}");
    Console.Error.WriteLine("Start it in another terminal:");
    Console.Error.WriteLine("  dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002");
    Console.Error.WriteLine($"Details: {ex.Message}");
    return 1;
}

try
{
    // Warm-up: compile the code paths and open the connections. Nothing here is measured.
    await RunSequentialAsync();
    await RunConcurrentAsync();

    var sequential = await MeasureAsync("Sequential", RunSequentialAsync, expectedPeak: 1);
    var concurrent = await MeasureAsync("Concurrent", RunConcurrentAsync, expectedPeak: shipments.Length);

    Console.WriteLine("Execution model | Total HTTP calls | Elapsed ms | Calls/second | Peak concurrent calls");
    Console.WriteLine("----------------|------------------|------------|--------------|----------------------");
    Print(sequential);
    Print(concurrent);
    return 0;
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
    or JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"ERROR: Validation failed. No valid results to report. {ex.Message}");
    return 1;
}

// One call at a time: the next request starts after the previous one completes.
async Task RunSequentialAsync()
{
    foreach (var shipment in shipments)
    {
        await TrackAsync(shipment);
    }
}

// All calls start first. Task.WhenAll then waits for all of them. It does not limit concurrency.
async Task RunConcurrentAsync()
{
    Task[] calls = shipments.Select(TrackAsync).ToArray(); // ToArray starts every call.
    await Task.WhenAll(calls);
}

async Task TrackAsync((string Carrier, string ShipmentId, string Status) shipment)
{
    using var response = await client.GetAsync($"carriers/{shipment.Carrier}/track/{shipment.ShipmentId}");
    Require(response.StatusCode == HttpStatusCode.OK,
        $"{shipment.ShipmentId} returned HTTP {(int)response.StatusCode}.");

    var body = await response.Content.ReadFromJsonAsync<TrackingResponse>();
    Require(body == new TrackingResponse(shipment.ShipmentId, shipment.Carrier, shipment.Status),
        $"{shipment.ShipmentId} returned unexpected data: {body}");
}

async Task<Measurement> MeasureAsync(string model, Func<Task> run, int expectedPeak)
{
    using (var reset = await client.PostAsync("metrics/reset", content: null))
    {
        Require(reset.StatusCode == HttpStatusCode.NoContent,
            $"Metrics reset returned HTTP {(int)reset.StatusCode}. Is another client using the mock?");
    }

    var stopwatch = Stopwatch.StartNew();
    await run();
    stopwatch.Stop();

    var metrics = await client.GetFromJsonAsync<Metrics>("metrics");
    Require(metrics == new Metrics(shipments.Length, 0, expectedPeak),
        $"{model}: expected startedCalls={shipments.Length}, activeCalls=0, peakActiveCalls={expectedPeak}. Actual: {metrics}");

    return new Measurement(model, metrics!.StartedCalls, stopwatch.Elapsed, metrics.PeakActiveCalls);
}

static void Print(Measurement m) => Console.WriteLine(
    $"{m.Model,-15} | {m.Calls,16} | {m.Elapsed.TotalMilliseconds,10:F0} | {m.Calls / m.Elapsed.TotalSeconds,12:F2} | {m.PeakCalls,21}");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

record TrackingResponse(string ShipmentId, string Carrier, string Status);
record Metrics(int StartedCalls, int ActiveCalls, int PeakActiveCalls);
record Measurement(string Model, int Calls, TimeSpan Elapsed, int PeakCalls);
