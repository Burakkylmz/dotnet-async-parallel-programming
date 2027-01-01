// M07: shared mutable state. No API is needed. Run from the repository root:
//   dotnet run -c Release --file demos/M07/SynchronizationAndSharedState.cs
// This demo is about correctness. It does not compare speed.

using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const int Workers = 8;
const int IncrementsPerWorker = 100_000;
const int Expected = Workers * IncrementsPerWorker;
const int SummaryShipmentsPerWorker = 1_000;

try
{
    var unsafeActual = await RunUnsafeCounterAsync();
    var controlled = await RunControlledLostUpdateAsync();
    var interlockedActual = await RunInterlockedCounterAsync();
    var lockedActual = await RunLockedCounterAsync();
    var summary = await RunShipmentSummaryAsync();

    // The reference: the same costs, added by one thread.
    var expectedCount = Workers * SummaryShipmentsPerWorker;
    var expectedTotal = Enumerable.Range(0, expectedCount).Sum(CostOf);

    Console.WriteLine($"Shared counter: {Workers} workers, {IncrementsPerWorker} increments per worker");
    Console.WriteLine();
    Console.WriteLine("Scenario                  | Expected |   Actual | Lost updates | Status");
    Console.WriteLine("--------------------------|----------|----------|--------------|---------------------");
    Print("01 Unsafe counter", Expected, unsafeActual,
        unsafeActual < Expected ? "RACE OBSERVED" : "NOT OBSERVED");
    Print("02 Controlled lost update", 102, controlled.Final,
        controlled is { CapturedA: 100, CapturedB: 100, Final: 101 } ? "EXPECTED LOST UPDATE" : "FAIL");
    Print("03 Interlocked", Expected, interlockedActual, Status(interlockedActual == Expected));
    Print("04 System.Threading.Lock", Expected, lockedActual, Status(lockedActual == Expected));

    if (unsafeActual == Expected)
    {
        Console.WriteLine();
        Console.WriteLine("No lost updates observed in this run.");
        Console.WriteLine("Correctness is still not guaranteed.");
    }

    Console.WriteLine();
    Console.WriteLine("02 detail: initial counter 100");
    Console.WriteLine($"  Worker A captured {controlled.CapturedA}, worker B captured {controlled.CapturedB}");
    Console.WriteLine($"  Expected final counter 102, actual {controlled.Final}, lost updates {102 - controlled.Final}");

    var consistent = summary.Count == expectedCount && summary.TotalCost == expectedTotal;
    Console.WriteLine();
    Console.WriteLine("04 Related fields under one lock");
    Console.WriteLine($"  Completed shipments: {summary.Count} (expected {expectedCount})");
    Console.WriteLine($"  Total cost: {summary.TotalCost:F2} (expected {expectedTotal:F2})");
    Console.WriteLine($"  Status: {Status(consistent)}");

    // Scenario 01 is an observation only. All other scenarios must be correct.
    Require(controlled is { CapturedA: 100, CapturedB: 100, Final: 101 }, "The controlled lost update is wrong.");
    Require(interlockedActual == Expected, "Interlocked counter is wrong.");
    Require(lockedActual == Expected, "Locked counter is wrong.");
    Require(consistent, "Shipment summary is wrong.");

    Console.WriteLine();
    Console.WriteLine("PASS: all deterministic checks passed.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

// Starts the same synchronous loop on several ThreadPool workers and waits for all of them.
Task RunWorkersAsync(Action<int> work) =>
    Task.WhenAll(Enumerable.Range(0, Workers).Select(worker => Task.Run(() => work(worker))));

// ---------- 01: natural race ----------
async Task<int> RunUnsafeCounterAsync()
{
    var completedShipments = 0;

    await RunWorkersAsync(_ =>
    {
        for (var i = 0; i < IncrementsPerWorker; i++)
        {
            completedShipments++; // ANTI-PATTERN, for teaching only: unsynchronized read-modify-write.
        }
    });

    return completedShipments;
}

// ---------- 02: one lost update, made to happen on purpose ----------
// We split "read, add, write" into visible steps. This shows one possible interleaving.
// It is not the code that the compiler produces for counter++.
async Task<(int CapturedA, int CapturedB, int Final)> RunControlledLostUpdateAsync()
{
    var completedShipments = 100;
    var captured = new int[2]; // One writer per index.
    var safetyTimeout = TimeSpan.FromSeconds(5); // Only so that a bug cannot hang the demo.

    TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource[] hasRead = [NewSignal(), NewSignal()];
    var mayWrite = NewSignal();

    async Task WorkerAsync(int worker)
    {
        var local = completedShipments; // 1. Read.
        captured[worker] = local;
        hasRead[worker].SetResult();
        await mayWrite.Task;            // 2. Wait until both workers have read.
        completedShipments = local + 1; // 3. Write a value based on the old read.
    }

    Task[] workers = [WorkerAsync(0), WorkerAsync(1)];
    try
    {
        await Task.WhenAll(hasRead.Select(signal => signal.Task)).WaitAsync(safetyTimeout);
    }
    finally
    {
        mayWrite.TrySetResult();
        await Task.WhenAll(workers).WaitAsync(safetyTimeout); // Observe both workers in every case.
    }

    return (captured[0], captured[1], completedShipments);
}

// ---------- 03: Interlocked ----------
async Task<int> RunInterlockedCounterAsync()
{
    var completedShipments = 0;

    await RunWorkersAsync(_ =>
    {
        for (var i = 0; i < IncrementsPerWorker; i++)
        {
            // Atomic: this one operation on this one variable. Not a whole business transaction.
            Interlocked.Increment(ref completedShipments);
        }
    });

    return completedShipments;
}

// ---------- 04: System.Threading.Lock ----------
async Task<int> RunLockedCounterAsync()
{
    var completedShipments = 0;
    Lock counterLock = new(); // Dedicated and private to this method. Keep the static type Lock.

    await RunWorkersAsync(_ =>
    {
        for (var i = 0; i < IncrementsPerWorker; i++)
        {
            lock (counterLock) // Short critical section: only the increment.
            {
                completedShipments++;
            }
        }
    });

    return completedShipments;
}

async Task<(int Count, decimal TotalCost)> RunShipmentSummaryAsync()
{
    var summary = new ShipmentSummary();

    await RunWorkersAsync(worker =>
    {
        var first = worker * SummaryShipmentsPerWorker; // Each worker has its own shipments.
        for (var i = 0; i < SummaryShipmentsPerWorker; i++)
        {
            summary.Add(CostOf(first + i));
        }
    });

    return summary.Read();
}

// Known input costs. This is not the pricing algorithm.
static decimal CostOf(int shipment) => 10m + shipment % 5 * 0.25m;

static string Status(bool passed) => passed ? "PASS" : "FAIL";

static void Print(string scenario, int expected, int actual, string status) =>
    Console.WriteLine($"{scenario,-25} | {expected,8} | {actual,8} | {expected - actual,12} | {status}");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// Count and total must change together, and must be read together.
sealed class ShipmentSummary
{
    private readonly Lock _sync = new();
    private int _count;
    private decimal _totalCost;

    public void Add(decimal cost)
    {
        lock (_sync)
        {
            _count++;
            _totalCost += cost;
        }
    }

    public (int Count, decimal TotalCost) Read()
    {
        lock (_sync) return (_count, _totalCost);
    }
}
