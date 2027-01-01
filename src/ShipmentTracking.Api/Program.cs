var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("carrier", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["CarrierUrl"] ?? "http://localhost:5002/");
    client.Timeout = Timeout.InfiniteTimeSpan;
});
var app = builder.Build();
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
app.MapM02Endpoints();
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

app.MapPost("/tracking/sequential", async Task<IResult> (
    TrackingBatchRequest request, IHttpClientFactory factory, CancellationToken token) =>
{
    if (request.Shipments is not { Length: >= 1 and <= 12 } items) return Results.BadRequest();
    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var item in items)
        if (item is null || string.IsNullOrWhiteSpace(item.ShipmentId) ||
            !ids.Add(item.ShipmentId.Trim()) || item.Carrier is not ("A" or "B" or "C"))
            return Results.BadRequest();

    using var client = factory.CreateClient("carrier");
    var results = new TrackingResult[items.Length];
    for (int i = 0; i < items.Length; i++)
    {
        token.ThrowIfCancellationRequested();
        results[i] = await Track(items[i], client, token);
    }
    token.ThrowIfCancellationRequested();
    return Results.Ok(new TrackingBatchResponse(results));
});

async Task<TrackingResult> Track(ShipmentRequest item, HttpClient client, CancellationToken token)
{
    var id = item.ShipmentId.Trim();
    TrackingResult Fail(string error) => new(id,item.Carrier,null,error);
    using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
    Start();
    try
    {
        timer.CancelAfter(TimeSpan.FromSeconds(2));
        using var response = await client.GetAsync(
            $"carriers/{item.Carrier}/track/{Uri.EscapeDataString(id)}", timer.Token);
        if ((int)response.StatusCode == 503) return Fail("CarrierUnavailable");
        if (!response.IsSuccessStatusCode) return Fail("CarrierError");
        var data = await response.Content.ReadFromJsonAsync<CarrierResponse>(timer.Token);
        return data?.Status is null ? Fail("CarrierError") : new(id,item.Carrier,data.Status,null);
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested && timer.IsCancellationRequested)
    { return Fail("Timeout"); }
    catch (HttpRequestException) { return Fail("CarrierError"); }
    catch (System.Text.Json.JsonException) { return Fail("CarrierError"); }
    finally { Finish(); }
}
app.Run();

public sealed record ShipmentRequest(string ShipmentId, string Carrier);
public sealed record TrackingBatchRequest(ShipmentRequest[] Shipments);
public sealed record TrackingResult(string ShipmentId, string Carrier, string? Status, string? Error);
public sealed record TrackingBatchResponse(TrackingResult[] Results);
public sealed record CarrierResponse(string Status);
