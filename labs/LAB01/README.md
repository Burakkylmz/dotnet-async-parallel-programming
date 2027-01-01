# LAB01 — Concurrent Shipment Tracking API

All participants use the same scope. The code is ready. Read it, run it and explain the measurements.

## Learning objectives

After this lab, you can:

- Compare sequential and bounded concurrent processing of the same batch.
- Explain per-batch and process-wide concurrency limits.
- Keep input order when work completes in a different order.
- Separate partial failures, carrier timeouts and client cancellation.
- Defend a design decision with measurements.

## Schedule (35 minutes)

| Time | Minutes | Topic | Led by |
|---|---:|---|---|
| 0–3 | 3 | Business requirements | Instructor |
| 3–10 | 7 | Implementation walkthrough: sequential, concurrent, shared limit, cancellation and partial failures | Instructor |
| 10–15 | 5 | Exercise Part 1 — Predict | Participants |
| 15–21 | 6 | Exercise Part 2 — Observe | Participants |
| 21–27 | 6 | Exercise Part 3 — Explain | Participants |
| 27–30 | 3 | Validation review: answers, then T05 and T13 | Instructor |
| 30–35 | 5 | L5 engineering discussion | All |

**Instructor tip** — Before the lab, build the solution and start both APIs. At minute 27, run the script with `-Full` to show T05 and T13. It takes about 1 minute, so talk through the answers while it runs.

## Participant exercise

