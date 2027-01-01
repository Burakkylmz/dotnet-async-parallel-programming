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
    private readonly int degree = Math.Min(4, Environment.ProcessorCount);

    [Benchmark(Baseline = true)]
    public PricingResult[] Sequential() => Pricing.Sequential(data.Items,data.Routes);

    // The same Core methods that the console lab uses.
    [Benchmark]
    public PricingResult[] ParallelFor() => ParallelPricing.WithParallelFor(data.Items,data.Routes,degree);

    [Benchmark]
    public PricingResult[] ParallelForEach() => ParallelPricing.WithParallelForEach(data.Items,data.Routes,degree);

    [Benchmark]
    public PricingResult[] OrderedPlinq() => ParallelPricing.WithPlinq(data.Items,data.Routes,degree);

    // Not a benchmark. Compares shipment ID, route ID, total cost and input order.
    public void Verify()
    {
        var sequential = Sequential();
        if (!sequential.Select(r => r.ShipmentId).SequenceEqual(data.Items.Select(s => s.Id)))
            throw new InvalidOperationException("Sequential results do not follow the input.");

        foreach (var (name,results) in new[] { ("ParallelFor",ParallelFor()),
            ("ParallelForEach",ParallelForEach()), ("OrderedPlinq",OrderedPlinq()) })
        {
            if (!results.SequenceEqual(sequential))
                throw new InvalidOperationException($"{name} results differ from the sequential results.");
        }

        Console.WriteLine($"Verified {sequential.Length} results against {data.Routes.Length} routes. " +
            $"Logical processors: {Environment.ProcessorCount}, degree of parallelism: {degree}.");
    }
}
