using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using ShipmentPricing.Core;

BenchmarkRunner.Run<PricingBenchmark>();

[MemoryDiagnoser]
public class PricingBenchmark
{
    private readonly (Shipment[] Items, Route[] Routes) data = Pricing.Data();

    [Benchmark(Baseline = true)]
    public PricingResult[] Sequential() => Pricing.Sequential(data.Items,data.Routes);
}
