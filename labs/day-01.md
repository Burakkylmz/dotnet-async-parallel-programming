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

## M02 — Async/await and the ThreadPool

### Learning objectives

After this module, you can:

- Trace one carrier call through `Task`, `Task<T>`, `async` and `await`.
- Explain the difference between blocking and non-blocking I/O.
- Explain why `.Result` and `.Wait()` are risky in a server.
- Predict which exception type `.Result` and `await` throw.

### Business scenario

A client asks for the status of one shipment from Carrier A. The tracking API calls the carrier over HTTP and waits about 500 ms for the answer. Many clients can ask at the same time.

Two endpoints do the same work in different ways:

| Endpoint | Handler | Waits with |
|---|---|---|
| `GET /demo/m02/blocking/{shipmentId}` | Synchronous | `.Result` (anti-pattern) |
| `GET /demo/m02/async/{shipmentId}` | `async Task<IResult>` | `await` |

Both use the same downstream URL, timeout, response contract and error mapping.

| Carrier result | API status | `error` field |
|---|---|---|
| Success | 200 | `null` |
| HTTP 503 | 503 | `CarrierUnavailable` |
| No answer within two seconds | 504 | `Timeout` |
| Other HTTP status, transport error or invalid response | 502 | `CarrierError` |

If the client cancels, the API cancels the carrier call. It does not report a timeout.

These demo endpoints do not change the `/metrics` counters of the tracking API. The mock service does count their calls. Do not reset the mock metrics while a demo call is active.

### ThreadPool fundamentals

- The ThreadPool is a shared set of worker threads. ASP.NET Core runs request code on these threads.
- The pool can quickly use threads up to its configured minimum. By default, this minimum is the number of logical processors.
- Above the minimum, the pool adds threads gradually. .NET reacts faster to some blocking waits, such as waiting on a task, but extra threads still have a cost.
- A blocked thread cannot run other work. If new work arrives faster than threads become free, work waits in a queue. This is **ThreadPool starvation**.

### Task vs. Thread

| `Thread` | `Task` |
|---|---|
| Executes code. The operating system schedules it. | Represents an operation that completes now or later. |
| Has its own stack. | Is an object with a status, a result or an exception. |
| Exists while it runs or waits. | A pending I/O task does not need a thread while it waits. |

A task is **not** a thread. Some tasks run CPU code on a ThreadPool thread. An HTTP task mostly waits for the network.

### Task and Task&lt;T&gt;

- `Task` represents an operation without a result value.
- `Task<T>` represents an operation that produces a value of type `T`.
- `await` on a `Task<T>` gives you the `T`. In this module, `Task<TrackingResult>` gives a `TrackingResult`.

### Async state machine fundamentals

The C# compiler turns an `async` method into a state machine. The state machine keeps the local variables and the current position.

1. The method runs like a normal method until an `await`.
2. If the awaited operation is not complete, the state machine saves its position, registers a continuation and returns to the caller. The caller receives an incomplete task.
3. When the operation completes, the continuation runs. The method continues after the `await`.
4. The method's task then completes with a result or an exception.

### Synchronous execution before the first incomplete await

Calling an `async` method does not move it to another thread. The code runs on the calling thread until it reaches an `await` on an incomplete operation. If every awaited operation is already complete, the method finishes synchronously.

This means that slow or blocking code before the first incomplete `await` still blocks the caller.

### Async execution flow

```mermaid
sequenceDiagram
    participant C as Client
    participant P as ThreadPool thread
    participant H as HttpClient
    participant M as Carrier mock
    C->>P: GET /demo/m02/async/SHP-0001
    P->>H: GetAsync (runs synchronously at first)
    H->>M: HTTP request
    H-->>P: Incomplete Task
    Note over P: await returns, the thread is free for other work
    M-->>H: HTTP response (about 500 ms later)
    H-->>P: Continuation is queued to the ThreadPool
    Note over P: The same or another thread continues
    P-->>C: HTTP 200
```

In the blocking endpoint, the thread does not become free. `.Result` holds it until the task completes. The network operation itself is still asynchronous, but the caller waits for it synchronously.

### Blocking vs. non-blocking I/O

| Question | Blocking | Non-blocking |
|---|---|---|
| What does the request thread do during the wait? | Waits and does nothing else | Returns to the pool |
| Latency of one request without load | About 500 ms | About 500 ms |
| Threads needed for many waiting requests | About one for each request | Far fewer |
| Effect of high load | Risk of ThreadPool starvation | Lower risk; other limits still apply |

### `.Result` and `.Wait()` risks

- `.Result` and `.Wait()` block the current thread until the task completes.
- Under load, many blocked threads can cause ThreadPool starvation. Latency grows, and even simple requests such as health checks can become slow.
- In an application with a single-threaded `SynchronizationContext`, such as a desktop UI, blocking can cause a deadlock.

### AggregateException vs. await exception behavior

| | `.Result` and `.Wait()` | `await` |
|---|---|---|
| Failed task | Throws `AggregateException`. The original error is in `InnerException`. | Throws the original exception. |
| Cancelled task | Throws `AggregateException` with a `TaskCanceledException` inside. | Throws `OperationCanceledException` or `TaskCanceledException`. |

