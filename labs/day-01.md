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

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q5** — What happens if we start 10,000 HTTP requests?
- **Q6** — Does this demonstration prove CPU parallelism?

**Self-Study and Additional Discussion**

- **Q1** — Does concurrency require multiple CPU cores?
- **Q2** — Does `async`/`await` automatically create new threads?
- **Q3** — Why does individual HTTP latency remain approximately the same?
- **Q4** — Why does batch throughput increase?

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

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q4** — Why can both endpoints have similar latency?
- **Q5** — What happens when many requests block worker threads?

**Self-Study and Additional Discussion**

- **Q1** — Does `async` automatically create a new thread?
- **Q2** — Does every `await` suspend execution?
- **Q3** — Can execution continue on a different thread?
- **Q6** — Does `await` prevent downstream overload?
- **Q7** — Why is `Task.Run` not a solution for blocking HTTP I/O?
- **Q8** — Does `.Result` always cause a deadlock in ASP.NET Core?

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

## M03 — Task coordination

### Learning objectives

After this module, you can:

- Start several asynchronous operations and await them correctly.
- Choose between `Task.WhenAll`, `Task.WhenAny` and `Task.WhenEach`.
- Find every exception when more than one task fails.
- Explain the difference between input order and completion order.
- Explain why task coordination is not concurrency control.

### Teaching plan (20 minutes)

| Minutes | Topic |
|---|---|
| 3 | Sequential await vs. concurrent execution |
| 4 | `Task.WhenAll` |
| 3 | `Task.WhenAny` |
| 3 | `Task.WhenEach` |
| 5 | Instructor demonstrations |
| 2 | L5 engineering discussion |

### Business scenario

A logistics screen asks several carriers for tracking data. Some carriers answer and some fail. The team must choose when to react:

- After all answers arrive, for a complete report.
- After the first answer, for an early decision.
- After each answer, for a screen that updates step by step.

### Prerequisites

- M01 and M02
- .NET 10 SDK and Windows PowerShell 5.1 or later
- A free port 5002 for the `WhenAll` demonstration

### Sequential await vs. concurrent execution

- **Sequential** — Call, await, then call again. The second operation starts after the first one completes.
- **Concurrent** — Call all operations first and keep the tasks. Then await them. The waiting periods overlap.

The important point is **when the operation starts**. Calling an `async` method normally returns a task that is already running. The later `await` only observes it.

### Task.WhenAll

- Returns `Task`, or `Task<TResult[]>` for `Task<TResult>` inputs.
- Completes when **all** supplied tasks complete. One failure does not end the wait early.
- Does not start tasks. It coordinates the tasks that you give it. If you give it a lazy LINQ sequence, such as `ids.Select(TrackAsync)`, reading the sequence calls `TrackAsync`. This starts the operations.
- For successful `Task<TResult>` inputs, the result array keeps the **input order**.

### Task.WhenAny

- Returns `Task<Task>` or `Task<Task<TResult>>`.
- The outer task completes successfully when any one supplied task completes.
- The winner can be successful, faulted or cancelled. Await it to get its result or exception.
- The other tasks continue. Observe them, or cancel them explicitly. M05 covers cancellation.

### Task.WhenEach

- Returns `IAsyncEnumerable<Task>` or `IAsyncEnumerable<Task<TResult>>`. Use `await foreach`.
- Gives you each task after it completes, normally in **completion order**.
- The loop does not throw because a task failed. The `await` of that task throws. Put `try`/`catch` inside the loop to continue.
- Tasks that are already complete have no guaranteed relative order.

### Exception aggregation

A faulted `WhenAll` task stores all the exceptions in `Exception`, which is an `AggregateException`. `await` normally throws only one of them. To see every failure, keep the combined task in a variable and read `Exception.InnerExceptions`, or check each task.

| Supplied tasks | Combined `WhenAll` task |
|---|---|
| At least one is faulted | Faulted |
| None is faulted, and at least one is cancelled | Cancelled |
| All succeed | RanToCompletion |

### Input order vs. completion order

**Input order** is the order in which you supply the tasks. **Completion order** is the order in which they finish. In the second demonstration, the input order is A, B, C. The usual completion order is B, C, A.

### Comparison

