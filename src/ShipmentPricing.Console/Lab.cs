using ShipmentPricing.Core;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

// LAB02 experiments. Classroom Stopwatch measurements, not a benchmark.
static class Lab
{
    const int WarmUpPasses = 3;
    const int Samples = 3;       // Measured samples for large workloads.
    const int SmallSamples = 31; // Small workloads are cheap and noisy, so take more samples.

    public static int Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var total = Stopwatch.StartNew();
        try
        {
            RunExperiments();
            Console.WriteLine();
            Console.WriteLine($"PASS: all correctness checks passed. Lab run time: {total.Elapsed.TotalSeconds:F1} s.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    static void RunExperiments()
    {
        var (items, routes) = Pricing.Data(); // All input is ready before any measurement.
        var processors = Environment.ProcessorCount;
        var degree = Math.Min(4, processors);

        Console.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"Logical processors available to this process: {processors}");
        Console.WriteLine($"Shipments: {items.Length}, routes: {routes.Length}, " +
            $"route evaluations: {(long)items.Length * routes.Length:N0}");
        Console.WriteLine($"Comparison DOP: {degree}");
        Console.WriteLine($"Measurement: {WarmUpPasses} warm-up passes, median of {Samples} samples " +
            $"({SmallSamples} for 10 and 100 shipments), rotating order");

        // ---------- Correctness first ----------
        var reference = Pricing.Sequential(items, routes);
        Checks.ParallelCorrectness(items, routes, reference, degree);
        Checks.BusinessRules(items, routes, reference, degree);
        Checks.EdgeCases(items, routes, degree);
        var completed = CountCompleted(items, routes, reference, degree);

        Console.WriteLine();
        Console.WriteLine("Correctness");
        Console.WriteLine($"  T08 parallel pricing: PASS ({reference.Length} results, input order, route and cost)");
        Console.WriteLine($"  T12 business rules: PASS ({reference.Select(r => r.RouteId).Distinct().Count()} distinct winning routes)");
        Console.WriteLine("  Edge cases: PASS (empty, one shipment, DOP 1, invalid DOP, empty routes)");
        Console.WriteLine($"  Interlocked completion counter: {completed} of {items.Length}, PASS");

        // ---------- Experiment 01: strategies ----------
        string[] names = ["Sequential", "Parallel.For", "Parallel.ForEach", "Ordered PLINQ"];
        var medians = Measure(Samples, reference,
            () => Pricing.Sequential(items, routes),
            () => ParallelPricing.WithParallelFor(items, routes, degree),
            () => ParallelPricing.WithParallelForEach(items, routes, degree),
            () => ParallelPricing.WithPlinq(items, routes, degree));
        var sequential = medians[0];
        var parallelFor = medians[1];

        Console.WriteLine();
        Console.WriteLine($"Experiment 01: strategies ({items.Length} shipments)");
        Console.WriteLine("Implementation   | DOP | Median ms | Speedup | Shipments/s | Correctness");
        Console.WriteLine("-----------------|-----|-----------|---------|-------------|------------");
        for (var i = 0; i < names.Length; i++)
        {
            Console.WriteLine($"{names[i],-16} | {(i == 0 ? "-" : degree.ToString()),3} | {medians[i],9:F1} | " +
                $"{$"{sequential / medians[i]:F2}x",7} | {items.Length / medians[i] * 1000,11:N0} | PASS");
        }

        // ---------- Experiment 02: degree of parallelism ----------
        const int Cap = 64; // Avoid excessive work on very large machines.
        int[] degrees = new[] { 1, 2, 4, 8, Math.Min(processors, Cap), Math.Min(2 * processors, Cap) }
            .Distinct().Order().ToArray();

        // The comparison DOP was already measured with the same workload in experiment 01.
        int[] toMeasure = degrees.Where(d => d != degree).ToArray();
        var measured = Measure(Samples, reference, toMeasure
            .Select(d => (Func<PricingResult[]>)(() => ParallelPricing.WithParallelFor(items, routes, d)))
            .ToArray());
        var byDegree = toMeasure.Zip(measured).ToDictionary(pair => pair.First, pair => pair.Second);
        byDegree[degree] = parallelFor;

        Console.WriteLine();
        Console.WriteLine($"Experiment 02: Parallel.For by degree of parallelism (sequential median {sequential:F1} ms)");
        Console.WriteLine("DOP | Median ms | Speedup | Normalized efficiency | Shipments/s | Correctness | Note");
        Console.WriteLine("----|-----------|---------|-----------------------|-------------|-------------|-----");
        foreach (var d in degrees)
        {
            var speedup = sequential / byDegree[d];
            Console.WriteLine($"{d,3} | {byDegree[d],9:F1} | {$"{speedup:F2}x",7} | {speedup / d * 100,20:F0}% | " +
                $"{items.Length / byDegree[d] * 1000,11:N0} | {"PASS",-11} | {(d > processors ? "oversubscription" : "")}");
        }

        Console.WriteLine("Normalized efficiency = speedup / configured DOP. It is not CPU utilization.");
        var best = degrees.MinBy(d => byDegree[d]);
        Console.WriteLine($"Fastest TESTED DOP in this run: {best}. This is not a globally optimal value.");
        for (var i = 1; i < degrees.Length; i++)
        {
            var gain = byDegree[degrees[i - 1]] / byDegree[degrees[i]];
            if (gain >= 1.10) continue; // Only a reading aid, not a pass or fail rule.
            Console.WriteLine($"  DOP {degrees[i - 1]} -> {degrees[i]}: " +
                (gain < 0.95 ? "slower in this run." : "little or no benefit (less than 10%)."));
        }

        // ---------- Experiment 03: workload size ----------
        Console.WriteLine();
        Console.WriteLine($"Experiment 03: workload size (Parallel.For, DOP {degree})");
        Console.WriteLine("Shipments | Route evaluations | Sequential ms | Parallel ms | Speedup | Correctness");
        Console.WriteLine("----------|-------------------|---------------|-------------|---------|------------");
        int? firstFaster = null;
        var fasterCount = 0;
        int[] sizes = [10, 100, 1_000, 10_000];
        foreach (var size in sizes)
        {
            double sequentialTime, parallelTime;
            if (size == items.Length)
            {
                (sequentialTime, parallelTime) = (sequential, parallelFor); // Same workload as experiment 01.
            }
            else
            {
                Shipment[] subset = items[..size]; // Prepared outside the measured time.
                var times = Measure(size <= 100 ? SmallSamples : Samples, Pricing.Sequential(subset, routes),
                    () => Pricing.Sequential(subset, routes),
                    () => ParallelPricing.WithParallelFor(subset, routes, degree));
                (sequentialTime, parallelTime) = (times[0], times[1]);
            }

            if (parallelTime < sequentialTime)
            {
                firstFaster ??= size;
                fasterCount++;
            }

            Console.WriteLine($"{size,9} | {(long)size * routes.Length,17:N0} | {sequentialTime,13:F3} | " +
                $"{parallelTime,11:F3} | {$"{sequentialTime / parallelTime:F2}x",7} | PASS");
        }

        Console.WriteLine(fasterCount == sizes.Length ? "Parallel.For was faster at every tested size."
            : fasterCount == 0 ? "Sequential was faster at every tested size."
            : $"Smallest tested size where Parallel.For was faster: {firstFaster}. Four sizes do not give an exact crossover.");
    }

    // A separate exercise, not timed. Two different problems:
    // - each iteration owns results[i], so the array needs no synchronization;
    // - all iterations share one counter, so the increment must be atomic.
    static int CountCompleted(Shipment[] items, Route[] routes, PricingResult[] reference, int degree)
    {
        var results = new PricingResult[items.Length];
        var completedShipments = 0;

        Parallel.For(0, items.Length, new ParallelOptions { MaxDegreeOfParallelism = degree }, i =>
        {
            results[i] = Pricing.Cheapest(items[i], routes);
            Interlocked.Increment(ref completedShipments);
        });

        Checks.Match("Completion counter exercise", reference, results);
        Checks.Require(completedShipments == items.Length,
            $"Completed count is {completedShipments}, expected {items.Length}.");
        return completedShipments;
    }

    // Warm-up, then rotating measured rounds. Every result is checked outside the timed part.
    static double[] Measure(int samples, PricingResult[] reference, params Func<PricingResult[]>[] runs)
    {
        for (var pass = 0; pass < WarmUpPasses; pass++)
        {
            foreach (var run in runs) Checks.Match("Warm-up", reference, run());
        }

        var times = runs.Select(_ => new double[samples]).ToArray();
        for (var round = 0; round < samples; round++)
        {
            for (var step = 0; step < runs.Length; step++)
            {
                var i = (round + step) % runs.Length;
                var stopwatch = Stopwatch.StartNew();
                var results = runs[i]();
                stopwatch.Stop();

                times[i][round] = stopwatch.Elapsed.TotalMilliseconds;
                Checks.Match("Measured run", reference, results);
            }
        }

        return times.Select(t => t.Order().ElementAt(t.Length / 2)).ToArray(); // Odd sample counts.
    }
}