Compare the two `catch` parts in the source code. A `catch (HttpRequestException)` around `.Result` does not match, because the outer exception is an `AggregateException`. The blocking endpoint looks inside it. Unexpected exceptions are not caught.

### Source code

- [M02Endpoints.cs](../src/ShipmentTracking.Api/M02Endpoints.cs) — both endpoints and the shared carrier call
- [Program.cs](../src/ShipmentTracking.Api/Program.cs) — named `HttpClient` and endpoint registration
- [CompareBlockingAndAsync.ps1](../demos/M02/CompareBlockingAndAsync.ps1) — comparison script
- [CarrierMock.Api](../src/CarrierMock.Api/Program.cs) — simulated carrier

### Run the demonstration

Run all commands from the repository root. Ports 5001 and 5002 must be free.

Build first:

```powershell
dotnet build -c Release -m:1
```

Window 1 — mock service:

```powershell
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2 — tracking API:

```powershell
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
```

Window 3 — comparison:

```powershell
./demos/M02/CompareBlockingAndAsync.ps1
$LASTEXITCODE
```

To show the error cases, use `curl.exe`. Change `async` to `blocking` to compare.

```powershell
curl.exe -i http://localhost:5001/demo/m02/async/SHP-0011
curl.exe -i http://localhost:5001/demo/m02/async/SHP-0012
```

Press `Ctrl+C` in windows 1 and 2 when you finish.

### Seven-minute instructor walkthrough

| Minute | Action |
|---|---|
| 0–1 | Explain the scenario. Ask: "Which endpoint is faster for one request?" |
| 1–3 | Open `M02Endpoints.cs`. Compare `.Result` with `await`. Show that both call `FetchAsync` with the same token. |
| 3–4 | Run the comparison script. Discuss why the times are similar. |
| 4–5 | Show the Mermaid diagram. Ask where the thread is during the carrier delay. |
| 5–6 | Call `SHP-0011` and `SHP-0012`. Compare the two `catch` parts. |
| 6–7 | Discuss behavior under load and the limits of this demonstration. |

### Expected observations

This is a sample from a local run. Your times will be different.

```text
Run     | Blocking ms | Async ms
--------|-------------|---------
1       |         524 |      512
2       |         505 |      515
3       |         511 |      512
Average |         514 |      513
```

- Both endpoints return the same body for the same request.
- Both return 503 for `SHP-0011` and 504 for `SHP-0012`. The timeout case takes about two seconds.
- Either endpoint can be faster in one run. This is normal.
- The script does **not** show thread usage and does **not** prove ThreadPool starvation. It sends only one request at a time. Thread IDs and available-thread counts are not proof either. M10 shows a prepared starvation experiment.

If the mock is stopped on Windows, both endpoints can return 504 instead of 502. A refused `localhost` connection can take more than two seconds, so the timeout happens first.

### Discussion questions

1. Does `async` automatically create a new thread?
2. Does every `await` suspend execution?
3. Can execution continue on a different thread?
4. Why can both endpoints have similar latency?
5. What happens when many requests block worker threads?
6. Does `await` prevent downstream overload?
7. Why is `Task.Run` not a solution for blocking HTTP I/O?
8. Does `.Result` always cause a deadlock in ASP.NET Core?

### Instructor answer key

1. **No.** `async` lets the method use `await`. A task is not a thread. The method starts on the calling thread.
2. **No.** If the operation is already complete, execution continues immediately. Only an incomplete `await` saves the state and returns control to the caller.
3. **Yes.** The continuation may run on the same thread or another thread. ASP.NET Core normally has no custom `SynchronizationContext`, so the continuation does not need the original thread.
4. Both wait for the same carrier delay. `await` changes what the thread does during the wait. It does not make the network faster.
5. Fewer threads are free for other work. New work waits in the queue, latency grows and timeouts can follow. The pool adds threads, but this can be too slow for a burst of requests.
6. **No.** `await` frees threads, so the API can accept even more work. Async does not provide a concurrency limit. Use an explicit limit. M04 shows how.
7. `Task.Run` moves work to the ThreadPool. If that work blocks, it still holds a pool thread. It also adds scheduling overhead. Use the asynchronous API and `await` it.
8. **No.** ASP.NET Core normally has no custom `SynchronizationContext`, so the usual deadlock does not happen. Blocking can still cause ThreadPool starvation under load.

### L5 Staff Engineer considerations

- **Async all the way** — One blocking call in a shared library or middleware can affect every request. Review call chains, not only endpoints.
- **Find blocking in production** — Watch ThreadPool queue length and thread count with `dotnet-counters`. A growing queue with low CPU usage is a useful signal. Confirm the cause with stack dumps or traces.
- **Minimum threads** — A higher minimum can reduce the symptoms for a short time. It does not remove the blocking code.
- **Limits and backpressure** — Async code can create many pending calls. Set limits for downstream calls and decide what happens when they are full.
- **Timeout ownership** — Keep one clear timeout policy. Here, a linked token controls the call and the `HttpClient` timeout is disabled.
- **Cancellation** — Pass the token through every I/O step. Keep client cancellation separate from timeouts in logs and alerts.
- **Anti-pattern endpoints** — The blocking endpoint is for teaching. Do not deploy it to a production service.