| Question | `WhenAll` | `WhenAny` | `WhenEach` |
|---|---|---|---|
| Return type | `Task` / `Task<TResult[]>` | `Task<Task>` / `Task<Task<TResult>>` | `IAsyncEnumerable<Task>` / `IAsyncEnumerable<Task<TResult>>` |
| Completion | After all tasks | After the first task | Gives each task as it completes |
| Result ordering | Input order (successful results) | One winner | Completion order |
| Exceptions | Combined task is faulted and stores all of them | Outer task succeeds; await the winner | Await each task |
| Cancellation | Combined task is cancelled if none faulted and one or more are cancelled | Winner can be a cancelled task | Can give cancelled tasks |
| Cancels the other work? | No | No | No |
| Limits concurrency? | No | No | No |

### Diagram

```mermaid
flowchart TD
    S[Start the operations] --> T[Tasks in progress]
    T --> All["Task.WhenAll: wait for all"]
    T --> Any["Task.WhenAny: wait for the first"]
    T --> Each["Task.WhenEach: take each as it completes"]
    All --> R1["One combined result, or a faulted or cancelled task"]
    Any --> R2["Await the winner, then handle the remaining tasks"]
    Each --> R3["Await each task in a loop"]
```

### Source code

- [WhenAll.cs](../demos/M03/WhenAll.cs) — three HTTP calls, two of them fail
- [WhenAnyAndWhenEach.cs](../demos/M03/WhenAnyAndWhenEach.cs) — simulated operations, no API needed

### Run the demonstrations

Run all commands from the repository root.

Window 1 — mock service, needed only for `WhenAll.cs`:

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2 — demonstrations:

```powershell
dotnet run -c Release --file demos/M03/WhenAll.cs
$LASTEXITCODE
dotnet run -c Release --file demos/M03/WhenAnyAndWhenEach.cs
$LASTEXITCODE
```

Exit code `0` means that the expected behavior was observed. This includes the intentional failures. Run both files once before class, because the first run builds them.

### Expected observations

These are samples from a local run. Your times will be different.

`WhenAll.cs`:

```text
Carrier A: RanToCompletion
Carrier B: Faulted, HTTP 503
Carrier C: Faulted, HTTP 503
Combined task status: Faulted
Exception seen by await: HttpRequestException
Aggregated exception count: 2
Carrier A result: {"shipmentId":"SHP-0001","carrier":"A","status":"InTransit"}
Total elapsed: 518 ms
PASS: the two HTTP 503 failures were expected.
```

`WhenAnyAndWhenEach.cs`:

```text
Part A: Task.WhenAny
Outer task status: RanToCompletion
First completed: Task B, status Faulted, after 217 ms
Operations still incomplete: 2
  Task B: failure - Simulated failure in Task B.
  Task A: success
  Task C: success

Part B: Task.WhenEach
  1. Task B after 216 ms: failure - Simulated failure in Task B.
  2. Task C after 513 ms: success
  3. Task A after 1010 ms: success
Completion order: Task B, Task C, Task A

PASS: all operations were observed, including the expected failures.
```

In Part A, the program observes the remaining tasks in the order A, C. This is the order of the code, not the completion order. The usual completion order is not a runtime guarantee. If timing changes it, the program prints a note.

### Five-minute instructor walkthrough

| Minute | Action |
|---|---|
| 0–1 | Open `WhenAll.cs`. Ask: "Where do the three calls start?" Ask the class to predict the exception count seen by `await`. |
| 1–2 | Run it. Compare the individual statuses, the combined status and `Exception.InnerExceptions`. |
| 2–3 | Open Part A of `WhenAnyAndWhenEach.cs`. Show the two `await` expressions. Point to the remaining tasks. |
| 3–4 | Run the file. Show that the winner failed and that the other tasks still completed. |
| 4–5 | Show Part B. Compare input order with completion order. Ask which API gives a concurrency limit: none of them. |

### Discussion questions

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q6** — Is the first completed task always successful?
- **Q10** — What happens if we create 100,000 HTTP operations and pass them to `Task.WhenAll`?

**Self-Study and Additional Discussion**

