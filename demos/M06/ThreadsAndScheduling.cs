// M06: where does CPU-bound work run? No API is needed. Run from the repository root:
//   dotnet run -c Release --file demos/M06/ThreadsAndScheduling.cs

#:project ../../src/ShipmentPricing.Core/ShipmentPricing.Core.csproj

using System.Globalization;
using ShipmentPricing.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const int WorkItems = 12;
const int ShipmentsPerItem = 500;

try
{
    // Prepare all data before the observed work. The dataset uses a fixed random seed.
    var (shipments, routes) = Pricing.Data();
    Shipment[][] ranges = shipments.Take(WorkItems * ShipmentsPerItem).Chunk(ShipmentsPerItem).ToArray();

    Console.WriteLine($"Logical processors available to this process: {Environment.ProcessorCount}");
    Console.WriteLine($"Initial thread: {Environment.CurrentManagedThreadId}, " +
        $"ThreadPool thread: {Thread.CurrentThread.IsThreadPoolThread}");

    // Synchronous CPU-bound work. It starts and ends on one thread. No console output inside.
    Observation Price(int workItem, Shipment[] range)
    {
        var results = Pricing.Sequential(range, routes); // routes are only read.
        return new(workItem, Environment.CurrentManagedThreadId, Thread.CurrentThread.IsThreadPoolThread, results);
    }

    // ---------- 01: direct call ----------
    var directCaller = Environment.CurrentManagedThreadId;
    var direct = Price(1, ranges[0]);

    Console.WriteLine();
    Console.WriteLine("01 Direct execution");
    Console.WriteLine($"  Caller thread {directCaller}, work thread {direct.ThreadId}, ThreadPool: {direct.IsPoolThread}");
    Console.WriteLine($"  Shipments {direct.Results.Length}, checksum {Checksum(direct)}");
    Require(direct.ThreadId == directCaller, "A direct call should run on the calling thread.");

    // ---------- 02: one Task.Run ----------
    var caller = Environment.CurrentManagedThreadId;
    var scheduled = await Task.Run(() => Price(1, ranges[0])); // Queued to the ThreadPool.
    var continuation = Environment.CurrentManagedThreadId;

    Console.WriteLine();
    Console.WriteLine("02 Task.Run");
    Console.WriteLine($"  Caller thread before scheduling: {caller}");
    Console.WriteLine($"  Worker thread: {scheduled.ThreadId}, ThreadPool: {scheduled.IsPoolThread}");
    Console.WriteLine($"  Continuation thread after await: {continuation}"); // Same or another worker: both are valid.
    Console.WriteLine($"  Shipments {scheduled.Results.Length}, checksum {Checksum(scheduled)}");
    Require(scheduled.IsPoolThread, "Task.Run should use a ThreadPool thread with the default scheduler.");
    Require(scheduled.Results.SequenceEqual(direct.Results), "Direct and Task.Run results differ.");

    // ---------- 03: twelve Task.Run calls ----------
    Task<Observation>[] tasks = Enumerable.Range(1, WorkItems)
        .Select(id => Task.Run(() => Price(id, ranges[id - 1])))
        .ToArray();
    Observation[] observations = await Task.WhenAll(tasks); // Each task returns its own result.

    Console.WriteLine();
    Console.WriteLine("03 Twelve scheduled work items");
    Console.WriteLine("  Work item | Thread | ThreadPool | Shipments |    Checksum");
    Console.WriteLine("  ----------|--------|------------|-----------|------------");
    foreach (var o in observations.OrderBy(o => o.WorkItem))
    {
        Console.WriteLine($"  {o.WorkItem,9} | {o.ThreadId,6} | {o.IsPoolThread,-10} | {o.Results.Length,9} | {Checksum(o),11}");
    }

    var threads = observations.Select(o => o.ThreadId).Distinct().Count();
    Console.WriteLine($"  Scheduled: {tasks.Length}, completed: {tasks.Count(task => task.IsCompletedSuccessfully)}");
    Console.WriteLine($"  Distinct worker thread IDs: {threads}. Logical processors: {Environment.ProcessorCount}");
    Console.WriteLine(threads < observations.Length
        ? "  Thread reuse observed: at least one worker ran more than one work item."
        : "  Thread reuse not observed in this run: every work item had a different worker.");
    if (observations.Any(o => o.ThreadId == scheduled.ThreadId))
    {
        Console.WriteLine($"  Worker {scheduled.ThreadId} from scenario 02 was used again here.");
    }

    // ---------- Correctness ----------
    var reference = Pricing.Sequential(shipments[..(WorkItems * ShipmentsPerItem)], routes);
    Require(observations.Select(o => o.WorkItem).Order().SequenceEqual(Enumerable.Range(1, WorkItems)),
        "Each work item should appear exactly once.");
    Require(observations.All(o => o.IsPoolThread), "Every scheduled work item should use a ThreadPool thread.");
    // Same shipments, same order, same route and cost: nothing is missing or duplicated.
    Require(observations.OrderBy(o => o.WorkItem).SelectMany(o => o.Results).SequenceEqual(reference),
        "Scheduled results differ from the sequential reference.");

    Console.WriteLine();
    Console.WriteLine($"PASS: {reference.Length} shipments match the sequential reference.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

// A simple deterministic summary for the screen. Validation compares every result.
static decimal Checksum(Observation observation) => observation.Results.Sum(result => result.TotalCost);

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

record Observation(int WorkItem, int ThreadId, bool IsPoolThread, PricingResult[] Results);
