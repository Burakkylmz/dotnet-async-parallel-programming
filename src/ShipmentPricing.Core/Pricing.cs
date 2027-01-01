namespace ShipmentPricing.Core;

public record Shipment(int Id, decimal Weight, int Distance);
public record Route(int Id, decimal FixedFee, decimal CostPerKm, decimal CostPerKgKm);
public record PricingResult(int ShipmentId, int RouteId, decimal TotalCost);

public static class Pricing
{
    public static (Shipment[], Route[]) Data()
    {
        var random = new Random(42);
        Shipment[] shipments = [new(1,50,5), new(2,50,20), new(3,50,10),
            .. Enumerable.Range(4,9997).Select(i => new Shipment(i,random.Next(1,501),random.Next(1,1001)))];
        Route[] routes = [new(1,0,1,.02m), new(2,10,.5m,.01m),
            .. Enumerable.Range(3,1998).Select(i => new Route(i,random.Next(50,501),
                random.Next(20,151)/100m,random.Next(1,41)/1000m))];
        return (shipments,routes);
    }

    public static PricingResult Cheapest(Shipment item, Route[] routes)
    {
        ArgumentOutOfRangeException.ThrowIfZero(routes.Length);
        decimal best = decimal.MaxValue;
        int id = int.MaxValue;
        foreach (var route in routes)
        {
            decimal cost = route.FixedFee + item.Distance * (route.CostPerKm + item.Weight * route.CostPerKgKm);
            if (cost < best || (cost == best && route.Id < id))
                (best,id) = (cost,route.Id);
        }
        return new(item.Id,id,best);
    }

    public static PricingResult[] Sequential(Shipment[] items, Route[] routes) =>
        items.Select(item => Cheapest(item,routes)).ToArray();
}