- **Q1** — Does `Task.WhenAll` start new threads?
- **Q2** — Does `Task.WhenAll` automatically start every task?
- **Q3** — Does `Task.WhenAll` stop when one operation fails?
- **Q4** — Why can `await` expose one exception while the combined task contains multiple exceptions?
- **Q5** — Why does `Task.WhenAny` require two `await` expressions to retrieve the winning result?
- **Q7** — Does `Task.WhenAny` cancel remaining operations?
- **Q8** — What is the difference between input order and completion order?
- **Q9** — When should we prefer `Task.WhenEach`?

### Instructor answer key

1. **No.** Task coordination does not need dedicated threads. It registers for the completion of the supplied tasks.
2. **No.** It coordinates the supplied tasks. Calling an `async` method normally starts the operation. Reading a lazy LINQ sequence can call these methods while `WhenAll` consumes it. A cold task made with `new Task(...)` is not started by `WhenAll`.
3. **No.** It waits until all supplied tasks complete. Then the combined task is faulted if any task faulted.
4. The combined task stores the exceptions of all faulted tasks. `await` is designed to throw one original exception. Do not depend on which one it is.
5. The first `await` waits for the outer task and returns the completed task. The second `await` gets the result or exception from that task.
6. **No.** It can be successful, faulted or cancelled. In the demonstration, it fails.
7. **No.** The remaining operations continue unless you cancel them explicitly.
8. Input order is the order you supplied. Completion order is the order of finishing. `WhenAll<TResult>` keeps input order in its result array. `WhenEach` follows completion.
9. When you can process each result as soon as it is ready, for example to update a screen or to start the next step. It also avoids a manual `WhenAny` loop.
10. `WhenAll` does not limit them. If all calls start at once, possible results are high memory use, many connections, port exhaustion, timeouts and an overloaded server. You see the combined result only at the end. Use bounded concurrency. M04 shows how.

### L5 Staff Engineer considerations

- **Failure policy** — Decide before coding: fail the whole request, or return partial results. Then log every failure, not only the one that `await` throws.
- **Abandoned work** — After `WhenAny`, the losing calls still use connections and carrier capacity. Own every task that you start.
- **Timeouts** — Racing a task against `Task.Delay` does not stop the slow operation. `Task.WaitAsync` can stop **waiting** on a timeout or cancellation, but the operation may continue to run. To request that the operation stops, pass a `CancellationToken` to it. The operation must support cooperative cancellation. `Task.WaitAsync` waits for a task. It is not `SemaphoreSlim.WaitAsync`, which waits for a permit. M05 covers cancellation.
- **Concurrency limits** — None of the three APIs gives bounded concurrency by itself. Limit the work where it starts.
- **EF Core** — Do not run several operations at the same time on one `DbContext` instance. Await each operation before you start another, or use separate `DbContext` instances where appropriate.

## M04 — Bounded concurrency

### Learning objectives

After this module, you can:

- Limit concurrent HTTP calls with `SemaphoreSlim` and `Parallel.ForEachAsync`.
- Explain how the lifetime of a limiter changes the load on a downstream service.
- Separate per-batch, per-process and system-wide limits.
- Explain why a concurrency limit is not a rate limit.

### Teaching plan (20 minutes)

| Minutes | Topic |
|---|---|
| 3 | Unbounded concurrency |
| 4 | `SemaphoreSlim` |
| 4 | `Parallel.ForEachAsync` |
| 3 | Per-batch vs. shared limits |
| 4 | Instructor demonstration |
| 2 | L5 engineering discussion |

### Business scenario

A logistics system tracks 12 shipments in one batch. The three carriers allow only a few calls at the same time. Several users can start batches together. The system must get all results without overloading the carriers.

### Prerequisites

- M01–M03
- .NET 10 SDK and Windows PowerShell 5.1 or later
- A free port 5002, and no other client of the mock during the run

### Unbounded concurrency

`Task.WhenAll` waits for the tasks that you give it. It does not control when they start or how many run. If 10,000 calls start together, all 10,000 are in progress.

Possible resource problems are:

- High memory use from many pending requests and responses
- Many open connections, and port exhaustion
- Timeouts and rate-limit errors
- An overloaded carrier, which affects other users

### SemaphoreSlim

A `SemaphoreSlim` holds a number of **permits**.

| Item | Meaning |
|---|---|
| Initial count | Permits that are free at the start |
| Maximum count | The highest count that `Release` may reach |
| `WaitAsync` | Takes a permit, or waits without blocking a thread until one is free |
| `Release` | Returns a permit |

