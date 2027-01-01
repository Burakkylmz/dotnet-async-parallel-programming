// M10: the M02 blocking and async endpoints under bounded concurrent load. Local APIs only.
// Start CarrierMock.Api (port 5002) and ShipmentTracking.Api (port 5001), then run:
//   dotnet run -c Release --file demos/M10/BlockingVsAsyncLoad.cs
// Options: -- --mode blocking|async|both   --reverse (async first)   --long (960 requests)

#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const int Concurrency = 24;
const int WarmUpRequests = 3;
const string ShipmentId = "SHP-0001";
const string TrackingApi = "http://localhost:5001";
const string CarrierApi = "http://localhost:5002";

var mode = "both";
var reverse = false;
var total = 96;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--mode" && i + 1 < args.Length && args[i + 1] is "blocking" or "async" or "both") mode = args[++i];
    else if (args[i] == "--reverse") reverse = true;
    else if (args[i] == "--long") total = 960; // Same concurrency; long enough for runtime counters.
    else
    {
        Console.Error.WriteLine("Usage: [--mode blocking|async|both] [--reverse] [--long]");
        return 2;
    }
}

string[] endpoints = mode == "both" ? ["blocking", "async"] : [mode];
if (reverse) Array.Reverse(endpoints);

// One client for the whole process. The connection limit is above the concurrency, so it does not queue.
using var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 100, UseProxy = false })
{
    Timeout = TimeSpan.FromSeconds(10) // Per request. Longer than the server's two-second carrier timeout.
};

// A different, longer limit for the whole demo, and Ctrl+C.
using var demo = new CancellationTokenSource(TimeSpan.FromMinutes(5));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; demo.Cancel(); };

try
{
    foreach (var api in new[] { CarrierApi, TrackingApi })
    {
        try
        {
            using var health = await client.GetAsync($"{api}/health", demo.Token);
            health.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !demo.IsCancellationRequested))
        {
            Console.Error.WriteLine($"ERROR: The API at {api} is not available. Start both APIs first. {ex.Message}");
            return 1;
        }
    }

    Console.WriteLine($"Requests per endpoint: {total}, maximum client concurrency: {Concurrency}");
    Console.WriteLine($"Order: {string.Join(", then ", endpoints)}. Logical processors (client): {Environment.ProcessorCount}");

    var scenarios = new List<Scenario>();
    foreach (var endpoint in endpoints)
    {
        scenarios.Add(await RunScenarioAsync(endpoint, demo.Token));
    }

    Print(scenarios);

    var failed = scenarios.Sum(s => s.Total - s.Succeeded);
    var wrongCalls = scenarios.Any(s => s.Succeeded == s.Total && s.MockStarted != s.Total);
    if (failed > 0) Console.Error.WriteLine($"ERROR: {failed} requests failed. The measurements above include this fact.");
    if (wrongCalls) Console.Error.WriteLine("ERROR: Mock call count does not match. Is another client using the mock?");
    return failed > 0 || wrongCalls ? 1 : 0;
}
catch (OperationCanceledException) when (demo.IsCancellationRequested)
{
    Console.Error.WriteLine("ERROR: Cancelled (Ctrl+C or the five-minute demo limit). No complete results.");
    return 1;
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"ERROR: Validation failed. {ex.Message}");
    return 1;
}

async Task<Scenario> RunScenarioAsync(string endpoint, CancellationToken token)
{
    var url = $"{TrackingApi}/demo/m02/{endpoint}/{ShipmentId}";

    // Small sequential warm-up, equal for both. It does not prepare the ThreadPool for concurrent load.
    for (var i = 0; i < WarmUpRequests; i++)
    {
        var warmUp = await SendAsync(url, token);
        Require(warmUp.Outcome == Outcome.Success, $"Warm-up of {endpoint} failed: {warmUp.Outcome}, HTTP {warmUp.Status}.");
    }

    await ReadIdleMetricsAsync(token);
    using (var reset = await client.PostAsync($"{CarrierApi}/metrics/reset", content: null, token))
    {
        Require(reset.StatusCode != HttpStatusCode.Conflict, "Metrics reset returned HTTP 409: the mock is busy.");
        reset.EnsureSuccessStatusCode();
    }

    var observations = new Observation[total]; // One writer for each index.
    var options = new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = token };

    // Total elapsed time: from scheduling the first request to completion of the last one.
    var elapsed = Stopwatch.StartNew();
    await Parallel.ForEachAsync(Enumerable.Range(0, total), options,
        async (index, loopToken) => observations[index] = await SendAsync(url, loopToken));
    elapsed.Stop();

    var metrics = await ReadIdleMetricsAsync(token);
    return new Scenario(endpoint, total, observations, elapsed.Elapsed, metrics.StartedCalls, metrics.PeakActiveCalls);
}

