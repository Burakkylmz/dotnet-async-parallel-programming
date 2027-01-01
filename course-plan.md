# Async, Parallel, and Multithreaded Programming in .NET

**Course plan | Steps 01–05**

Step 06 — Local baselines verified. GitHub setup and the classroom rehearsal remain open.

- **Repository** — `dotnet-async-parallel-programming`
- **Solution** — `DotNetAsyncParallelProgramming.slnx`
- **Audience** — Junior, Mid-level and Senior developers in a logistics R&D team
- **Stack** — .NET 10 LTS, C# 14 and ASP.NET Core 10
- **Format** — Two 150-minute sessions, including breaks. Each day combines theory, code walkthroughs and a hands-on lab.

## Steps 01–02 — Schedule, learning objectives and technical scope

### Day 1 — Asynchronous I/O and concurrency

| Module | Min | What participants will learn |
|---|---:|---|
| M01 | 15 | Compare sequential execution, concurrency and parallelism. Identify I/O-bound and CPU-bound work. Explain latency and throughput. |
| M02 | 25 | Trace a carrier call with Task, Task<T>, async and await. Explain how .Result and .Wait() block threads and can cause ThreadPool starvation. |
| M03 | 20 | Choose between Task.WhenAll, WhenAny and WhenEach. Explain failures and the risks of starting too many calls. |
| M04 | 20 | Limit calls with Parallel.ForEachAsync, MaxDegreeOfParallelism and SemaphoreSlim. Compare per-request and application-wide limits. |
| Break | 10 | |
| M05 | 20 | Use CancellationToken, CancellationTokenSource and CancelAfter. Handle partial failures and tell client cancellation from a timeout. |
| LAB01 | 35 | Track shipments with bounded concurrency. |
| Review | 5 | Discuss results and questions. |
| **Total** | **150** | |

### Day 2 — CPU parallelism and thread safety

| Module | Min | What participants will learn |
|---|---:|---|
| M06 | 15 | Explain thread lifecycle, ThreadPool scheduling, Task.Run, context switching and CPU core limits. |
| M07 | 25 | Find a race condition in a shared counter. Use atomic operations, Interlocked, lock and System.Threading.Lock. |
| M08 | 25 | Compare Parallel.For, Parallel.ForEach and PLINQ with AsParallel(). Adjust MaxDegreeOfParallelism and measure overhead. |
| M09 | 15 | Use an array with one writer per index to keep input order. Compare it with unordered ConcurrentBag and keyed ConcurrentDictionary. Explain how lock ordering can prevent deadlocks. |
| Break | 10 | |
| M10 | 20 | Measure elapsed time with Stopwatch. Read one prepared BenchmarkDotNet result and watch one ThreadPool starvation demo. |
| LAB02 | 35 | Calculate route prices in parallel and check the results. |
| Review | 5 | Discuss results and questions. |
| **Total** | **150** | |

Reading notes cover CPU, memory and ASP.NET Core scalability. Mention retries and `Channel<T>` only as future topics.

**Prerequisites** — C# collections, exceptions, basic Task and await syntax, HTTP and a working .NET 10 SDK. Send setup and refresher notes before class.

**Shared assessment** — Each participant must explain the resource limit, show a failure case, check correctness and defend a decision with measurements. Discuss queue growth and per-process limits on Day 1, then CPU saturation and request latency on Day 2.

## Step 03 — Hands-on labs

Each lab uses 3 minutes for the business problem, 5 for code review, 17 for core tasks, 5 for validation and 5 for discussion. Everyone uses the same technical standard. Run prepared code and change one variable at a time. Read the async and threading prerequisites before Day 1.

### LAB01 — Concurrent Shipment Tracking API

Track 12 shipments across three carriers. Keep successful results when a carrier fails. Stop the batch when the client cancels.

| Time | Required exercise for everyone |
|---|---|
| 5 min | Compare sequential and bounded execution with Parallel.ForEachAsync, limit 3 and indexed results. Predict the peak and check ordering. |
| 6 min | Trace linked tokens and per-item errors. Run a timeout and a client cancellation. Explain which one stops the batch. |
| 6 min | Run overlapping batches with and without the shared SemaphoreSlim. Explain queue time, permit release and why a process limit cannot protect all replicas. |

**Acceptance criteria** — Both endpoints return 10 successes, one carrier failure and one timeout in input order. Run T01–T07 with the prepared test script. Run T10, T11 and T13 before class and review the traces together.

**Timeout rules for both endpoints**

1. Pass the client token to the loop and any gate wait. Only enter the release block after a successful wait.
2. Start a two-second timer just before the HTTP call, after any wait. Link it to client cancellation. Use the linked token for HTTP and response reading. Disable the separate HttpClient timeout for this lab.
3. If the client cancels, propagate cancellation. Return Timeout only when the call timer expired and the client did not cancel. Let unexpected cancellation reach the caller.
4. Decrease the API counter and release any acquired slot in finally. A production service may also need a total request deadline to cover queue time.

