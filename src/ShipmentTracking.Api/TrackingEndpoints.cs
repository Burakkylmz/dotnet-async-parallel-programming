using System.Text.Json;

// LAB01: sequential and concurrent batch tracking. Both use the same validation and carrier call.
public static class TrackingEndpoints
{
    // DI key of the application-wide SemaphoreSlim (registered in Program.cs).
    public const string SharedLimitKey = "shared-carrier-limit";

    private const int MaxPerBatch = 3;
    private static readonly TimeSpan CarrierTimeout = TimeSpan.FromSeconds(2);

    public static void MapTrackingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/tracking/sequential", TrackSequentialAsync);
        app.MapPost("/tracking/concurrent", TrackConcurrentAsync);
    }

    // ---------- Sequential baseline ----------

    private static async Task<IResult> TrackSequentialAsync(
        TrackingBatchRequest request, IHttpClientFactory factory, CarrierCallMetrics metrics, CancellationToken token)
    {
        if (!TryValidate(request, out var items)) return Results.BadRequest();

        using var client = factory.CreateClient("carrier");
        var results = new TrackingResult[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            results[i] = await TrackAsync(items[i], client, metrics, token);
        }
        token.ThrowIfCancellationRequested();
        return Results.Ok(new TrackingBatchResponse(results));
    }

    // ---------- Concurrent processing ----------

    // sharedLimit exists only to compare the two scopes in class.
    // In production, a client must not control resource protection.
    private static async Task<IResult> TrackConcurrentAsync(
        TrackingBatchRequest request,
        IHttpClientFactory factory,
        CarrierCallMetrics metrics,
        [FromKeyedServices(SharedLimitKey)] SemaphoreSlim applicationGate,
        CancellationToken token,
        bool sharedLimit = false)
    {
        if (!TryValidate(request, out var items)) return Results.BadRequest();

        using var client = factory.CreateClient("carrier"); // One client for the whole batch.
        var gate = sharedLimit ? applicationGate : null;
        var results = new TrackingResult[items.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxPerBatch, CancellationToken = token };

        await Parallel.ForEachAsync(Enumerable.Range(0, items.Length), options, async (index, loopToken) =>
        {
            if (gate is null)
            {
                results[index] = await TrackAsync(items[index], client, metrics, loopToken);
                return;
            }

            await gate.WaitAsync(loopToken); // Outside try: a cancelled wait has no permit to release.
            try
            {
                // The carrier timeout and the metrics start inside, after the queue wait.
                results[index] = await TrackAsync(items[index], client, metrics, loopToken);
            }
            finally
            {
                gate.Release();
            }
        });

        token.ThrowIfCancellationRequested();
        return Results.Ok(new TrackingBatchResponse(results)); // Each index has one writer: input order.
    }

    // ---------- Shared validation and carrier call ----------

    // The whole batch is checked before the first carrier call.
    private static bool TryValidate(TrackingBatchRequest request, out ShipmentRequest[] items)
    {
        items = request.Shipments ?? [];
        if (items.Length is < 1 or > 12) return false;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
            if (item is null || string.IsNullOrWhiteSpace(item.ShipmentId) ||
                !ids.Add(item.ShipmentId.Trim()) || item.Carrier is not ("A" or "B" or "C"))
                return false;

        return true;
    }

    // Expected carrier failures become results. Caller cancellation and unexpected exceptions propagate.
    private static async Task<TrackingResult> TrackAsync(
        ShipmentRequest item, HttpClient client, CarrierCallMetrics metrics, CancellationToken callerToken)
    {
        callerToken.ThrowIfCancellationRequested();
        var id = item.ShipmentId.Trim();
        TrackingResult Fail(string error) => new(id, item.Carrier, null, error);

        using var timeout = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken, timeout.Token);

        metrics.Start();
        try
        {
            timeout.CancelAfter(CarrierTimeout);
            using var response = await client.GetAsync(
                $"carriers/{item.Carrier}/track/{Uri.EscapeDataString(id)}", linked.Token);
            if ((int)response.StatusCode == 503) return Fail("CarrierUnavailable");
            if (!response.IsSuccessStatusCode) return Fail("CarrierError");

            var data = await response.Content.ReadFromJsonAsync<CarrierResponse>(linked.Token);
            return data?.Status is null ? Fail("CarrierError") : new(id, item.Carrier, data.Status, null);
        }
        // Timeout only if our source fired and the caller did not cancel.
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            return Fail("Timeout");
        }
        catch (HttpRequestException) { return Fail("CarrierError"); }
        catch (JsonException) { return Fail("CarrierError"); }
        finally { metrics.Finish(); }
    }
}