The safe pattern has this order:

1. `await gate.WaitAsync(token)` **before** `try`.
2. Do the protected work inside `try`.
3. Call `gate.Release()` inside `finally`.

If the token is cancelled during the wait, no permit was taken. The code must not release one. The **permit lifetime** is the time between steps 1 and 3. Only work inside this time is limited. Dispose the semaphore only after all users of it have finished.

### Parallel.ForEachAsync

- `MaxDegreeOfParallelism` limits the loop bodies that run at the same time. It is not a thread count. Set it explicitly for I/O work.
- The body is asynchronous. Await all its work inside the body, or the limit does not cover it.
- Put the token in `ParallelOptions`. Pass the **body token** to the HTTP call. It is also cancelled when another iteration fails.
- The loop returns no results. Create an array first and give each iteration its own index. This keeps the **input order**.
- Do not call `List<T>.Add` from concurrent bodies. `List<T>` is not thread-safe for writes.

### SemaphoreSlim vs. Parallel.ForEachAsync

| Question | `SemaphoreSlim` with `WhenAll` | `Parallel.ForEachAsync` |
|---|---|---|
| What is limited? | Code between wait and release | Loop bodies of one loop |
| Can it be shared across operations? | Yes, pass the same instance | No, each call has its own limit |
| Tasks for 12 items | 12, most of them waiting | At most the limit is active |
| Results | `WhenAll` returns them in input order | You store them |
| When one item fails | The other items still run | The loop stops starting new items |
| Main risk | Wrong acquire or release | Thinking that the limit is shared |

### Per-batch vs. application-process limits

**Two batches, each with its own limit**

```mermaid
flowchart LR
    B1["Batch 1: limit 3"] -->|up to 3 calls| C[Carrier mock]
    B2["Batch 2: limit 3"] -->|up to 3 calls| C
```

The carrier can receive 6 calls.

**Two batches with one shared semaphore**

```mermaid
flowchart LR
    B1["Batch 1: limit 3"] --> G["Shared SemaphoreSlim(3, 3)"]
    B2["Batch 2: limit 3"] --> G
    G -->|up to 3 calls| C[Carrier mock]
```

The carrier receives at most 3 calls from this process.

**Three application replicas**

```mermaid
flowchart LR
    R1["Replica 1: local limit 3"] -->|up to 3| C[Carrier]
    R2["Replica 2: local limit 3"] -->|up to 3| C
    R3["Replica 3: local limit 3"] -->|up to 3| C
```

The carrier can receive 9 calls. A `SemaphoreSlim`, even as a singleton, exists only in one process. Replicas need a separate capacity plan. For example, divide the carrier limit between replicas, or control it at a shared gateway.

### Concurrency limiting vs. rate limiting

| | Concurrency limit | Rate limit |
|---|---|---|
| Controls | Operations in progress now | Operations started in a time period |
| Example | At most 3 calls at once | At most 10 calls per second |

With a limit of 3, calls of 500 ms give about 6 calls per second. Calls of 50 ms give about 60. The same concurrency limit gives a different rate.

### Queue growth and backpressure

A semaphore limits running calls, not waiting calls. If work arrives faster than it finishes, the queue of waiters grows. This uses memory and increases latency. **Backpressure** means that the system slows down or rejects new work. Examples are a maximum queue length, or an HTTP 429 or 503 response.

### Capacity planning with Little's Law

`L = λ × W`

- `λ` — average arrival rate: 40 requests per second
- `W` — average time inside the measured boundary: 0.5 seconds
- `L` — average operations inside that boundary: 40 × 0.5 = **20**

Define the boundary first. If `W` is only the carrier call, `L` is the number of active calls. If `W` also includes queue time, `L` also includes waiting operations. The law uses long-term averages of a stable system, where work does not keep piling up.

20 is an estimate, **not** a guaranteed safe production limit. Peaks, slow responses, carrier limits and memory all matter. Test it with load.

### Source code

[BoundedConcurrency.cs](../demos/M04/BoundedConcurrency.cs)

### Run the demonstration

Run all commands from the repository root.

Window 1 — mock service:

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2 — demonstration:

```powershell
dotnet run -c Release --file demos/M04/BoundedConcurrency.cs
$LASTEXITCODE
```

