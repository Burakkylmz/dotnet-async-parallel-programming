var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("carrier", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["CarrierUrl"] ?? "http://localhost:5002/");
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddSingleton<CarrierCallMetrics>();
// One permit pool for the whole application. The container creates it once and disposes it at shutdown.
builder.Services.AddKeyedSingleton(TrackingEndpoints.SharedLimitKey, (_, _) => new SemaphoreSlim(3, 3));
var app = builder.Build();

app.MapGet("/health", () => Results.Ok());
app.MapGet("/metrics", (CarrierCallMetrics metrics) => Results.Ok(metrics.Read()));
app.MapPost("/metrics/reset", (CarrierCallMetrics metrics) =>
    metrics.TryReset() ? Results.NoContent() : Results.Conflict());
app.MapM02Endpoints();
app.MapTrackingEndpoints();
app.Run();

public sealed record ShipmentRequest(string ShipmentId, string Carrier);
public sealed record TrackingBatchRequest(ShipmentRequest[] Shipments);
public sealed record TrackingResult(string ShipmentId, string Carrier, string? Status, string? Error);
public sealed record TrackingBatchResponse(TrackingResult[] Results);
public sealed record CarrierResponse(string Status);