**Timing exercise** — Move SHP-0012 from last to first. With ideal timing, sequential work takes 11 × 0.5 + 2 = 7.5 seconds. With three slots, the slow call can start around 1.5 seconds when last, or immediately when first. Compare about 3.5 and 2.5 seconds. These are examples, not pass conditions.

**Discussion** — If 100 clients each start a batch, how many calls could reach the carriers? What changes when the API runs on several instances?

### LAB02 — Parallel Shipment Pricing Engine

Choose the cheapest route for each of 10,000 independent shipments. Use a fixed random seed and the same input for all runs. Use real CPU calculations without artificial delays.

**Core tasks**

- [ ] Measure the sequential baseline.
- [ ] Use `Parallel.ForEach` and set `MaxDegreeOfParallelism`.
- [ ] Store results safely and count completed shipments with `Interlocked`.
- [ ] Compare every selected route and price with the baseline.
- [ ] Calculate speedup by dividing sequential time by parallel time.

**Acceptance criteria** — The counter and result count both reach 10,000. Each shipment appears once. All route IDs and costs match the baseline. Report both times and explain the speedup, even if it is below 1.

**Required comparison** — Use prepared runs of PLINQ and Parallel.ForEach at several degrees of parallelism. Compare 10, 100 and 10,000 shipments. Report whether overhead makes parallel work slower. Warm up first, repeat runs in Release mode and keep data generation outside the timer.

**Discussion** — How would CPU-heavy work inside an ASP.NET Core request affect other clients?

## Step 04 — Solution architecture and setup

| Planned path | Responsibility |
|---|---|
| `src/ShipmentTracking.Api/` | Minimal API for sequential and concurrent tracking. Calls the mock over HTTP. |
| `src/CarrierMock.Api/` | One service simulates carriers A, B and C. It records active calls. |
| `src/ShipmentPricing.Core/` | Shared models and pricing logic. Both Console and Benchmark reference Core. |
| `src/ShipmentPricing.Console/` | Runs the sequential and parallel pricing code. |
| `benchmarks/Benchmark/` | Measures the same pricing code in a separate project. |
| `demos/M01/` through `demos/M10/` | Module examples |
| `labs/day-01.md` and `labs/day-02.md` | Lab instructions |
| `README.md` | Setup, run commands and test steps |

Keep the solution file at the repository root. Use in-memory data. No database or Docker setup is required.

**Development environment** — .NET 10 SDK, Git, PowerShell, Visual Studio 2026 (18.0+) or VS Code with C# Dev Kit, and .http files or Postman.