The run takes about 15 seconds, plus the build time on the first run. Run it once before class. Press `Ctrl+C` in window 1 when you finish.

Each batch uses 12 different shipments: `SHP-0001` to `SHP-0010`, `SHP-0013` and `SHP-0014`. Batches 1 and 2 use the same IDs on purpose. Each call is still an independent operation. `SHP-0011` and `SHP-0012` are not used, because the mock fails one and delays the other.

### Four-minute instructor walkthrough

| Minute | Action |
|---|---|
| 0–1 | Start the run. While it runs, ask the class to predict the peak of all five scenarios. |
| 1–2 | Compare `RunSemaphoreAsync` with `RunParallelBatchAsync`. Show `WaitAsync`, `try` and `finally`. |
| 2–3 | Compare scenarios 04 and 05. The key difference is where the semaphore is created. |
| 3–4 | Read the table. Compare peak and elapsed time with the predictions. |

### Expected measurements

These values are from a local run. Your times will be different.

| Scenario | Batches | Calls | Elapsed ms | Calls/s | Peak |
|---|---:|---:|---:|---:|---:|
| 01 Unbounded `WhenAll` | 1 | 12 | about 510 | about 23 | 12 |
| 02 `SemaphoreSlim` | 1 | 12 | about 2,030 | about 5.9 | 3 |
| 03 `Parallel.ForEachAsync` | 1 | 12 | about 2,040 | about 5.9 | 3 |
| 04 Independent limits | 2 | 24 | about 2,040 | about 11.7 | 6 |
| 05 Shared limit | 2 | 24 | about 4,070 | about 5.9 | 3 |

The program checks results and peaks, not times. Each scenario has one of three states:

| Status | Meaning | Exit code |
|---|---|---|
| `PASS` | The peak proves the point of the scenario. | 0 if all pass |
| `LIMIT VIOLATED` | The peak is higher than the limit. | 1 |
| `INCONCLUSIVE` | The calls did not overlap enough. Reduce other load and run again. | 1 |

### Discussion questions

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q6** — Why can two batches with a limit of three produce six concurrent HTTP calls?
- **Q11** — Can a semaphore alone prevent unlimited queue growth?

**Self-Study and Additional Discussion**

- **Q1** — Does `Task.WhenAll` limit concurrency?
- **Q2** — Why should `WaitAsync` execute before `try`/`finally`?
- **Q3** — What happens if we forget to release a semaphore permit?
- **Q4** — What happens if we release a permit that was never acquired?
- **Q5** — Does `MaxDegreeOfParallelism = 3` mean that exactly three threads are created?
- **Q7** — Why does a shared semaphore reduce the combined peak?
- **Q8** — Does a singleton `SemaphoreSlim` protect all application replicas?
- **Q9** — Does limiting concurrency to three guarantee three requests per second?
- **Q10** — Why can an unbounded implementation be faster in a controlled demo but dangerous in production?
- **Q12** — How should an engineer choose the concurrency limit?
- **Q13** — Why can an array with one writer per index be safer and simpler than a shared `List<T>`?
- **Q14** — Is `SemaphoreSlim` guaranteed to process waiting operations in FIFO order?

### Instructor answer key

1. **No.** It only waits for the supplied tasks.
2. A permit must be released only after it was acquired. If `WaitAsync` is inside `try` and is cancelled, `finally` releases a permit that the code never had.
3. The permit is lost. After three lost permits, all later waits hang until cancellation.
4. It can break the limit. If all permits are free, `SemaphoreSlim(3, 3)` throws `SemaphoreFullException`. The maximum count helps to find extra releases. If other operations hold permits, no exception occurs, and a fourth operation can enter.
5. **No.** It limits concurrent loop bodies. While a body awaits I/O, it needs no thread. Bodies can also move between ThreadPool threads.
6. Each `Parallel.ForEachAsync` call has its own limit. The limits add up.
7. Both batches must take a permit from the same three permits before a call.
8. **No.** It protects one process only.
9. **No.** The rate also depends on how long each call takes.
10. The mock answers 12 calls as fast as one. A real service has limited capacity. Too many calls cause queues, errors and timeouts.
11. **No.** Waiting operations still exist and use memory. An incomplete `WaitAsync` does not occupy a worker thread, but its task and data stay in memory. Bound the queue or reject work.
12. Start from the downstream limit and a Little's Law estimate. Measure latency, errors and resource use under load. Divide the budget between replicas. Review it when conditions change.
13. Each index has one writer, so no shared collection structure changes. Order is also preserved. Concurrent `List<T>.Add` calls can lose items or throw.
14. **No.** Do not depend on the order of waiting operations.

