# Day 2 — CPU parallelism and thread safety

## M06 — Threads and Task Scheduling

### Learning objectives

After this module, you can:

- Tell a process, a thread and a task apart.
- Explain where direct calls and `Task.Run` calls execute.
- Explain why ThreadPool workers are reused.
- Explain why more scheduled tasks do not give more CPU capacity.

### Teaching plan (15 minutes)

| Minutes | Topic |
|---|---|
| 2 | I/O-bound vs. CPU-bound transition |
| 3 | OS threads, tasks and the ThreadPool |
| 3 | Task scheduling and `Task.Run` |
| 2 | CPU resources and oversubscription |
| 4 | Instructor demonstration |
| 1 | L5 discussion |

### Business scenario

The logistics system finds the cheapest route for each shipment. It compares every shipment with 2,000 routes. There is no database or network wait. The CPU does all the work.

The team asks two questions: "Which thread does this work?" and "Does more scheduling make it faster?"

### Connection to Day 1

Day 1 was about **waiting**. While an HTTP call waits, async code needs no thread. See [M02](day-01.md).

Day 2 starts with **calculating**. A calculation needs a thread and a processor for its whole duration. `async` and `await` do not remove this cost.

| | I/O-bound (Day 1) | CPU-bound (today) |
|---|---|---|
| The work mostly | Waits | Calculates |
| Thread during the work | Not needed while waiting | Busy |
| Typical limit | Remote service, connections | Processors |

### Prerequisites

- Day 1
- .NET 10 SDK and Windows PowerShell 5.1 or later
- No API and no open port

### Process vs. Thread vs. Task

| | What it is | Notes |
|---|---|---|
| Process | A running program | Has its own memory. Contains one or more threads. |
| Thread | A path of execution that the OS schedules | Executes instructions. Has its own stack. |
| Task | An object that represents an operation | Has a status and a result or an error. It is not a thread. |

A thread is created, becomes ready, runs, may block or wait, and ends. Creating and ending threads has a cost.

### ThreadPool from a CPU view

- The ThreadPool keeps **worker threads** and reuses them for many short work items.
- Work items wait in queues until a worker is free. A queued task does not always start at once.
- The number of workers is **dynamic**. The runtime can add or remove workers.
- A CPU-bound work item keeps its worker busy until it finishes.

### TaskScheduler vs. OS scheduler

| Scheduler | Decides |
|---|---|
| .NET `TaskScheduler` | How a task is queued and which thread runs it. The default one uses the ThreadPool. |
| Operating system | Which ready thread runs on which logical processor, and for how long. |

A task gets a worker from .NET. A worker gets processor time from the OS.

### Task.Run behavior

- `Task.Run` queues the delegate to `TaskScheduler.Default`, which uses the ThreadPool.
- It does not always create a new thread.
- It does not make the calculation faster.
- `await` can continue on the same worker or on another worker. If the task is already complete, the code continues on the current thread.

```mermaid
flowchart LR
    C[Caller thread] -->|Task.Run| Q[ThreadPool queue]
    Q --> W[Free worker thread]
    W --> P[CPU: price shipments]
    P --> T[Task completed]
    T --> K[Code after await]
    OS[OS scheduler] -.gives processor time.-> W
```

### Processors and `Environment.ProcessorCount`

- A **physical core** is a hardware unit that executes instructions.
- A **logical processor** is what the OS can schedule on. One core can provide two logical processors.
- `Environment.ProcessorCount` is the number of processors **available to the current process**. Process affinity or a container CPU limit can make it smaller than the number in the machine.

It is not the physical core count.

### Thread reuse, context switching and oversubscription

- **Thread reuse** — One worker runs several work items, one after another. This avoids the cost of new threads.
- **Context switching** — The OS stops one thread, saves its state and runs another thread. It takes time, and the new thread may find its data is no longer in the CPU cache.
- **Oversubscription** — More threads want to calculate than the processors can run. They take turns. The total capacity stays the same, and the extra switching adds overhead.

More queued tasks are not the same as more running threads. Tasks in a queue do not cause context switching.

### `Task.Run`: desktop vs. ASP.NET Core

| Application | Effect of `Task.Run` for CPU work |
|---|---|
| Desktop UI | Moves the work off the UI thread. The window stays responsive. |
| ASP.NET Core request | Moves the work from one ThreadPool worker to another. The CPU cost stays, and there is scheduling overhead. |