Everyone does the same exercise. There is no live coding. Use the existing application and [validation script](Validate-Lab01.ps1). Start both APIs first, as described in [Run the lab](#run-the-lab).

### Part 1 — Predict (5 minutes)

Do not run the script yet. Write your predictions in the table.

| Question | Prediction | Observation |
|---|---|---|
| Peak active calls: sequential batch | | |
| Peak active calls: one concurrent batch | | |
| Peak active calls: two independent batches | | |
| Peak active calls: two shared batches | | |
| Effect of moving the slow shipment `SHP-0012` first | | |

### Part 2 — Observe (6 minutes)

Run classroom mode:

```powershell
./labs/LAB01/Validate-Lab01.ps1
```

Complete the Observation column. Then compare these items:

- Execution time and throughput of each scenario
- Peak active calls
- Successful, failed and timeout results (see T01, T03 and T04)
- Input order and response order (see T02 and ORDER)

### Part 3 — Explain (6 minutes)

Use your measurements to explain:

1. Why is the speedup not always 3x?
2. Why can independent batches reach six active calls?
3. Why does a shared semaphore increase waiting time?
4. Why does a carrier timeout allow the batch to continue?
5. Why does caller cancellation stop the batch? Use the code, because classroom mode does not run a cancellation test.

### Instructor answer key for the exercise

**Predictions** — Peaks are 1, 3, 6 and 3. With the slow shipment first, the concurrent batch is about 1 second faster (about 2.5 s, not 3.5 s). The results for each shipment do not change.

1. The calls have different durations. Some slots are idle while the slow call finishes. Moving the slow call changes the speedup.
2. Each batch has its own limit of three, and the limits add up.
3. The same 24 calls now share three permits instead of using up to six slots. Some calls must wait.
4. The timeout becomes the result of one item. Other items are independent.
5. Nobody needs the results. The request token stops the loop, waiting items and active HTTP calls.

## Business requirements

- Track 1–12 shipments across carriers A, B and C in one request.
- Return one result for each shipment, in the order of the request.
- Keep successful results when a carrier fails or is too slow.
- Stop the work when the client leaves.
- Protect the carriers from too many calls at the same time.

## Prerequisites

- [Day 1 modules M01–M05](../day-01.md)
- .NET 10 SDK and Windows PowerShell 5.1
- Free ports 5001 and 5002

## Solution architecture

```mermaid
flowchart LR
    C[Client or validation script] -->|POST batch| API["ShipmentTracking.Api :5001"]
    API --> V[Validate the whole batch]
    V --> L["Loop: at most 3 per batch"]
    L -->|sharedLimit=true| G["Shared SemaphoreSlim(3, 3)"]
    L -->|sharedLimit=false| H
    G --> H["Carrier call: 2 s timeout, metrics"]
    H --> M["CarrierMock.Api :5002"]
```

| File | Content |
|---|---|
| [TrackingEndpoints.cs](../../src/ShipmentTracking.Api/TrackingEndpoints.cs) | Both batch endpoints, validation and the carrier call |
| [Program.cs](../../src/ShipmentTracking.Api/Program.cs) | Registration, metrics endpoints and models |
| [CarrierCallMetrics.cs](../../src/ShipmentTracking.Api/CarrierCallMetrics.cs) | Thread-safe call counters |
| [CarrierMock.Api](../../src/CarrierMock.Api/Program.cs) | Simulated carriers |
| [Validate-Lab01.ps1](Validate-Lab01.ps1) | Validation and measurement |

## Walkthrough

### Sequential baseline

`TrackSequentialAsync` awaits each call before it starts the next one. Only one carrier call is active.

### Concurrent processing

`TrackConcurrentAsync` uses `Parallel.ForEachAsync`:

| Setting | Value | Reason |
|---|---|---|
| `MaxDegreeOfParallelism` | 3 | At most three loop bodies for each batch |
| `ParallelOptions.CancellationToken` | Request token | Client cancellation stops the loop |
| Token in the body | `loopToken` | Also cancels when another iteration fails unexpectedly |
| Source | Shipment indexes | Each iteration owns one index |

The results go into a preallocated `TrackingResult[]`. Each index has one writer, so no lock or concurrent collection is needed. The order of the array is the order of the request.

Each batch uses one `HttpClient` from `IHttpClientFactory` for all its calls.

### Shared semaphore

The `SemaphoreSlim(3, 3)` is registered once as a keyed singleton. The DI container creates it and disposes it when the application stops. A handler must not create or dispose it.

With `sharedLimit=true`, each iteration waits for a permit, then calls the carrier, then releases the permit in `finally`. The permit covers the request and the response reading.

The shared limit covers **only** shared-mode batches. The sequential endpoint, the M02 endpoints and `sharedLimit=false` requests do not use it.

> The `sharedLimit` parameter exists only for class comparison. In production, a client must not control resource protection.

### Cancellation and timeouts

```mermaid
sequenceDiagram
    participant C as Client
    participant A as Tracking API
    participant G as Shared semaphore
    participant M as Carrier mock
    C->>A: POST /tracking/concurrent?sharedLimit=true
    A->>G: WaitAsync(loopToken)
    G-->>A: Permit
    Note over A: The 2 s carrier timeout starts now
    A->>M: GET with linked token
    C--xA: Client disconnects
    A--xM: Request aborted
    A->>G: Release in finally
    Note over A: Waiting items are cancelled and get no permit
```

| Event | Result |
|---|---|
| Client cancels | The whole batch stops. No response is sent. |
| Only the carrier timeout fires | `Timeout` for that item |
| Both fire | Client cancellation has priority |

- The timeout measures the carrier operation. Queue time is not part of it.
- The API metrics count a call after the permit wait and stop before the release.
- The mock can still report an active call for a short time after the API cancels it.

### Partial failure policy

| Carrier outcome | `status` | `error` |
|---|---|---|
| HTTP 200 | Carrier status | `null` |
| HTTP 503 | `null` | `CarrierUnavailable` |
| Other HTTP error, transport error or invalid JSON | `null` | `CarrierError` |
| No answer within two seconds | `null` | `Timeout` |

A completed batch returns HTTP 200, also when some items failed. Unexpected exceptions are not caught.

Both batch endpoints reject an invalid batch with HTTP 400 before any carrier call.

## Run the lab

Run all commands from the repository root.

```powershell
dotnet build -c Release -m:1
```

Window 1:

```powershell
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2:

```powershell
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
```

Window 3 — classroom mode (about 30 seconds):

```powershell
./labs/LAB01/Validate-Lab01.ps1
$LASTEXITCODE
```

Full mode (about 1 minute):

```powershell
./labs/LAB01/Validate-Lab01.ps1 -Full
```

| Mode | Runs | Cancellation tests |
|---|---|---|
| Classroom (no switch) | T01–T04, T06, T07, ORDER | **None** |
| Full (`-Full`) | All of the above, plus T05, T09, T10, T11, T13 | T05 and T13 |

Use `-Full` when you demonstrate T05 (client cancellation) or T13 (cancellation while waiting). T13 has a coverage limit: see [Test coverage](#test-coverage).

No other client may use the APIs during a run.

### One request by hand

```powershell
$body = '{"shipments":[{"shipmentId":"SHP-0001","carrier":"A"},{"shipmentId":"SHP-0011","carrier":"B"}]}'
Invoke-RestMethod http://localhost:5001/tracking/concurrent -Method Post -ContentType application/json -Body $body | ConvertTo-Json -Depth 4
Invoke-RestMethod http://localhost:5001/metrics
```

Response:

```json
{
  "results": [
    { "shipmentId": "SHP-0001", "carrier": "A", "status": "InTransit", "error": null },
    { "shipmentId": "SHP-0011", "carrier": "B", "status": null, "error": "CarrierUnavailable" }
  ]
}
```

Add `?sharedLimit=true` to the URL to use the shared semaphore.

## Expected results

The standard batch is `SHP-0001` to `SHP-0012`. It gives 10 successes, `CarrierUnavailable` for `SHP-0011` and `Timeout` for `SHP-0012`.

| Scenario | Calls | API peak | Ideal time |
|---|---:|---:|---|
| Sequential | 12 | 1 | 7.5 s |
| Concurrent, slow shipment last | 12 | 3 | 3.5 s |
| Concurrent, slow shipment first | 12 | 3 | 2.5 s |
| Two batches, own limits | 24 | 6 | 3.5 s |
| Two batches, shared limit | 24 | 3 | 5–6 s |
| Four batches, shared limit | 48 | 3 | About 10–11 s |

Times are not pass conditions. The script checks results, order, call counts and peaks.

### Sample measurements

These values come from three runs on one Windows computer. They are **specific to that environment**.

| Scenario | Elapsed ms | Calls/s | Speedup | API peak |
|---|---|---|---|---:|
| Sequential | 7,567–7,644 | 1.57–1.59 | 1.00x | 1 |
| Concurrent, slow last | 3,538–3,545 | 3.39 | 2.14–2.16x | 3 |
| Concurrent, slow first | 2,547–2,564 | 4.68–4.71 | 2.97–2.99x | 3 |
| Two batches, own limits | 3,524–3,553 | 6.75–6.81 | - | 6 |
| Two batches, shared limit | 5,563–6,104 | 3.93–4.31 | - | 3 |
| Four batches, shared limit (one full run) | 11,145 | 4.31 | - | 3 |

**Speedup** = sequential elapsed time / concurrent elapsed time. It is shown only for one batch of the same 12 shipments. Rows with two or four batches have a different workload and more clients, so this ratio would not compare like with like. Use their elapsed time, throughput and peak instead.

### Test coverage

| Test | What it checks | Mode |
|---|---|---|
| T01 | Sequential results, peak 1 | Classroom |
| T02 | Concurrent results equal to sequential, peak 3 | Classroom |
| T03 | Carrier failure does not stop other shipments | Classroom |
| T04 | Only `SHP-0012` times out | Classroom |
| T05 | Client cancellation stops the batch | Full |
| T06 | Two independent batches, combined peak 4–6 | Classroom |
| T07 | Two shared batches, peak 3 | Classroom |
| ORDER | Slow shipment first, same outcomes | Classroom |
| T09 | Invalid batches give HTTP 400 and no carrier call | Full |
| T10 | A queued healthy call still succeeds after more than two seconds | Full |
| T11 | Four shared batches, peak 3 | Full |
| T13 | A cancelled waiter starts no carrier call; no permit is lost | Full |

T08 and T12 belong to LAB02.

The script uses only public endpoints. In T13, it cannot see the semaphore queue. It **infers** that the request is waiting, because all permits were busy 500 ms after the request was sent. [M05 scenario 03](../../demos/M05/CancellationAndTimeouts.cs) shows a cancelled wait with direct permit counts.

## Discussion questions

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q3** — Why does the position of the slow shipment affect batch completion time?
- **Q12** — What happens if 100 clients submit batches simultaneously?

**Self-Study and Additional Discussion**

- **Q1** — Why does the sequential implementation take approximately 7.5 seconds?
- **Q2** — Why does a concurrency limit of three not guarantee a 3x speedup?
- **Q4** — Why is a preallocated array appropriate for this workflow?
- **Q5** — Why can two independent batches create six active carrier calls?
- **Q6** — Why must the shared semaphore have an application-level lifetime?
- **Q7** — What happens when the application runs on multiple replicas?
- **Q8** — Why should queue waiting time and carrier operation time be measured separately?
- **Q9** — Why does an individual carrier timeout allow the batch to continue?
- **Q10** — Why should client cancellation stop the batch?
- **Q11** — Can the mock still report an active downstream request after local cancellation?
- **Q13** — Does a shared semaphore prevent unlimited queue growth?
- **Q14** — Should different carriers share the same concurrency limit?
- **Q15** — Should an external client be allowed to disable concurrency protection in production?
- **Q16** — Which metrics would you monitor in production?
- **Q17** — When should the system reject new requests instead of waiting for capacity?

## Instructor answer key

1. Eleven calls of about 0.5 s and one timeout of 2 s run one after another: 11 × 0.5 + 2 = 7.5.
2. The calls have different durations. At the end, some slots are idle while the slow call runs. Overhead also exists.
3. When it is last, it starts at about 1.5 s and ends at 3.5 s. When it is first, the other two slots do the remaining work while it runs, and the batch ends at about 2.5 s.
4. The size is known, each index has one writer and the order stays the same.
5. Each request has its own loop with its own limit of three.
6. All requests must take permits from the same instance. A semaphore per request limits nothing across requests, and disposing a shared one breaks other requests.
7. Each replica has its own semaphore. Three replicas can make nine calls.
8. They have different causes and fixes. Long queue time means too little capacity or too much load. Long carrier time means a slow dependency.
9. The failure belongs to one item. Other shipments are independent.
10. Nobody will receive the results, so more work wastes capacity.
11. **Yes.** The mock needs time to notice the aborted connection. In real systems, it may continue.
12. With own limits, up to 300 calls can reach the carriers. With the shared limit, 3 calls run and many loop bodies wait. The last requests can wait for minutes.
13. **No.** It limits running calls. Waiting requests still use memory and connections.
14. Usually not. A slow carrier can take all permits and delay healthy carriers. Use a limit for each carrier, based on its capacity.
15. **No.** Resource protection is a server policy.
16. Request rate and latency, active calls, queue time, carrier time, timeouts, carrier errors, cancellations, and the ThreadPool queue.
17. When the expected wait is longer than the caller's deadline, or the queue reaches its maximum. Return 429 or 503.

## L5 Staff Engineer considerations

- **Two limits, two purposes** — The loop limit shapes one request. The shared limit protects a dependency. Production systems often need only the second one to be mandatory.
- **Fairness** — One large batch can delay small batches. `SemaphoreSlim` does not guarantee FIFO order.
- **Admission control** — Bound the queue before it grows. Add a separate queue timeout and an end-to-end deadline.
- **Capacity budget** — Divide the carrier limit by the maximum number of replicas.

## Production limitations

This lab is not production-ready:

- `sharedLimit` lets the client turn off protection.
- The waiting queue has no maximum, and there is no end-to-end deadline.
- The limit is per process and is shared by all carriers.
- There is no authentication, and the metrics endpoints are open.
- The counters are in memory and are lost on restart.
- The M02 blocking endpoint is an anti-pattern.

### Optional instructor reading

- The loop starts at most three bodies for each batch, so a batch adds at most three semaphore waiters. The number of waiting **requests** is still unbounded.
- `Parallel.ForEachAsync` stops starting new items when one iteration throws. Expected carrier failures are handled inside the iteration, so they do not stop the loop.
- Shared-mode times vary between runs. The batch ends at different times depending on when the two slow calls get permits.
