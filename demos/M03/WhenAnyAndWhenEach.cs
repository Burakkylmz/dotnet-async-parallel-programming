// M03: Task.WhenAny and Task.WhenEach. No API is needed. Run from the repository root:
//   dotnet run -c Release --file demos/M03/WhenAnyAndWhenEach.cs

using System.Diagnostics;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

try
{
    await RunWhenAnyAsync();
    await RunWhenEachAsync();
    Console.WriteLine();
    Console.WriteLine("PASS: all operations were observed, including the expected failures.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: Unexpected behavior. {ex.GetType().Name}: {ex.Message}");
    return 1;
}

async Task RunWhenAnyAsync()
{
    Console.WriteLine("Part A: Task.WhenAny");
    var stopwatch = Stopwatch.StartNew();
    Dictionary<Task<string>, string> operations = StartOperations();

    // The outer task completes when any one operation completes, even if that operation failed.
    Task<Task<string>> whenAny = Task.WhenAny(operations.Keys);
    Task<string> first = await whenAny; // First await: get the completed task.

    Console.WriteLine($"Outer task status: {whenAny.Status}");
    Console.WriteLine($"First completed: {operations[first]}, status {first.Status}, after {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
    Console.WriteLine($"Operations still incomplete: {operations.Keys.Count(task => !task.IsCompleted)}");

    // Second await: get the result, or the exception, of the first completed task.
    await ObserveAsync(first, operations[first]);

    // The other operations are NOT cancelled. They continue, so we still observe them.
    foreach (var (task, name) in operations)
    {
        if (task != first) await ObserveAsync(task, name);
    }

    Require(whenAny.Status == TaskStatus.RanToCompletion, "The outer WhenAny task should be RanToCompletion.");
    Require(operations.Keys.All(task => task.IsCompleted), "All operations should be completed.");
    Require(operations.Keys.Count(task => task.IsCompletedSuccessfully) == 2
        && operations.Keys.Count(task => task.IsFaulted) == 1, "Expected two successes and one failure.");
    if (operations[first] != "Task B")
    {
        Console.WriteLine($"NOTE: Task B usually completes first. This run: {operations[first]}.");
    }
}

async Task RunWhenEachAsync()
{
    Console.WriteLine();
    Console.WriteLine("Part B: Task.WhenEach");
    var stopwatch = Stopwatch.StartNew();
    Dictionary<Task<string>, string> operations = StartOperations(); // A fresh set.

    var order = new List<string>();
    int succeeded = 0, failed = 0;

    await foreach (Task<string> completed in Task.WhenEach(operations.Keys))
    {
        string name = operations[completed];
        order.Add(name);
        var elapsed = stopwatch.Elapsed.TotalMilliseconds;

        // Each task has its own try/catch (in ObserveAsync), so one failure does not stop the loop.
        if (await ObserveAsync(completed, $"{order.Count}. {name} after {elapsed:F0} ms")) succeeded++;
        else failed++;
    }

    Require(order.Count == operations.Count && order.Distinct().Count() == operations.Count,
        "Each operation should be observed exactly once.");
    Require(succeeded == 2 && failed == 1, "Expected two successes and one failure.");

    var observed = string.Join(", ", order);
    Console.WriteLine($"Completion order: {observed}");
    if (observed != "Task B, Task C, Task A")
    {
        Console.WriteLine("NOTE: the usual order is Task B, Task C, Task A. Timing is not guaranteed.");
    }
}

// Returns true for success and false for the simulated failure. Other exceptions are not caught.
static async Task<bool> ObserveAsync(Task<string> task, string label)
{
    try
    {
        await task;
        Console.WriteLine($"  {label}: success");
        return true;
    }
    catch (SimulatedCarrierException ex)
    {
        Console.WriteLine($"  {label}: failure - {ex.Message}");
        return false;
    }
}

static Dictionary<Task<string>, string> StartOperations() => new()
{
    [SimulateAsync("Task A", 1000, fails: false)] = "Task A",
    [SimulateAsync("Task B", 200, fails: true)] = "Task B",
    [SimulateAsync("Task C", 500, fails: false)] = "Task C"
};

// Task.Delay stands for an I/O wait. No thread is blocked during the delay.
static async Task<string> SimulateAsync(string name, int delayMs, bool fails)
{
    await Task.Delay(delayMs);
    if (fails) throw new SimulatedCarrierException(name);
    return name;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class SimulatedCarrierException(string operation) : Exception($"Simulated failure in {operation}.");
