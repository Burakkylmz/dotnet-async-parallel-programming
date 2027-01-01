using System.Net;
using System.Text.Json;

// M02 teaching endpoints: the same carrier call, first blocking and then non-blocking.
// They do not update this API's /metrics counters, which describe batch tracking only.
public static class M02Endpoints
{
    private const string Carrier = "A";

    public static void MapM02Endpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/demo/m02/blocking/{shipmentId}", GetBlocking);
        app.MapGet("/demo/m02/async/{shipmentId}", GetAsync);
    }

    // ANTI-PATTERN: do not copy. Shown for teaching only.
    private static IResult GetBlocking(string shipmentId, IHttpClientFactory factory, CancellationToken token)
    {
        using var client = factory.CreateClient("carrier");
        using var timeout = CreateTimeout(token);
        try
        {
            // .Result holds this ThreadPool thread until the HTTP call ends.
            // Under load, many held threads can starve the ThreadPool.
            var result = FetchAsync(client, shipmentId, timeout.Token).Result;
            return Results.Ok(result);
        }
        // .Result wraps the exception in an AggregateException, so we must look inside it.
        catch (AggregateException ex) when (ex.InnerException is { } inner
            && MapFailure(inner, shipmentId, token, timeout.Token) is { } failure)
        {
            return failure;
        }
        // The client left: report cancellation, as await does, and not an AggregateException.
        catch (AggregateException ex) when (ex.InnerException is OperationCanceledException
            && token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
    }

    private static async Task<IResult> GetAsync(string shipmentId, IHttpClientFactory factory, CancellationToken token)
    {
        using var client = factory.CreateClient("carrier");
        using var timeout = CreateTimeout(token);
        try
        {
            // await releases this thread while the HTTP call is pending.
            var result = await FetchAsync(client, shipmentId, timeout.Token);
            return Results.Ok(result);
        }
        // await throws the original exception. Client cancellation is not mapped, so it propagates.
        catch (Exception ex) when (MapFailure(ex, shipmentId, token, timeout.Token) is { } failure)
        {
            return failure;
        }
    }

    // Cancels when the client leaves or after two seconds, whichever happens first.
    private static CancellationTokenSource CreateTimeout(CancellationToken requestToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(requestToken);
        source.CancelAfter(TimeSpan.FromSeconds(2));
        return source;
    }

    // Shared by both endpoints: same method, URL, token and response contract.
    private static async Task<TrackingResult> FetchAsync(HttpClient client, string shipmentId, CancellationToken token)
    {
        using var response = await client.GetAsync(
            $"carriers/{Carrier}/track/{Uri.EscapeDataString(shipmentId)}", token);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<CarrierResponse>(token);
        return data?.Status is { } status
            ? new TrackingResult(shipmentId, Carrier, status, null)
            : throw new JsonException("The carrier response has no status.");
    }

    // Returns null for client cancellation and unexpected exceptions, so they are not hidden.
    private static IResult? MapFailure(
        Exception exception, string shipmentId, CancellationToken requestToken, CancellationToken timeoutToken)
    {
        if (requestToken.IsCancellationRequested) return null;

        (string Error, int StatusCode)? failure = exception switch
        {
            OperationCanceledException when timeoutToken.IsCancellationRequested
                => ("Timeout", StatusCodes.Status504GatewayTimeout),
            HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable }
                => ("CarrierUnavailable", StatusCodes.Status503ServiceUnavailable),
            HttpRequestException or JsonException
                => ("CarrierError", StatusCodes.Status502BadGateway),
            _ => null
        };

        return failure is { } f
            ? Results.Json(new TrackingResult(shipmentId, Carrier, null, f.Error), statusCode: f.StatusCode)
            : null;
    }
}
