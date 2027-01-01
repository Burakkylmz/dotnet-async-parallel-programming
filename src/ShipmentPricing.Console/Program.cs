using ShipmentPricing.Core;
using System.Diagnostics;

// No argument: the sequential baseline. "--lab": the LAB02 experiments (see Lab.cs).
if (args is ["--lab"]) return Lab.Run();
if (args.Length > 0)
{
    Console.Error.WriteLine($"Unsupported arguments: {string.Join(' ', args)}. Use no argument or --lab.");
    return 2;
}

var (items,routes) = Pricing.Data();
Route[] sample = [routes[1],routes[0]];
var check = Pricing.Sequential(items[..3], sample);
PricingResult[] expected = [new(1,1,10),new(2,2,30),new(3,1,20)];
if (!check.SequenceEqual(expected)) throw new Exception("Pricing example failed");
var timer = Stopwatch.StartNew();
var results = Pricing.Sequential(items,routes);
timer.Stop();
var winners = results.Select(x => x.RouteId).Distinct().Count();
if (winners < 2 || !results.Select(x => x.ShipmentId).SequenceEqual(Enumerable.Range(1,10000)))
    throw new Exception("Invalid dataset or results");
Console.WriteLine($"{results.Length} shipments, {winners} winning routes, {timer.ElapsedMilliseconds} ms");
return 0;