### L5 Staff Engineer considerations

- **Where to put the limit** — Put it around the scarce resource, and share it among all callers of that resource. One limiter per carrier stops a slow carrier from using all permits.
- **Loop bodies** — A body that calls `Task.WhenAll` on more HTTP calls exceeds the apparent limit.
- **Queue time** — Measure waiting time separately from call time. A healthy carrier time can hide a long queue.
- **Replicas and scaling** — Automatic scaling multiplies local limits. Calculate the worst case with the maximum replica count.

### Optional instructor reading

- `HttpClient` can also limit connections with `SocketsHttpHandler.MaxConnectionsPerServer`. This limits connections, not operations, and it differs between HTTP/1.1 and HTTP/2.
- .NET has rate limiter types in `System.Threading.RateLimiting`. This course does not implement them here.
- `Channel<T>` with a bounded capacity is a later topic for producer and consumer queues.

## M05 — Cancellation, timeouts and error handling

### Learning objectives

After this module, you can:

- Pass a `CancellationToken` through an I/O operation.
- Tell caller cancellation from an operation timeout.
- Cancel a semaphore wait without losing or adding permits.
- Return partial results when some carriers fail.
- Say what a timeout measures.

### Teaching plan (20 minutes)

| Minutes | Topic |
|---|---|
| 3 | Cooperative cancellation |
| 4 | `CancellationToken` and `CancellationTokenSource` |
| 4 | Linked tokens and timeouts |
| 3 | Partial failure handling |
| 4 | Instructor demonstration |
| 2 | L5 engineering discussion |

### Business scenario

A user tracks shipments from three carriers. One carrier is healthy, one returns an error and one is too slow. The user must get every answer that is available. If the user leaves, the system must stop the work that nobody needs.

### Prerequisites

- M01–M04
- .NET 10 SDK and Windows PowerShell 5.1
- A free port 5002, and no other client of the mock during the run

### Cooperative cancellation

Cancellation in .NET is a **request**. It does not stop a thread. Code must check the token, or pass it to an API that checks it. Code that ignores the token continues to run.

### CancellationToken vs. CancellationTokenSource

| Type | Role | Who has it |
|---|---|---|
| `CancellationTokenSource` | Decides when to cancel. Must be disposed. | The owner of the decision |
| `CancellationToken` | Carries the signal. Cannot cancel. | The methods that do the work |

| Member | Use |
|---|---|
| `Cancel()` | Request cancellation now |
| `CancelAfter(time)` | Request cancellation after a delay |
| `token.ThrowIfCancellationRequested()` | Check between steps and throw `OperationCanceledException` |

### ASP.NET Core RequestAborted

`HttpContext.RequestAborted` is cancelled when the client connection is aborted. A `CancellationToken` parameter in a Minimal API handler receives this token. See the [M02 endpoints](../src/ShipmentTracking.Api/M02Endpoints.cs).

This M05 program **simulates** caller cancellation with a `CancellationTokenSource`. It is not a real client disconnect.

### Propagation through layers

Pass the same token from the endpoint to the service, to the HTTP or database call, and to the response reading. One missing step breaks the chain below it.

```mermaid
flowchart LR
    U[Client leaves] --> R[RequestAborted]
    R --> E[Endpoint]
    E --> S[Service method]
    S --> G["gate.WaitAsync(token)"]
    S --> H["HttpClient.GetAsync(token)"]
    H --> B["ReadFromJsonAsync(token)"]
    H -. connection closed .-> D[Downstream may notice and stop]
```

### Linked tokens and timeouts

A linked source is cancelled when **any** of its input tokens is cancelled. The linked token does not tell you which one. Check the original sources.

```mermaid
flowchart LR
    C[Caller token] --> L[Linked token]
    T["Timeout source: CancelAfter(2 s)"] --> L
    L --> H[HTTP call and response reading]
    H --> X{OperationCanceledException}
    X -->|Caller cancelled| P[Propagate]
    X -->|Only timeout fired| O["Result: Timeout"]
```

