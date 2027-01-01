var app = WebApplication.CreateBuilder(args).Build();
var sync = new object();
int active = 0, started = 0, peak = 0;
void Start()
{
    lock (sync)
    {
        started++;
        peak = Math.Max(peak, ++active);
    }
}
void Finish() { lock (sync) active--; }
app.MapGet("/health", () => Results.Ok());
app.MapGet("/metrics", () =>
{
    lock (sync) return Results.Ok(new { startedCalls = started, activeCalls = active, peakActiveCalls = peak });
});
app.MapPost("/metrics/reset", IResult () =>
{
    lock (sync)
    {
        if (active != 0) return Results.Conflict();
        started = peak = 0;
        return Results.NoContent();
    }
});

app.MapGet("/carriers/{carrier}/track/{shipmentId}", async Task<IResult> (
    string carrier, string shipmentId, CancellationToken token) =>
{
    string? status = carrier switch { "A" => "InTransit", "B" => "Delivered", "C" => "Pending", _ => null };
    if (status is null) return Results.BadRequest();
    Start();
    try
    {
        await Task.Delay(shipmentId == "SHP-0012" ? 3000 : 500, token);
        if (shipmentId == "SHP-0011") return Results.StatusCode(503);
        return Results.Ok(new { shipmentId, carrier, status });
    }
    finally { Finish(); }
});
app.Run();
