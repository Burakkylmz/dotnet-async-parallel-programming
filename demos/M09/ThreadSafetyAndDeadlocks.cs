// M09: thread safety and deadlocks. No API is needed. Run from the repository root:
//   dotnet run -c Release --file demos/M09/ThreadSafetyAndDeadlocks.cs

using System.Collections.Concurrent;

const string ShipmentId = "SHP-0001";
var safetyTimeout = TimeSpan.FromSeconds(5); // Only so that a bug cannot hang the demo.

try
{
    // ========== Demo 01: a thread-safe collection and a business workflow ==========
    var unsafeRun = await RunCheckThenActAsync();
    var atomicRun = await RunAtomicReservationAsync();

    Console.WriteLine("Demo 01: register one shipment from two workers");
    Console.WriteLine();
    Console.WriteLine("Strategy                | Entries | Labels | Result");
    Console.WriteLine("------------------------|---------|--------|---------------------------");
    var duplicated = unsafeRun is { SawMissing: 2, Entries: 1, Labels: 2 };
    var reservedOnce = atomicRun is { Reservations: 1, Entries: 1, Labels: 1, Status: "Registered" };
    Console.WriteLine($"{"A: check, then act",-23} | {unsafeRun.Entries,7} | {unsafeRun.Labels,6} | " +
        (duplicated ? "DUPLICATE LABEL (expected)" : "FAIL"));
    Console.WriteLine($"{"B: TryAdd reservation",-23} | {atomicRun.Entries,7} | {atomicRun.Labels,6} | " +
        (reservedOnce ? "PASS" : "FAIL"));
    Console.WriteLine($"  A: workers that saw 'missing': {unsafeRun.SawMissing}");
    Console.WriteLine($"  B: successful reservations: {atomicRun.Reservations}, final status: {atomicRun.Status}");

    Require(duplicated, "The check-then-act example should create two labels for one entry.");
    Require(reservedOnce, "The TryAdd example should create exactly one label.");

    // ========== Demo 02: lock ordering ==========
    var opposite = RunOppositeLockOrdering();

    Console.WriteLine();
    Console.WriteLine("Demo 02A: opposite lock ordering (potential circular dependency)");
    Console.WriteLine($"  Worker A holds warehouse 1: {opposite.AHoldsFirst}");
    Console.WriteLine($"  Worker B holds warehouse 2: {opposite.BHoldsFirst}");
    Console.WriteLine($"  Worker A got warehouse 2 immediately: {opposite.AGotSecond}");
    Console.WriteLine($"  Worker B got warehouse 1 immediately: {opposite.BGotSecond}");

    var circular = opposite is { AHoldsFirst: true, BHoldsFirst: true, AGotSecond: false, BGotSecond: false };
    Console.WriteLine($"  Observation: {(circular ? "each worker needs the lock that the other holds" : "UNEXPECTED")}");
    if (circular)
    {
        Console.WriteLine("  With blocking lock calls, this could deadlock. No deadlock occurred here.");
    }
    Console.WriteLine($"  Cleanup: workers terminated: {opposite.Terminated}, locks free again: {opposite.LocksFree}");

    Require(circular, "Both second acquisitions should fail while both first locks are held.");
    Require(opposite is { Terminated: true, LocksFree: true }, "Cleanup is incomplete.");

    var ordered = await RunOrderedTransfersAsync();

    Console.WriteLine();
    Console.WriteLine("Demo 02B: consistent lock ordering (lower warehouse ID first)");
    Console.WriteLine("  Initial capacity: warehouse 1 = 100, warehouse 2 = 100");
    Console.WriteLine($"  Final capacity:   warehouse 1 = {ordered.Capacity1}, warehouse 2 = {ordered.Capacity2}");
    Console.WriteLine($"  Completed transfers: {ordered.Completed}, total capacity: {ordered.Capacity1 + ordered.Capacity2}");

    var correct = ordered is { Capacity1: 110, Capacity2: 90, Completed: 2 };
    Console.WriteLine($"  Status: {(correct ? "PASS" : "FAIL")}");
    Require(correct, "The ordered transfers produced a wrong result.");

    Console.WriteLine();
    Console.WriteLine("PASS: all checks passed.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

// ---------- 01A: check-then-act (ANTI-PATTERN, for teaching only) ----------
// Each dictionary call is thread-safe. The three steps together are not atomic.
async Task<(int SawMissing, int Entries, int Labels)> RunCheckThenActAsync()
{
    var registrations = new ConcurrentDictionary<string, string>();
    var labelsCreated = 0;
    var sawMissing = 0;

    // Signals only control the order, so that both checks happen before any update.
    TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource[] hasChecked = [NewSignal(), NewSignal()];
    var mayContinue = NewSignal();

    async Task WorkerAsync(int worker)
    {
        var missing = !registrations.ContainsKey(ShipmentId); // 1. Check.
        hasChecked[worker].SetResult();
        await mayContinue.Task;

        if (missing)
        {
            Interlocked.Increment(ref sawMissing);
            Interlocked.Increment(ref labelsCreated);         // 2. Create the label (simulated).
            registrations[ShipmentId] = "Registered";         // 3. Register.
        }
    }

    Task[] workers = [WorkerAsync(0), WorkerAsync(1)];
    try
    {
        await Task.WhenAll(hasChecked.Select(signal => signal.Task)).WaitAsync(safetyTimeout);
    }
    finally
    {
        mayContinue.TrySetResult();
        await Task.WhenAll(workers).WaitAsync(safetyTimeout); // Observe both workers in every case.
    }

    return (sawMissing, registrations.Count, labelsCreated);
}

// ---------- 01B: reserve the key first ----------
async Task<(int Reservations, int Entries, int Labels, string Status)> RunAtomicReservationAsync()
{
    var registrations = new ConcurrentDictionary<string, string>();
    var labelsCreated = 0;
    var reservations = 0;

    void Register()
    {
        // TryAdd checks and inserts in one atomic step. Only one caller gets true.
        if (!registrations.TryAdd(ShipmentId, "Processing")) return;

        Interlocked.Increment(ref reservations);
        Interlocked.Increment(ref labelsCreated); // Simulated. A real failure here needs a recovery policy.
        Require(registrations.TryUpdate(ShipmentId, "Registered", "Processing"), "Unexpected status.");
    }

    // The result is the same whether the two tasks overlap or not.
    await Task.WhenAll(Task.Run(Register), Task.Run(Register)).WaitAsync(safetyTimeout);

    return (reservations, registrations.Count, labelsCreated, registrations[ShipmentId]);
}

// ---------- 02A: opposite order, observed safely ----------
// Explicit threads, because both must hold a lock at the same time.
// The second acquisition uses TryEnter, which does not block. So no deadlock can happen.
(bool AHoldsFirst, bool BHoldsFirst, bool AGotSecond, bool BGotSecond, bool Terminated, bool LocksFree)
    RunOppositeLockOrdering()
{
    Lock warehouse1 = new();
    Lock warehouse2 = new();
    var holdsFirst = new bool[2];
    var gotSecond = new bool[2];
    var errors = new Exception?[2];
    using var bothWorkers = new Barrier(2);

    void Meet()
    {
        if (!bothWorkers.SignalAndWait(safetyTimeout))
        {
            throw new TimeoutException("The other worker did not arrive.");
        }
    }

    void Worker(int index, Lock first, Lock second)
    {
        try
        {
            lock (first) // Released by this thread, also after an exception.
            {
                holdsFirst[index] = true;
                Meet(); // Both first locks are now held.

                if (second.TryEnter())
                {
                    try { gotSecond[index] = true; }
                    finally { second.Exit(); }
                }

                Meet(); // Keep the first lock until both attempts have finished.
            }
        }
        catch (Exception ex)
        {
            errors[index] = ex; // Reported by the main thread after Join.
        }
    }

    // IsBackground is a last safety net. The normal path joins both threads.
    Thread[] threads =
    [
        new(() => Worker(0, warehouse1, warehouse2)) { IsBackground = true },
        new(() => Worker(1, warehouse2, warehouse1)) { IsBackground = true }
    ];
    foreach (var thread in threads) thread.Start();

    var terminated = true;
    foreach (var thread in threads) terminated &= thread.Join(safetyTimeout * 3);

    var failures = errors.OfType<Exception>().ToArray();
    if (failures.Length > 0) throw new AggregateException("A lock ordering worker failed.", failures);
    Require(terminated, "A lock ordering worker did not terminate.");

    return (holdsFirst[0], holdsFirst[1], gotSecond[0], gotSecond[1], terminated,
        IsFree(warehouse1) && IsFree(warehouse2));

    static bool IsFree(Lock gate)
    {
        if (!gate.TryEnter()) return false;
        gate.Exit();
        return true;
    }
}

// ---------- 02B: one lock order for every transfer ----------
async Task<(int Capacity1, int Capacity2, int Completed)> RunOrderedTransfersAsync()
{
    var warehouse1 = new Warehouse(1, 100);
    var warehouse2 = new Warehouse(2, 100);
    var completed = 0;

    void Transfer(Warehouse from, Warehouse to, int amount)
    {
        // The lock order depends on the ID, not on the transfer direction.
        var (first, second) = from.Id < to.Id ? (from, to) : (to, from);

        lock (first.Gate)
        {
            lock (second.Gate)
            {
                from.Capacity -= amount;
                to.Capacity += amount;
                Interlocked.Increment(ref completed);
            }
        }
    }

    await Task.WhenAll(
        Task.Run(() => Transfer(warehouse1, warehouse2, 10)),
        Task.Run(() => Transfer(warehouse2, warehouse1, 20))).WaitAsync(safetyTimeout);

    // Both tasks are complete, so no other thread changes these values now.
    return (warehouse1.Capacity, warehouse2.Capacity, completed);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class Warehouse(int id, int capacity)
{
    public int Id { get; } = id;
    public Lock Gate { get; } = new();
    public int Capacity { get; set; } = capacity; // Change only while holding Gate.
}
