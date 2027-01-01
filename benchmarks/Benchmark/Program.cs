using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using ShipmentPricing.Core;

// Check the business results first. Never accept timings for wrong results.
new PricingBenchmark().Verify();

// Extra arguments go to BenchmarkDotNet, for example: -- --job short
var summary = BenchmarkRunner.Run<PricingBenchmark>(args: args);
return summary.HasCriticalValidationErrors || summary.Reports.Any(report => !report.Success) ? 1 : 0;

[MemoryDiagnoser]
public class PricingBenchmark
{
    // Created once for each benchmark instance, outside the measured methods.
    private readonly (Shipment[] Items, Route[] Routes) data = Pricing.Data();
    private readonly ParallelOptions options = new()
    {
        MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount)
    };

    [Benchmark(Baseline = true)]
    public PricingResult[] Sequential() => Pricing.Sequential(data.Items,data.Routes);

    // Local to this benchmark. Each index has one writer, so input order is kept without a lock.
    [Benchmark]
    public PricingResult[] ParallelFor()
    {
        var (items,routes) = data;
        var results = new PricingResult[items.Length];
        Parallel.For(0, items.Length, options, i => results[i] = Pricing.Cheapest(items[i],routes));
        return results;
    }

    // Not a benchmark. Compares shipment ID, route ID, total cost and input order.
    public void Verify()
    {
        var sequential = Sequential();
        var parallel = ParallelFor();

        if (!sequential.Select(r => r.ShipmentId).SequenceEqual(data.Items.Select(s => s.Id)))
            throw new InvalidOperationException("Sequential results do not follow the input.");
        if (!parallel.SequenceEqual(sequential))
            throw new InvalidOperationException("Parallel.For results differ from the sequential results.");

        Console.WriteLine($"Verified {parallel.Length} results against {data.Routes.Length} routes. " +
            $"Logical processors: {Environment.ProcessorCount}, degree of parallelism: {options.MaxDegreeOfParallelism}.");
    }
}