Rules in this module:

1. If the caller cancelled, propagate. The caller has priority, even if the timeout also fired.
2. Else, if the timeout source fired, return `Timeout`.
3. Else, do not catch it.

`TaskCanceledException` derives from `OperationCanceledException`. Catch the base type. The exception type does not tell you the reason.

### Client cancellation vs. timeout vs. downstream failure

| | Caller cancellation | Operation timeout | Downstream failure |
|---|---|---|---|
| Who decides | The caller | Our code | The carrier or the network |
| Signal | Caller token | Timeout source | HTTP status or `HttpRequestException` |
| In this demo | Exception propagates | `Timeout` result | `CarrierUnavailable` or `CarrierError` result |
| Other items in a batch | All stop | Continue | Continue |

### Waiting for SemaphoreSlim

`WaitAsync(token)` can be cancelled. Then the code has **no** permit.

Correct order: `await gate.WaitAsync(token)`, then `try`, then `gate.Release()` in `finally`.

Incorrect order: `WaitAsync` inside `try`. A cancelled wait still runs `finally`, which releases a permit that was never taken. This can allow too many callers, or throw `SemaphoreFullException`. The demo does not run this incorrect code.

### Queue time vs. carrier time

In this module, the two-second timeout starts **after** the permit is acquired. It measures only the carrier operation. A request can wait 2.5 seconds in the queue and still succeed.

A production system often also needs:

- An **end-to-end deadline** for the whole request, including queue time and all steps
- A separate **limit on queue waiting**

**Timeout budget** — Give each step less time than the total that remains. For example, if the caller waits five seconds, queue time plus carrier time plus response work must fit inside five seconds.

### Partial failures and unexpected exceptions

An **expected** failure, such as HTTP 503 or a timeout, becomes a business result for that item. An **unexpected** exception, such as a programming error, must propagate. Do not catch `Exception` to hide it.

A task can be `RanToCompletion` and still contain a failed business result. A **faulted** task ended with an exception.

| Tasks given to `Task.WhenAll` | Combined task |
|---|---|
| All successful | RanToCompletion |
| Success and cancellation | Canceled |
| Success and failure (faulted) | Faulted |
| Failure (faulted) and cancellation | Faulted |

Here, "failure" means a faulted task. A task that returns a failure **result** counts as successful.

### Source code

- [CancellationAndTimeouts.cs](../demos/M05/CancellationAndTimeouts.cs)
- [CarrierMock.Api](../src/CarrierMock.Api/Program.cs)

### Run the demonstration

Run all commands from the repository root.

