# Day 1 — Asynchronous I/O and concurrency

## M01 — Concurrency vs. parallelism

### Learning objectives

After this module, you can:

- Compare sequential execution, concurrency and parallelism.
- Identify I/O-bound and CPU-bound work.
- Explain latency and throughput.
- Read simple metrics to check how many calls overlap.

| Term | Meaning |
|---|---|
| Sequential | One operation finishes before the next one starts. |
| Concurrency | Several operations are in progress during the same period. |
| Parallelism | Several operations execute at the same instant, for example on different CPU cores. |
| I/O-bound | The work mostly waits for something outside the CPU, such as a network or a disk. |
| CPU-bound | The work mostly uses the CPU to calculate. |
| Latency | The time for one operation to finish. |
| Throughput | The number of operations completed per unit of time. |

### Business scenario

A logistics company needs the status of three shipments. Each shipment belongs to a different carrier. Each carrier takes about 500 ms to answer.

| Carrier | Shipment | Status |
|---|---|---|
| A | SHP-0001 | InTransit |
| B | SHP-0002 | Delivered |
| C | SHP-0003 | Pending |

[CarrierMock.Api](../src/CarrierMock.Api/Program.cs) simulates all three carriers.

### Prerequisites

- .NET 10 SDK and Windows PowerShell 5.1 or later
- Basic knowledge of `Task`, `async`, `await` and HTTP
- A free port 5002

### Run the demonstration

Open two PowerShell windows in the repository root.

Window 1 — start the mock service and keep it running:

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2 — run the demonstration:

```powershell
dotnet run -c Release --file demos/M01/SequentialVsConcurrent.cs
$LASTEXITCODE
```

Exit code `0` means that all checks passed. Any other value means that the run failed. Press `Ctrl+C` in window 1 when you finish.

**Before class** — Run the demonstration once. The first run builds the file and takes longer.

Source code: [SequentialVsConcurrent.cs](../demos/M01/SequentialVsConcurrent.cs)

### Five-minute instructor walkthrough

| Minute | Action |
|---|---|
| 0–1 | Explain the business scenario. Ask the class to predict both total times. |
| 1–2 | Open the source code. Compare `RunSequentialAsync` with `RunConcurrentAsync`. Point to where each request starts and where it is awaited. |
| 2–3 | Run the demonstration. Compare the results with the predictions. |
| 3–4 | Explain the checks: warm-up, metrics reset, response validation and peak concurrent calls. |
| 4–5 | Discuss latency, throughput and the limit of `Task.WhenAll`. |

`Task.WhenAll` coordinates tasks. It returns a task that completes when all the given tasks complete. It does **not** limit concurrency. In this demonstration, the calls start when `ToArray` creates the tasks, before `Task.WhenAll` is called. M03 explains `Task.WhenAll` in detail.

### Expected output

This is a sample from a local run. Your times will be different.

```text
Execution model | Total HTTP calls | Elapsed ms | Calls/second | Peak concurrent calls
----------------|------------------|------------|--------------|----------------------
Sequential      |                3 |       1520 |         1.97 |                     1
Concurrent      |                3 |        507 |         5.92 |                     3
```

The program checks the responses and the call counts. It does not pass or fail on elapsed time.

### Sequential vs. concurrent

| Question | Sequential | Concurrent |
|---|---|---|
| When does the next call start? | After the previous call completes | Immediately, without waiting |
| HTTP calls | 3 | 3 |
| Expected peak concurrent calls | 1 | 3 |
| Latency of one call | About 500 ms | About 500 ms |
| Total time | About 1,500 ms (sum of the waits) | About 500 ms (the longest wait) |
| Throughput | About 2 calls per second | About 6 calls per second |
| Load on the carriers at one moment | Lower | Higher |

### Discussion questions

1. Does concurrency require multiple CPU cores?
2. Does `async`/`await` automatically create new threads?
3. Why does individual HTTP latency remain approximately the same?
4. Why does batch throughput increase?
5. What happens if we start 10,000 HTTP requests?
6. Does this demonstration prove CPU parallelism?

### Instructor answer key

1. **No.** One core can make progress on several operations by switching between them. While an HTTP call waits for the network, no core has to work on that wait.
2. **No.** `await` on an incomplete operation returns control to the caller. No thread is blocked while the network I/O is pending. In this console program, the code after `await` usually runs on a ThreadPool thread. This can be a different thread from the one before `await`.
3. Each call still needs the same carrier delay and network time. Concurrency does not make one carrier answer faster.
4. The waiting periods overlap. Three calls finish in about 0.5 seconds instead of 1.5 seconds.
5. The program tries to run them all at once. `Task.WhenAll` does not stop this. By default, `HttpClient` does not limit HTTP/1.1 connections per server. Possible results are many open connections, high memory use, port exhaustion, timeouts and rejected requests. The carrier can also be overloaded. Use a concurrency limit. M04 shows how.
6. **No.** The calls mostly wait. The mock uses a timer delay, not a CPU calculation. The results show overlapping I/O. Some instructions may run in parallel on different cores, but these measurements do not show it.

### L5 Staff Engineer considerations

- **Capacity** — Average calls in progress ≈ throughput × latency. Use this to estimate a limit, then test it with measurements.
- **Downstream limits** — Agree on a limit with each carrier. Consider rate limits as well as concurrency limits.
- **Scope of a limit** — A limit of 3 per request still allows 300 calls from 100 requests. A limit per process is multiplied by the number of instances.
- **Slowest call** — A concurrent batch takes at least as long as its slowest call. Decide on timeouts and partial results. M05 covers this.
- **Failures** — More calls in progress means more work to clean up when one call fails or the client cancels.
- **Production HTTP clients** — This short program uses one `HttpClient` instance. In a service, use `IHttpClientFactory`, or a long-lived client with `PooledConnectionLifetime`.
- **Measurement quality** — One run on localhost is a demonstration, not a benchmark. For decisions, use repeated runs, realistic latency and percentiles such as p95 and p99.