Before Day 1, check `dotnet --list-sdks`, build the solution and test `dotnet run --file demo.cs` in the team editor. Prefer file-based demos where supported. See [Visual Studio compatibility](https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs) and [file-based apps](https://learn.microsoft.com/en-us/dotnet/core/sdk/file-based-apps).

**Dependencies** — Use IHttpClientFactory for HTTP clients, System.Threading and System.Threading.Tasks for concurrency, System.Collections.Concurrent for thread-safe collections and System.Diagnostics for timing. BenchmarkDotNet is the only planned extra NuGet package.

## Step 05 — API contracts, models and test scenarios

### ShipmentTracking.Api

Base URL — `http://localhost:5001`

| Method | Path | Purpose |
|---|---|---|
| POST | `/tracking/sequential` | Process one shipment at a time |
| POST | `/tracking/concurrent` | Process up to three shipments per batch at once |
| GET | `/health` | Check service health |

Both tracking endpoints use the same JSON contract. This short example shows one item from a batch.

```json
{
  "shipments": [
    { "shipmentId": "SHP-0001", "carrier": "A" }
  ]
}
```

```json
{
  "results": [
    { "shipmentId": "SHP-0001", "carrier": "A", "status": "InTransit", "error": null }
  ]
}
```

**Lab defaults** — Accept 1–12 shipments per request. Reject missing or null items, blank IDs, duplicate IDs and carriers outside A, B, C with HTTP 400 before any carrier calls. Trim IDs and compare them without case sensitivity.

Assign SHP-0001 through SHP-0012 to A, B, C in repeating order. Successful mock responses contain shipmentId, carrier and status. A returns InTransit, B Delivered and C Pending. The mock failure and delay rules below take priority.

Return HTTP 200 for a completed batch with partial failures. Success has a null error. Failure has a null status and error CarrierUnavailable (503), CarrierError (other HTTP or transport errors) or Timeout. Keep metrics out of the batch response.

### C# data models

```csharp
// ShipmentTracking.Api
public sealed record ShipmentRequest(string ShipmentId, string Carrier);
public sealed record TrackingBatchRequest(ShipmentRequest[] Shipments);
public sealed record TrackingResult(
    string ShipmentId, string Carrier, string? Status, string? Error);
public sealed record TrackingBatchResponse(TrackingResult[] Results);

// ShipmentPricing.Core
public sealed record Shipment(int Id, decimal Weight, int Distance);
public sealed record Route(int Id, decimal FixedFee, decimal CostPerKm, decimal CostPerKgKm);
public sealed record PricingResult(
    int ShipmentId, int RouteId, decimal TotalCost);
```

### Pricing rules

Use kg and km. Compare decimal totals before display rounding. The lowest route ID wins a tie.

`TotalCost = FixedFee + Distance * (CostPerKm + Weight * CostPerKgKm)`

| Route ID | FixedFee | CostPerKm | CostPerKgKm |
|---|---:|---:|---:|
| 1 | 0 | 1.00 | 0.02 |
| 2 | 10 | 0.50 | 0.01 |

Check these two routes alone first. At 50 kg, a 5 km shipment selects route 1 (10 vs 15). At 20 km it selects route 2 (40 vs 30). At 10 km both cost 20, so route 1 wins even when evaluated last.

Start the main trial with 2,000 routes per shipment. Include the two sample routes and shipments, then use fixed-seed data. Check that at least two routes win across the full dataset. Adjust the route count for the classroom hardware and record it before comparing runs.

### CarrierMock.Api

Base URL — `http://localhost:5002`

| Method | Path | Purpose |
|---|---|---|
| GET | `/carriers/{carrier}/track/{shipmentId}` | Simulate a carrier call |
| GET | `/metrics` | Return startedCalls, activeCalls and peakActiveCalls |
| GET | `/health` | Check service health |

| Shipment ID | Delay | Expected behavior |
|---|---:|---|
| SHP-0001 to SHP-0010 | 500 ms | HTTP 200 |
| SHP-0011 | 500 ms | HTTP 503 |
| SHP-0012 | 3,000 ms | The tracking API times out after two seconds. The mock returns HTTP 200 only if the call completes. |

Use `Task.Delay` with the request token. Count starts once per tracking call and decrease activeCalls in finally. Exclude health and metrics requests.

**Lab metrics on both services** — Expose GET /metrics and POST /metrics/reset. On the tracking API, count outgoing operations inside the limit, after any gate wait and before release. On the mock, count incoming calls. A cancelled call may remain active on the mock after the API releases its slot. Use the API peak to test limits.

Reset both services between runs after all batches finish. Return 204 on reset or 409 while active. Protect the idle check, reset and counter updates with the same short lock per service. Never hold it across await.

### Test checklist

Use an isolated, warmed-up API process. Start batches together for overlap tests. Exact peaks are exercise targets under this load. A low peak calls for checking overlap before judging the limiter.

| ID | Scenario | Expected result |
|---|---|---|
| T01 | Sequential batch | Peak = 1 |
| T02 | Concurrent batch | API peak = 3 |
| T03 | Carrier failure | Other shipments continue |
| T04 | Two-second timeout | Only SHP-0012 times out |
| T05 | Cancel after the first mock start, before the first 500 ms call ends | Client observes cancellation. After cleanup both services show 1–11 starts and zero active calls. Check again after one second. |
| T06 | Two overlapping batches with separate limits | 3 < API peak ≤ 6 |
| T07 | Two overlapping batches with one shared limit | API peak = 3. Both batches finish with one timeout each. |
| T08 | Parallel pricing | All 10,000 results match the sequential baseline |
| T09 | Each invalid input above, including 0 and 13 items | HTTP 400 and zero mock starts |
| T10 | Hold all gate slots for over two seconds in a test, then release them for one healthy call | The call succeeds. Queue time does not use the carrier timeout. |
| T11 | Four simultaneous batches with one shared gate | API peak = 3. Expect 40 successes, 4 failures and 4 timeouts. |
| T12 | Pricing examples and full dataset | Check all three examples and at least two distinct winning IDs in the full run. |
| T13 | Cancel while waiting for a slot | No outgoing call and no extra permit released. |

## Step 06 — Implementation checklist

### Build the baseline

- [ ] Create the GitHub repository and connect the local project.
- [x] Create the local Git repository, solution and five projects.
- [x] Configure project references, ports, HTTP clients and BenchmarkDotNet.
- [x] Build the mock service, health checks and metrics.
- [x] Implement sequential tracking and sequential pricing.
- [x] Prepare the 12-shipment request and fixed pricing dataset.
- [x] Build in Release mode. Record baseline results and run commands in the README.
- [ ] Prepare module demos and lab guides. Run the full test checklist once the concurrent and parallel versions are ready.
- [ ] Rehearse both labs within 35 minutes. Prepare scripts and results in advance. Keep the failure cases and trade-off discussions.
- [ ] Check the route count on classroom hardware and prepare the M10 benchmark result.


### Local Release check

The build passed with zero warnings and errors. One run of check.ps1 took 7,664 ms for the sequential batch. It returned ten successes, one 503 mapped to CarrierUnavailable and one Timeout in input order. Peak concurrency was one. Six invalid inputs returned HTTP 400 without carrier calls.

Sequential pricing took 553 ms for 10,000 shipments and 2,000 routes. Eight routes won. The sample price and tie checks passed. These are single runs. BenchmarkDotNet and concurrent tests remain open.
