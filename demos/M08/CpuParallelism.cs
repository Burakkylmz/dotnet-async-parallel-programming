// M08: CPU data parallelism. No API is needed. Run from the repository root:
//   dotnet run -c Release --file demos/M08/CpuParallelism.cs
// The times are classroom observations, not a benchmark.

#:project ../../src/ShipmentPricing.Core/ShipmentPricing.Core.csproj

using System.Diagnostics;
using System.Globalization;
using ShipmentPricing.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

const int ShipmentCount = 2_000;
const int Rounds = 3;
const int WarmUpRounds = 3;

try
{
    // All input data is ready before any measurement. The loops only read it.
    var (allShipments, routes) = Pricing.Data();
    Shipment[] shipments = allShipments[..ShipmentCount];
    var degree = Math.Min(4, Environment.ProcessorCount);

    Console.WriteLine($"Logical processors available to this process: {Environment.ProcessorCount}");
    Console.WriteLine($"Configured degree of parallelism: {degree}");
    Console.WriteLine($"Shipments: {shipments.Length}, routes: {routes.Length}, measured rounds: {Rounds}");

    // Each operation allocates its result array and prices every shipment.
    (string Name, Func<PricingResult[]> Run)[] implementations =
    [
        ("Sequential", () => Pricing.Sequential(shipments, routes)),
        ("Parallel.For", RunParallelFor),
        ("Parallel.ForEach", RunParallelForEach),
        ("PLINQ (ordered)", RunPlinq)
    ];

    // The sequential result is the correctness reference.
    var reference = Pricing.Sequential(shipments, routes);
    Require(reference.Length == ShipmentCount
        && reference.Select(result => result.ShipmentId).SequenceEqual(shipments.Select(s => s.Id)),
        "The reference does not contain every shipment in input order.");

    // Warm-up: not measured, but checked. It gives the JIT time to optimize the hot code.
    for (var pass = 0; pass < WarmUpRounds; pass++)
    {
        foreach (var (name, run) in implementations)
        {
            Validate(name, run());
        }
    }


    var times = implementations.Select(_ => new double[Rounds]).ToArray();
    for (var round = 0; round < Rounds; round++)
    {
        for (var step = 0; step < implementations.Length; step++)
        {
            var i = (round + step) % implementations.Length; // Each round starts with another one.
            var stopwatch = Stopwatch.StartNew();
            var results = implementations[i].Run();
            stopwatch.Stop();

            times[i][round] = stopwatch.Elapsed.TotalMilliseconds;
            Validate(implementations[i].Name, results); // Outside the measured time.
        }
    }

    var sequentialMedian = Median(times[0]);

    Console.WriteLine();
    Console.WriteLine("Implementation   | Median ms | Speedup | Results | Correctness");
    Console.WriteLine("-----------------|-----------|---------|---------|------------");
    for (var i = 0; i < implementations.Length; i++)
    {
        var median = Median(times[i]);
        Console.WriteLine($"{implementations[i].Name,-16} | {median,9:F1} | " +
            $"{$"{sequentialMedian / median:F2}x",7} | {reference.Length,7} | PASS");
    }

    Console.WriteLine();
    Console.WriteLine("- All implementations use the same business algorithm.");
    Console.WriteLine("- Parallel execution adds scheduling overhead.");
    Console.WriteLine("- The degree of parallelism is a limit, not a thread count.");
    Console.WriteLine("- Input order comes from index ownership or ordered PLINQ.");
    Console.WriteLine("- Performance depends on workload and hardware.");
    Console.WriteLine("- Check correctness before you compare speed.");
    return 0;

    // Parallel.For: each index is processed once, so each result slot has one writer.
    // No lock is needed. The array is read only after the loop has finished.
    PricingResult[] RunParallelFor()
    {
        var results = new PricingResult[shipments.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = degree };

        Parallel.For(0, shipments.Length, options, i => results[i] = Pricing.Cheapest(shipments[i], routes));

        return results;
    }

    // Parallel.ForEach: the indexed overload gives the input position of each item.
    // The body is synchronous. An async lambda here would become async void.
    PricingResult[] RunParallelForEach()
    {
        var results = new PricingResult[shipments.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = degree };

        Parallel.ForEach(shipments, options,
            (shipment, _, index) => results[index] = Pricing.Cheapest(shipment, routes));

        return results;
    }

    // PLINQ: AsOrdered keeps input order, which can add cost. PLINQ may also choose to run
    // some queries sequentially. ToArray executes the query.
    PricingResult[] RunPlinq() =>
        shipments
            .AsParallel()
            .AsOrdered()
            .WithDegreeOfParallelism(degree)
            .Select(shipment => Pricing.Cheapest(shipment, routes))
            .ToArray();

    // Compares whole records (shipment, route and cost) at every position.
    void Validate(string name, PricingResult[] actual)
    {
        Require(actual.Length == reference.Length,
            $"{name}: expected {reference.Length} results, got {actual.Length}.");

        for (var i = 0; i < reference.Length; i++)
        {
            Require(actual[i] == reference[i],
                $"{name}: first mismatch at index {i}. Expected {reference[i]}, got {actual[i]?.ToString() ?? "null"}.");
        }
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

static double Median(double[] values) => values.Order().ElementAt(values.Length / 2); // Odd count.

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
