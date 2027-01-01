// M03: Task.WhenAll with one success and two failures.
// Start CarrierMock.Api on port 5002, then run from the repository root:
//   dotnet run -c Release --file demos/M03/WhenAll.cs

using System.Diagnostics;
using System.Globalization;
using System.Net;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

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
    var stopwatch = Stopwatch.StartNew();

    // Each call to GetStringAsync starts an operation. All three start before the first await.
    Task<string> carrierA = client.GetStringAsync("carriers/A/track/SHP-0001");
    Task<string> carrierB = client.GetStringAsync("carriers/B/track/SHP-0011");
    Task<string> carrierC = client.GetStringAsync("carriers/C/track/SHP-0011");

    // WhenAll does not start anything. It returns one task that represents the three.
    Task<string[]> allCalls = Task.WhenAll(carrierA, carrierB, carrierC);

    HttpRequestException? awaited = null;
    try
    {
        await allCalls;
    }
    catch (HttpRequestException ex)
    {
        awaited = ex; // Only one exception, although two calls failed.
    }
    stopwatch.Stop();

    // The combined task keeps every failure.
    var aggregated = allCalls.Exception?.InnerExceptions;

    (string Name, Task<string> Call)[] carriers =
        [("Carrier A", carrierA), ("Carrier B", carrierB), ("Carrier C", carrierC)];

    foreach (var (name, call) in carriers)
    {
        Console.WriteLine($"{name}: {call.Status}{(call.IsFaulted ? $", HTTP {StatusOf(call)}" : "")}");
    }

    Console.WriteLine($"Combined task status: {allCalls.Status}");
    Console.WriteLine($"Exception seen by await: {awaited?.GetType().Name ?? "none"}");
    Console.WriteLine($"Aggregated exception count: {aggregated?.Count ?? 0}");
    if (carrierA.IsCompletedSuccessfully)
    {
        Console.WriteLine($"Carrier A result: {await carrierA}");
    }
    Console.WriteLine($"Total elapsed: {stopwatch.Elapsed.TotalMilliseconds:F0} ms");

    Require(carrierA.Status == TaskStatus.RanToCompletion, "Carrier A should be RanToCompletion.");
    Require(carrierB.Status == TaskStatus.Faulted, "Carrier B should be Faulted.");
    Require(carrierC.Status == TaskStatus.Faulted, "Carrier C should be Faulted.");
    Require(allCalls.Status == TaskStatus.Faulted, "The combined task should be Faulted.");
    Require(aggregated?.Count == 2, "The combined task should hold exactly two exceptions.");
    Require(StatusOf(carrierB) == 503 && StatusOf(carrierC) == 503, "Both failures should be HTTP 503.");
    // Do not assume which of the two exceptions await throws.
    Require(awaited is not null && aggregated!.Contains(awaited), "await should throw one of the aggregated exceptions.");

    Console.WriteLine("PASS: the two HTTP 503 failures were expected.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: Unexpected behavior. {ex.GetType().Name}: {ex.Message}");
    return 1;
}

static int? StatusOf(Task call) =>
    (int?)(call.Exception?.InnerException as HttpRequestException)?.StatusCode;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
