using ShipmentPricing.Core;

// Correctness checks for LAB02. None of them is inside a measured time.
static class Checks
{
    static readonly (string Name, Func<Shipment[], Route[], int, PricingResult[]> Run)[] Parallel =
    [
        ("Parallel.For", ParallelPricing.WithParallelFor),
        ("Parallel.ForEach", ParallelPricing.WithParallelForEach),
        ("Ordered PLINQ", ParallelPricing.WithPlinq)
    ];

    // Compares whole records (shipment, route, cost) at every position and reports the first difference.
    public static void Match(string name, PricingResult[] reference, PricingResult[] actual)
    {
        Require(actual.Length == reference.Length,
            $"{name}: expected {reference.Length} results, got {actual.Length}.");

        for (var i = 0; i < reference.Length; i++)
        {
            Require(actual[i] == reference[i],
                $"{name}: first mismatch at index {i}. Expected {reference[i]}, got {actual[i]?.ToString() ?? "null"}.");
        }
    }

    // T08: every parallel implementation against the complete sequential result.
    public static void ParallelCorrectness(Shipment[] items, Route[] routes, PricingResult[] reference, int degree)
    {
        var inputIds = items.Select(item => item.Id).ToArray();
        Require(reference.Select(r => r.ShipmentId).SequenceEqual(inputIds), "The reference does not follow the input.");
        Require(inputIds.Distinct().Count() == inputIds.Length, "The input contains duplicate shipment IDs.");

        foreach (var (name, run) in Parallel)
        {
            Match(name, reference, run(items, routes, degree));
        }
    }

    // T12: fixed examples with their own two routes, in both route orders.
    public static void BusinessRules(Shipment[] items, Route[] routes, PricingResult[] reference, int degree)
    {
        Shipment[] examples = items[..3]; // 50 kg with 5 km, 20 km and 10 km.
        Route[] twoRoutes = [routes[0], routes[1]];
        Route[] reversed = [routes[1], routes[0]];
        PricingResult[] expected = [new(1, 1, 10), new(2, 2, 30), new(3, 1, 20)]; // The third is a tie.

        foreach (var sample in new[] { twoRoutes, reversed })
        {
            Match("Sequential example", expected, Pricing.Sequential(examples, sample));
            foreach (var (name, run) in Parallel)
            {
                Match($"{name} example", expected, run(examples, sample, degree));
            }
        }

        Require(reference.Select(r => r.RouteId).Distinct().Count() >= 2, "Only one route wins in the full dataset.");
    }

    public static void EdgeCases(Shipment[] items, Route[] routes, int degree)
    {
        Shipment[] one = items[..1];
        var expectedOne = Pricing.Sequential(one, routes);

        foreach (var (name, run) in Parallel)
        {
            Require(run([], routes, degree).Length == 0, $"{name}: empty input should give no results.");
            Match($"{name} one shipment", expectedOne, run(one, routes, degree));
            Match($"{name} DOP 1", expectedOne, run(one, routes, 1));
            ExpectOutOfRange($"{name} DOP 0", () => run(one, routes, 0));
            ExpectOutOfRange($"{name} DOP -1", () => run(one, routes, -1));
            ExpectOutOfRange($"{name} empty routes", () => run(one, [], degree));
        }

        ExpectOutOfRange("PLINQ DOP 513", () => ParallelPricing.WithPlinq(one, routes, ParallelPricing.MaxPlinqDegree + 1));
        ExpectOutOfRange("Sequential empty routes", () => Pricing.Sequential(one, []));
    }

    public static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void ExpectOutOfRange(string name, Action action)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException($"{name}: expected ArgumentOutOfRangeException.");
    }
}