Use native async I/O methods directly. Do not wrap an async HTTP call in `Task.Run`.

### Demonstration

Source: [ThreadsAndScheduling.cs](../demos/M06/ThreadsAndScheduling.cs). It uses the pricing code in [Pricing.cs](../src/ShipmentPricing.Core/Pricing.cs).

From the repository root:

```powershell
dotnet run -c Release --file demos/M06/ThreadsAndScheduling.cs
$LASTEXITCODE
```

Exit code `0` means that all checks passed.

Each work item prices 500 shipments against 2,000 routes. The data uses a fixed seed and is prepared before the observed work.

### Four-minute instructor walkthrough

Run the demo **before** you start talking. The first run compiles the file. See [slow startup](../README.md#troubleshooting-slow-dotnet-startup-optional).

| Minute | Show | Say |
|---|---|---|
| 1 | `Price` and scenario 01 | "A direct call stays on the caller's thread." |
| 2 | Scenario 02 | "`Task.Run` sends the same work to a ThreadPool worker. The result is identical." |
| 3 | Scenario 03 and the table | "Twelve tasks. Each returns its own result. No shared list." |
| 4 | Summary lines and checks | "Thread IDs show where code ran. They do not show how much ran at the same time." |

### Expected observations

Sample from one computer with 12 logical processors:

```text
Logical processors available to this process: 12
Initial thread: 2, ThreadPool thread: False

01 Direct execution
  Caller thread 2, work thread 2, ThreadPool: False
  Shipments 500, checksum 199903.537

02 Task.Run
  Caller thread before scheduling: 2
  Worker thread: 4, ThreadPool: True
  Continuation thread after await: 4
  Shipments 500, checksum 199903.537
```

| Always expected | Can differ between runs and computers |
|---|---|
| Direct call uses the caller's thread | Thread ID numbers |
| `Task.Run` work uses a ThreadPool thread | Continuation thread |
| Direct and `Task.Run` results are equal | Processor count |
| 12 of 12 work items complete | Number of distinct workers |
| 6,000 results match the sequential reference | Whether workers are reused |

Notes:

- The initial thread is not a ThreadPool thread here because this is the start of a console application. A direct call from a request handler would run on a ThreadPool thread.
- The initial thread ID is not always `1`.
- On the sample computer, the 12 work items of scenario 03 used 12 different workers. The demo also reports when a worker from scenario 02 is used again. A computer with fewer processors is likely to show reuse inside scenario 03.
- The checksum is the sum of the costs. It is easy to compare on screen. The checks compare every result.

### Discussion questions

**In-Class Discussion**

- **Q1** — If a machine has eight logical processors, what happens when we schedule 100 CPU-bound tasks?
- **Q2** — Why does wrapping CPU-intensive ASP.NET Core code inside `Task.Run` fail to create additional CPU capacity?

**Self-Study and Additional Discussion**

- **Q3** — Does every `Task` require a dedicated thread?
- **Q4** — Does `Task.Run` always create a new thread?
- **Q5** — Does `Task.Run` guarantee immediate execution?
- **Q6** — Can multiple tasks execute on the same worker thread at different times?
- **Q7** — Does `Environment.ProcessorCount` represent physical CPU cores?
- **Q8** — What is context switching?
- **Q9** — What is oversubscription?
- **Q10** — Do different managed thread IDs prove that operations executed simultaneously?
- **Q11** — Why can `Task.Run` improve desktop UI responsiveness?
- **Q12** — Why should we avoid wrapping native asynchronous HTTP operations inside `Task.Run`?

### Instructor answer key

1. The tasks are queued. ThreadPool workers take them as they become free. At most eight threads can execute instructions at the same instant, and the machine also runs other threads. The rest wait in a queue or wait for the OS. The ThreadPool can add workers, but this adds no processors. Too many runnable CPU-bound workers add scheduling overhead.
2. ASP.NET Core normally runs application code on ThreadPool workers already. `Task.Run` queues the work to the same pool. The same processors do the same calculation, plus some scheduling cost. It does not automatically improve server throughput.
3. No. A task represents an operation. A thread executes instructions. An async I/O task can be incomplete with no thread working for it.
4. No. It normally schedules work on the default ThreadPool scheduler, which reuses workers.
5. No. A queued task may wait until a worker is free, and the worker may wait for a processor.
6. Yes. Worker reuse is normal. The ThreadPool thread count is dynamic.
7. No. It is the number of processors available to the current process. It counts logical processors, and limits can reduce it.
8. The operating system stops one thread, saves its state and runs another thread on that processor.
9. More runnable CPU-bound threads than the processors can run. The threads take turns. There is no extra capacity.
10. No. One thread can finish before another starts. A managed thread ID also does not identify a CPU core. Distinct worker IDs do not measure simultaneous CPU execution.
11. The calculation leaves the UI thread, so the UI thread can handle input and drawing. This is responsiveness for one user. Server scalability is a different engineering problem.
12. The HTTP method already returns a task and needs no thread while waiting. `Task.Run` adds a queued work item with no benefit.

### L5 Staff Engineer considerations

- Start from the limit. CPU-bound work is limited by processors, not by the number of tasks.
- In a server, CPU work for one request competes with all other requests. Think about request latency, not only batch time.
- A container CPU limit changes what "the machine" means. Check `Environment.ProcessorCount` where the code really runs.
- Measure before you decide. One run with `Stopwatch` is an observation, not a benchmark.
- Long calculations may belong in a separate worker process. This is a design decision about capacity and isolation.

**L5 question (1 minute):** A pricing endpoint becomes slow under load. Which measurements do you need before you change the scheduling code?

### Optional instructor reading

- Each worker has a local queue. There is also a global queue. An idle worker can take work from another worker's local queue.
- The runtime adjusts the number of workers from observed throughput. Above the configured minimum, it may add workers slowly.
- `Task.Run` uses `DenyChildAttach` and unwraps delegates that return a task. `Task.Factory.StartNew` has different defaults.
- A managed thread ID is a .NET identifier. It is not an OS thread ID and not a processor number.
- The demo does not change ThreadPool settings or processor affinity.

## M07 — Synchronization and Shared State

### Learning objectives

After this module, you can:

- Find shared mutable state and explain a race condition.
- Explain why `counter++` can lose updates.
- Choose between `Interlocked`, `lock` and designs that share nothing.
- Keep related fields consistent.

### Teaching plan (25 minutes)

| Minutes | Topic |
|---|---|
| 4 | Shared mutable state and race conditions |
| 4 | Atomicity and read-modify-write |
| 4 | `Interlocked` |
| 4 | `lock` and `System.Threading.Lock` |
| 2 | Lock contention |
| 5 | Instructor demonstration |
| 2 | L5 engineering discussion |

### Business scenario

A logistics system processes shipments on several workers. The dashboard shows the number of completed shipments and their total cost. The numbers must be correct, even when many workers finish at the same time.

### Prerequisites

- [M06](#m06--threads-and-task-scheduling): `Task.Run`, ThreadPool workers and OS scheduling
- .NET 10 SDK and Windows PowerShell 5.1 or later
- No API and no open port

### Shared mutable state and race conditions

**Shared mutable state** is data that more than one thread can reach and that at least one of them changes.

A **race condition** means that correctness depends on the timing of the threads. The order of their steps is the **interleaving**. Some interleavings give a correct result and some do not.

M06 showed that the OS decides when each worker runs. It can stop a thread between any two steps.

### Lost updates and read-modify-write

`counter++` is one line of C#, but it is a **read-modify-write** operation: read the value, add one, write the value. Another thread can run between these steps.

```mermaid
sequenceDiagram
    participant A as Worker A
    participant C as Counter
    participant B as Worker B
    Note over C: value 100
    A->>C: read
    C-->>A: 100
    B->>C: read
    C-->>B: 100
    A->>C: write 101
    B->>C: write 101
    Note over C: value 101, expected 102
```

This is a **lost update**. Two increments happened, but the counter grew by one.

### Atomicity

An **atomic** operation happens as one step. Other threads see the state before it or after it, never in the middle.

| Operation | Atomic? |
|---|---|
| Read or write of an aligned `int` or object reference | Yes |
| Read or write of a `decimal` or a large struct | No |
| `counter++`, `total += cost` | No |
| `Interlocked.Increment(ref counter)` | Yes |

An atomic read and an atomic write do not make the pair of them atomic.

`volatile` controls how reads and writes can be reordered and seen. It does **not** make `counter++` atomic.

### Interlocked

`System.Threading.Interlocked` gives atomic operations on one variable.

| Method | Use |
|---|---|
| `Increment`, `Decrement` | Add or subtract one |
| `Add` | Add a value |
| `Exchange` | Write a new value and get the old one |
| `CompareExchange` | Write only if the value is still the expected one |

Two `Interlocked` calls are **two** atomic operations, not one transaction. Another thread can see the state between them.

### lock and System.Threading.Lock

A `lock` lets one thread at a time run a **critical section**.

| | Traditional lock | .NET 9 and later |
|---|---|---|
| Lock object | `private readonly object _sync = new();` | `private readonly Lock _sync = new();` |
| What the compiler uses | `Monitor.Enter` and `Monitor.Exit` | `Lock.EnterScope()`, disposed at the end of the block |

You write `lock (_sync)` in both cases. The compiler chooses the `System.Threading.Lock` path only when the expression has the static type `Lock`. If you cast it to `object`, it uses `Monitor` on that object, which does not work together with `Lock` code. The compiler warns about this.

Rules:

- **Dedicated and private** — Do not lock on `this`, strings, `Type` objects or public objects. Other code could take the same lock.
- **Short** — Protect only the shared state. Do slow work, such as I/O or logging, outside.
- **Same policy everywhere** — Every read and write of the protected data must use the same lock. One access without it breaks the protection.
- **No `await` inside** — The compiler rejects it. A lock belongs to a thread, and the code after `await` can run on another thread. For asynchronous waiting, use `SemaphoreSlim.WaitAsync`.

### Related fields

The shipment count and the total cost must match each other. Two atomic operations cannot promise that. A reader could see the new count with the old total. Use one lock for both updates **and** for reading both values.

`CarrierCallMetrics` from Day 1 does this. Its started, active and peak counters change together under one `Lock`. The peak depends on the active count. See [CarrierCallMetrics.cs](../src/ShipmentTracking.Api/CarrierCallMetrics.cs).

### Lock contention

**Contention** happens when a thread wants a lock that another thread holds. The waiting thread may spin for a short time and then block. A blocked ThreadPool worker cannot do other work. Long critical sections and many competing threads reduce throughput.

Do not say that `Interlocked` is always faster than `lock`. Both have a cost when many threads use the same data. Measure your own case.

### Decision matrix

| Choice | Use it when | Limits |
|---|---|---|
| `Interlocked` | One variable, one simple operation | Not for several related fields |
| `lock` | Several steps or fields must stay consistent | Blocks waiting threads. No `await` inside. |
| `SemaphoreSlim` | You need `await` inside the protected work, or a limit above one | No ownership check. Release in `finally`. |
| Indexed result storage | One writer for each array index | Read the results after all writers finish |
| Local state and reduction | Each worker can calculate its own part | You must combine the parts at the end |

The best synchronization is often **no sharing**:

- [LAB01](../labs/LAB01/README.md) stores each result at its own index in a preallocated array. See [TrackingEndpoints.cs](../src/ShipmentTracking.Api/TrackingEndpoints.cs). A `List<T>` is not safe for concurrent `Add` calls.
- In M06, each task returned its own result.
- LAB02 will price shipments in parallel. Store each price at its index, and count completed shipments with `Interlocked`.

### Demonstration

Source: [SynchronizationAndSharedState.cs](../demos/M07/SynchronizationAndSharedState.cs).

From the repository root:

```powershell
dotnet run -c Release --file demos/M07/SynchronizationAndSharedState.cs
$LASTEXITCODE
```

Exit code `0` means that all deterministic checks passed. Scenario 01 is only an observation. It never changes the exit code by its result.

### Five-minute instructor walkthrough

Run the demo **before** you start talking. See [slow startup](../README.md#troubleshooting-slow-dotnet-startup-optional).

| Minute | Show | Say |
|---|---|---|
| 1 | Scenario 01 and its row | "Eight workers, one variable, no protection. Predict the number." |
| 2 | Scenario 02 | "Both read 100. Both write 101. We made this interleaving happen on purpose." |
| 3 | Scenario 03 | "One atomic operation for each increment. The count is exact." |
| 4 | Scenario 04 and `ShipmentSummary` | "The counter needs one line in the lock. Count and total need the same lock." |
| 5 | Validation checks | "Scenario 01 may pass by chance. The others must always pass." |

The demo uses `TaskCompletionSource` in scenario 02 only to control the order. It is not the topic.

### Expected observations

Sample from one computer with 12 logical processors:

```text
Scenario                  | Expected |   Actual | Lost updates | Status
--------------------------|----------|----------|--------------|---------------------
01 Unsafe counter         |   800000 |   248930 |       551070 | RACE OBSERVED
02 Controlled lost update |      102 |      101 |            1 | EXPECTED LOST UPDATE
03 Interlocked            |   800000 |   800000 |            0 | PASS
04 System.Threading.Lock  |   800000 |   800000 |            0 | PASS
```

- The number in row 01 changes between runs and computers.
- Row 01 can show `800000` and `NOT OBSERVED`. This does not make the code correct. On the sample computer, this happened in all three runs when the process was limited to one processor.
- Rows 02 to 04 and the related-fields result (8,000 shipments, total 84000.00) must be the same every time.

### Discussion questions

**In-Class Discussion**

- **Q1** — If an unsynchronized counter produces the correct result ten times, is the implementation thread-safe?
- **Q2** — If `Interlocked` protects a counter, why might we still need a lock?

**Self-Study and Additional Discussion**

- **Q3** — Why is `counter++` not an atomic operation?
- **Q4** — Can a race condition occur on a single-core machine?
- **Q5** — What is a lost update?
- **Q6** — Does `volatile` make `counter++` atomic?
- **Q7** — When should we use `Interlocked.Increment`?
- **Q8** — Why should a lock object be private?
- **Q9** — What happens when many threads compete for the same lock?
- **Q10** — Why should critical sections remain short?
- **Q11** — Why is `await` not allowed inside `lock`?
- **Q12** — Can two atomic operations protect a business invariant involving multiple fields?
- **Q13** — When is a preallocated array better than a shared `List<T>`?
- **Q14** — How can local aggregation reduce shared state?

### Instructor answer key

1. No. A successful run does not prove thread safety. The failing interleaving did not happen, or its effect was not seen. Correctness must come from the design.
2. `Interlocked` protects one operation on one variable. Several related fields, or a check followed by an update, need a lock.
3. It reads, adds and writes. Another thread can run between these steps.
4. Yes. The OS can stop a thread between the steps and run another one. A race does not need two threads executing at the same instant. It may only be less frequent.
5. A write that is based on an old value replaces another thread's write.
6. No. `volatile` affects ordering and visibility, not the atomicity of a read-modify-write.
7. When one counter must be increased atomically and no other state must change with it.
8. So that only your code can take it. Otherwise other code can block you, or cause a deadlock.
9. Only one enters. The others spin or block. Throughput can fall, and blocked waiters can occupy ThreadPool workers.
10. Others wait for the whole time that you hold the lock.
11. The lock is owned by a thread, and the continuation can run on another thread. The compiler reports an error. `SemaphoreSlim.WaitAsync` supports asynchronous waiting.
12. No. Each one is atomic, but the pair is not. Other threads can see the state between them. Readers of several fields also need synchronization.
13. When the number of items is known and each writer owns one index. It needs no lock and keeps input order. A `List<T>` is not safe for concurrent writes.
14. Each worker adds to its own local value. The workers combine the values at the end. They use shared state rarely or not at all, so there is less contention.

### L5 Staff Engineer considerations

- Decide who owns each piece of data before you choose a primitive.
- Write down the invariant, for example "count and total describe the same shipments". Then protect the invariant, not single fields.
- A `lock`, `Interlocked` and `SemaphoreSlim` protect **one process only**. Several service instances need a different mechanism, such as a database transaction.
- Correct results in tests do not prove the absence of races. Review shared state in code.
- Measure contention before you replace a simple lock with more complex code.

**L5 question (2 minutes):** The dashboard counter runs in three instances of the service. Which guarantee does `Interlocked` still give, and where should the total live?

### Optional instructor reading

- `Lock` is reentrant: the owner thread can enter it again. It must exit the same number of times.
- `SemaphoreSlim` is not reentrant and has no owner. A second `WaitAsync` on a one-permit semaphore by the same flow waits for itself.
- `CompareExchange` can build other atomic updates in a retry loop: read, calculate, write only if unchanged, otherwise try again.
- Entering and leaving a lock also orders memory operations. Completing a task and awaiting it does the same. This is why results written before a task completes are visible after the `await`.
- On 32-bit platforms, a plain read of a `long` is not atomic. Use `Interlocked.Read`.
- The JIT can keep a value in a register or reorder memory operations. Do not reason about unsynchronized code from the C# line order alone.