// Request latency: from the start of this HTTP call until the response body is read.
// Waiting for a free workload slot is not included.
async Task<Observation> SendAsync(string url, CancellationToken token)
{
    var stopwatch = Stopwatch.StartNew();
    try
    {
        using var response = await client.GetAsync(url, token);
        var body = await response.Content.ReadAsStringAsync(token);
        var latency = stopwatch.Elapsed.TotalMilliseconds;
        var status = (int)response.StatusCode;

        var outcome = response.StatusCode == HttpStatusCode.OK && IsExpected(body) ? Outcome.Success : Outcome.Unexpected;
        return new(outcome, status, latency);
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested)
    {
        return new(Outcome.ClientTimeout, null, stopwatch.Elapsed.TotalMilliseconds);
    }
    catch (HttpRequestException)
    {
        return new(Outcome.TransportError, null, stopwatch.Elapsed.TotalMilliseconds);
    }
}

static bool IsExpected(string body)
{
    try
    {
        return JsonSerializer.Deserialize<TrackingResult>(body, JsonSerializerOptions.Web)
            == new TrackingResult(ShipmentId, "A", "InTransit", null);
    }
    catch (JsonException) { return false; }
}

async Task<Metrics> ReadIdleMetricsAsync(CancellationToken token)
{
    for (var attempt = 0; attempt < 100; attempt++)
    {
        var metrics = await client.GetFromJsonAsync<Metrics>($"{CarrierApi}/metrics", token);
        if (metrics is { ActiveCalls: 0 }) return metrics;
        await Task.Delay(50, token);
    }
    throw new InvalidOperationException("The mock is busy. Stop other clients and run again.");
}

static void Print(List<Scenario> scenarios)
{
    Console.WriteLine();
    Console.WriteLine("Endpoint | Total |  OK | Failed | Concurrency | Elapsed ms |  OK/s | Mock peak");
    Console.WriteLine("---------|-------|-----|--------|-------------|------------|-------|----------");
    foreach (var s in scenarios)
    {
        Console.WriteLine($"{s.Endpoint,-8} | {s.Total,5} | {s.Succeeded,3} | {s.Total - s.Succeeded,6} | {Concurrency,11} | " +
            $"{s.Elapsed.TotalMilliseconds,10:F0} | {s.Succeeded / s.Elapsed.TotalSeconds,5:F1} | {s.MockPeak,9}");
    }

    Console.WriteLine();
    Console.WriteLine("Latency of SUCCESSFUL requests only, in milliseconds (nearest-rank percentiles)");
    Console.WriteLine("Endpoint | Average |   P50 |   P95 |   Max");
    Console.WriteLine("---------|---------|-------|-------|------");
    foreach (var s in scenarios)
    {
        var sorted = s.Observations.Where(o => o.Outcome == Outcome.Success).Select(o => o.LatencyMs).Order().ToArray();
        Console.WriteLine(sorted.Length == 0
            ? $"{s.Endpoint,-8} | no successful requests"
            : $"{s.Endpoint,-8} | {sorted.Average(),7:F0} | {Percentile(sorted, 50),5:F0} | " +
              $"{Percentile(sorted, 95),5:F0} | {sorted[^1],5:F0}");
    }

    Console.WriteLine();
    foreach (var s in scenarios)
    {
        var statuses = s.Observations.Where(o => o.Status is not null).GroupBy(o => o.Status).OrderBy(g => g.Key)
            .Select(g => $"{g.Key} x {g.Count()}");
        Console.WriteLine($"{s.Endpoint}: HTTP status [{string.Join(", ", statuses)}], " +
            $"unexpected responses {s.Count(Outcome.Unexpected)}, client timeouts {s.Count(Outcome.ClientTimeout)}, " +
            $"transport errors {s.Count(Outcome.TransportError)}, attempted {s.Total / s.Elapsed.TotalSeconds:F1}/s, " +
            $"mock calls {s.MockStarted}");
    }
}

// Nearest rank: the smallest sample with at least p percent of the samples at or below it.
static double Percentile(double[] sorted, int p) => sorted[(int)Math.Ceiling(p * sorted.Length / 100.0) - 1];

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

enum Outcome { Success, Unexpected, ClientTimeout, TransportError }
record Observation(Outcome Outcome, int? Status, double LatencyMs);
record TrackingResult(string ShipmentId, string Carrier, string? Status, string? Error);
record Metrics(int StartedCalls, int ActiveCalls, int PeakActiveCalls);
record Scenario(string Endpoint, int Total, Observation[] Observations, TimeSpan Elapsed, int MockStarted, int MockPeak)
{
    public int Count(Outcome outcome) => Observations.Count(o => o.Outcome == outcome);
    public int Succeeded => Count(Outcome.Success);
}
