namespace ShipmentPricing.Core;

// Parallel versions of Pricing.Sequential. They use the same business rule: Pricing.Cheapest.
// The inputs are only read. Results are always in input order.
public static class ParallelPricing
{
    public const int MaxPlinqDegree = 512; // Upper limit of WithDegreeOfParallelism.

    // Each index is processed once, so each result slot has one writer. No lock is needed.
    public static PricingResult[] WithParallelFor(Shipment[] items, Route[] routes, int degree)
    {
        Check(items, routes, degree);
        var results = new PricingResult[items.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = degree };

        Parallel.For(0, items.Length, options, i => results[i] = Pricing.Cheapest(items[i], routes));

        return results;
    }

    // The indexed overload gives the input position of each item. The body must stay synchronous.
    public static PricingResult[] WithParallelForEach(Shipment[] items, Route[] routes, int degree)
    {
        Check(items, routes, degree);
        var results = new PricingResult[items.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = degree };

        Parallel.ForEach(items, options, (item, _, index) => results[index] = Pricing.Cheapest(item, routes));

        return results;
    }

    // AsOrdered keeps input order. ToArray executes the query before the method returns.
    public static PricingResult[] WithPlinq(Shipment[] items, Route[] routes, int degree)
    {
        Check(items, routes, degree);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(degree, MaxPlinqDegree);

        return items
            .AsParallel()
            .AsOrdered()
            .WithDegreeOfParallelism(degree)
            .Select(item => Pricing.Cheapest(item, routes))
            .ToArray();
    }

    // Fails before any work starts, with the same exception type as the sequential rule.
    private static void Check(Shipment[] items, Route[] routes, int degree)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(degree);
        if (items.Length > 0) ArgumentOutOfRangeException.ThrowIfZero(routes.Length);
    }
}