Window 1 — mock service:

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
```

Window 2 — demonstration:

```powershell
dotnet run -c Release --file demos/M05/CancellationAndTimeouts.cs
$LASTEXITCODE
```

The run takes a few seconds, plus build time on the first run. Run it once before class. `Ctrl+C` cancels the whole demonstration, and the exit code is not 0.

### Four-minute instructor walkthrough

| Minute | Action |
|---|---|
| 0–1 | Run the demo. Open `CallCarrierAsync`. Show the two sources, the linked token and the `catch` filter. |
| 1–2 | Scenario 01: compare task status with business result. |
| 2–3 | Scenarios 02 and 03: open `CallWithGateAsync`. Ask where the permit is taken and released. Show the permit counts. |
| 3–4 | Scenario 04: compare queue time with carrier time. Ask what would happen if the timeout started before `WaitAsync`. |

### Expected observations

| Scenario | Observation | Carrier calls | Final permits |
|---|---|---:|---:|
| 01 Partial failure | Success (about 500 ms), `CarrierUnavailable` (about 500 ms), `Timeout` (about 2,000 ms). The combined task is `RanToCompletion`. | 3 | — |
| 02 Cancel during HTTP | `TaskCanceledException`, classified as caller cancellation. The mock becomes idle. | 1 | 1 |
| 03 Cancel while waiting | `OperationCanceledException`. No HTTP call. Count stays 0 while the controller holds the permit. | 0 | 1 |
| 04 Timeout boundary | Queue about 2,500 ms, carrier about 500 ms, total about 3,000 ms. Success. | 1 | 1 |

Times differ between computers. The program checks outcomes, call counts and permit counts.

### Discussion questions

Question numbers match the instructor answer key.

**In-Class Discussion**

- **Q7** — How can we identify the cancellation source?
- **Q12** — Why should a carrier operation timeout start after semaphore acquisition in this lab?

**Self-Study and Additional Discussion**

- **Q1** — Does cancellation automatically stop a running thread?
- **Q2** — What is the difference between `CancellationToken` and `CancellationTokenSource`?
- **Q3** — Why should a method accept `CancellationToken` instead of `CancellationTokenSource`?
- **Q4** — What happens when a downstream method ignores cancellation?
- **Q5** — Why do we need linked cancellation tokens?
- **Q6** — Why can cancellation and timeout produce similar exceptions?
- **Q8** — Should a carrier timeout cancel the entire batch?
- **Q9** — Should client cancellation stop the entire batch?
- **Q10** — What happens if cancellation occurs while waiting for a semaphore permit?
- **Q11** — Why must `WaitAsync` execute before the protected `try`/`finally` block?
- **Q13** — Does cancelling an HTTP request guarantee that the remote service stops processing it?
- **Q14** — Can `Task.WhenAll` complete successfully when one business operation returns a failure result?
- **Q15** — What happens when `Task.WhenAll` receives both faulted and cancelled tasks?
- **Q16** — Why is an end-to-end deadline different from a per-operation timeout?
- **Q17** — What happens to an already completed database transaction when its caller cancels?

### Instructor answer key

1. **No.** Cancellation is cooperative. The code must observe the token.
2. The source owns the decision to cancel. The token communicates it.
3. The method only needs to observe the signal. With a token, it cannot cancel work that belongs to its caller.
4. It continues. The caller may have to wait, and resources stay in use.
5. To react to more than one reason, such as the caller or a timeout, with one token.
6. Both use the same cancellation mechanism. Both raise `OperationCanceledException` or `TaskCanceledException`.
7. Check the original tokens or sources. In this lab, check the caller first.
8. **No.** It produces an individual `Timeout` result. Other carriers continue.
9. **Yes.** Nobody needs the results. Pass the caller token to every item.
10. The wait ends with an exception. No permit is taken, so none must be released.
11. Only a successful wait gives a permit. `finally` must release only what was acquired.
12. The lab timeout describes carrier time. Queue time is a separate measurement.
13. **No.** The remote service may not notice, or may ignore it. Work may continue and have side effects.
14. **Yes.** The task succeeds and returns a failure result.
15. The combined task is **faulted**. Faulted takes precedence over cancelled.
16. The deadline covers the whole request. A per-operation timeout covers one step. Several steps within their limits can still exceed the deadline.
17. It stays committed. Cancellation is not rollback. Correct it with a separate business action if necessary.

### L5 Staff Engineer considerations

- **Observability** — Count caller cancellations, timeouts and downstream failures separately. Record queue time and carrier time.
- **Ownership** — The code that creates a `CancellationTokenSource` decides when to cancel and disposes it.
- **Side effects** — After a timeout on a write operation, the result is unknown. Design for idempotency before you repeat it.

### Optional instructor reading

- This demo uses a dedicated timeout source and a linked source that joins it with the caller token.
- The current batch endpoints in [TrackingEndpoints.cs](../src/ShipmentTracking.Api/TrackingEndpoints.cs) use the same pattern.
- The educational [M02 endpoints](../src/ShipmentTracking.Api/M02Endpoints.cs) are different. They use one source, linked to the request token, and call `CancelAfter` on it.
- Both patterns can classify correctly if the code checks the caller token.
- `HttpClient.Timeout` also raises `TaskCanceledException`, with an inner `TimeoutException`. This demo disables it to keep one timeout owner.
- A cancelled database commit can leave the outcome unknown to the client. Verify the state instead of assuming rollback.
- Retry policies and distributed cancellation are outside this course day.

## LAB01 — Concurrent Shipment Tracking API (35 minutes)

LAB01 combines M01–M05 in `ShipmentTracking.Api`.

- [Lab guide](LAB01/README.md)
- [Batch endpoints](../src/ShipmentTracking.Api/TrackingEndpoints.cs)
- [Validation script](LAB01/Validate-Lab01.ps1)
