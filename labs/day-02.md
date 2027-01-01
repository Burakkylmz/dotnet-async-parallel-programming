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
- [LAB02](LAB02/README.md) prices shipments in parallel and stores each price at its index. A separate exercise counts completed shipments with `Interlocked`.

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

## M08 — CPU Parallelism

### Learning objectives

After this module, you can:

- Price shipments in parallel with `Parallel.For`, `Parallel.ForEach` and PLINQ.
- Keep results complete, correct and in input order.
- Explain degree of parallelism, overhead, speedup and efficiency.
- Use Amdahl's Law to set realistic expectations.

### Teaching plan (25 minutes)

| Minutes | Topic |
|---|---|
| 3 | Data parallelism and work partitioning |
| 5 | `Parallel.For` and `Parallel.ForEach` |
| 4 | PLINQ |
| 3 | Degree of parallelism and overhead |
| 3 | Speedup, efficiency and Amdahl's Law |
| 5 | Instructor demonstration |
| 2 | L5 engineering discussion |

### Business scenario

A logistics system must find the cheapest route for 2,000 shipments. Each shipment is compared with 2,000 routes. The business rules stay the same. The team wants a shorter batch time without changing any result.

### Prerequisites

- [M06](#m06--threads-and-task-scheduling) and [M07](#m07--synchronization-and-shared-state)
- .NET 10 SDK and Windows PowerShell 5.1 or later
- No API and no open port

### Connection to M06 and M07

M06 showed that CPU work needs processors, and that more tasks do not add capacity. M07 showed that shared writes need protection, and that the best option is often no sharing. M08 uses both ideas: split the data, use a limited number of workers, and give each result its own place.

### Data parallelism

**Data parallelism** means that the same operation runs on different parts of the data at the same time.

Shipment pricing fits well:

- Each price depends only on one shipment and the routes.
- The routes are only read.
- The work is CPU-bound, with no waiting.

The library splits the input into parts. This is **partitioning**. Some items take longer than others. **Load balancing** gives more parts to workers that finish early. Poor balance means that one worker is still busy while the others wait.

```mermaid
flowchart LR
    I[Shipments 0..1999] --> P[Partitioner]
    P --> W1[Worker: some indexes]
    P --> W2[Worker: other indexes]
    P --> W3[Worker: other indexes]
    W1 --> R[Result array: one slot per input index]
    W2 --> R
    W3 --> R
    R --> C[Read after the loop completes]
```

### Parallel.For and Parallel.ForEach

| | `Parallel.For` | `Parallel.ForEach` |
|---|---|---|
| Input | A range of indexes | A collection |
| Position of an item | The loop index | Use the overload that gives the index |
| Typical use | Arrays and indexed output | Any `IEnumerable<T>` |

Both calls block the caller until all items are done. Both put exceptions from the body into an `AggregateException`.

Each iteration writes only `results[index]`. Each slot has one writer, so there is no lock and no `Interlocked`. This gives input order, although execution order is not fixed.

### Parallel.ForEach vs. Parallel.ForEachAsync

| | `Parallel.ForEach` | `Parallel.ForEachAsync` |
|---|---|---|
| Body | Synchronous | Asynchronous (`ValueTask`) |
| Use for | CPU-bound work | Asynchronous I/O with a limit, as in [M04](day-01.md) |

**The `async void` risk** — If you pass an `async` lambda to a synchronous `Parallel.ForEach` overload, it becomes `async void`. The loop does not wait for the work after the first incomplete `await`. It can report success too early, the limit does not apply to that work, and an exception can stop the process.

### PLINQ

PLINQ runs a LINQ query in parallel.

| Method | Meaning |
|---|---|
| `AsParallel()` | Make the query a parallel query. |
| `AsOrdered()` | Keep the source order in the results. |
| `WithDegreeOfParallelism(n)` | Use at most `n` concurrent tasks. |
| `ToArray()` | Execute the query and collect all results. |

- PLINQ does **not** keep source order by default. `AsOrdered` keeps it. This can add cost, because results may need buffering and merging.
- A query uses **deferred execution**. Nothing runs until you enumerate or materialize it. If you stop the timer before `ToArray()`, you measure only the query setup.
- PLINQ may decide to run some queries sequentially.

### Degree of parallelism and overhead

`MaxDegreeOfParallelism` is an **upper limit**. It is not an exact thread count, and it does not reserve processors.

Parallel execution has costs: partitioning, scheduling, waiting for the last worker and merging results. If each item is very small, these costs can be larger than the benefit. Then the parallel version is **slower**.

**Local state and reduction** — For a total, such as the cost of all shipments, let each worker keep a local subtotal. Combine the subtotals at the end. `Parallel.For` has an overload with local state. This avoids one shared update for each item.

### Speedup, efficiency and Amdahl's Law

Speedup:

$$
S = \frac{T_{sequential}}{T_{parallel}}
$$

Efficiency, where `P` is the number of processing resources that you assume:

$$
E = \frac{S}{P}
$$

Here `P` is often the configured degree of parallelism. This is an assumption. The configuration is a limit, not a measurement of processor use. Also, logical processors are not equal to physical cores.

Amdahl's Law, where `f` is the parallel part of the work:

$$
S(P) = \frac{1}{(1 - f) + \frac{f}{P}}
$$

With `f = 0.9` (90% parallel, 10% sequential):

| P | 1 | 2 | 4 | 8 | 16 | Without limit |
|---|---|---|---|---|---|---|
| Theoretical speedup | 1.00x | 1.82x | 3.08x | 4.71x | 6.40x | 10x |

The model assumes a fixed workload. It ignores the extra costs of parallel execution. The 90% is an example, not a measured value for this demo.

### Decision matrix

| Need | Choose |
|---|---|
| CPU work over indexes, results by position | `Parallel.For` |
| CPU work over a collection | `Parallel.ForEach` |
| A query with filtering or projection over in-memory data | PLINQ |
| Asynchronous I/O with a limit | `Parallel.ForEachAsync` or `SemaphoreSlim` |
| Small or cheap workload | A sequential loop |

### Demonstration

Source: [CpuParallelism.cs](../demos/M08/CpuParallelism.cs). It uses [Pricing.cs](../src/ShipmentPricing.Core/Pricing.cs).

From the repository root:

```powershell
dotnet run -c Release --file demos/M08/CpuParallelism.cs
$LASTEXITCODE
```

Exit code `0` means that all results are equal to the sequential reference. Speed never changes the exit code.

The demo runs each implementation three times for warm-up and three times with a timer. It shows the median. The first implementation changes in each round. Data preparation, output, checks and process startup are not measured.

### Five-minute instructor walkthrough

Run the demo **before** you start talking. See [slow startup](../README.md#troubleshooting-slow-dotnet-startup-optional).

| Minute | Show | Say |
|---|---|---|
| 1 | Data setup and the reference | "Same data and same algorithm. The sequential result is the truth." |
| 2 | `RunParallelFor` and `RunParallelForEach` | "One writer for each slot. No lock." |
| 3 | `RunPlinq` | "`AsOrdered` keeps the order. `ToArray` runs the query." |
| 4 | `Validate` and the measured loop | "Check every record. Do not time the check." |
| 5 | The table | "Predict first. Why is a limit of four not exactly 4x?" |

### Expected observations

Always expected: 2,000 results, the same route and cost for each shipment, input order, and `PASS` in every row.

Not guaranteed: the times, the speedup values and which implementation is fastest.

Sample results, specific to one computer (12 logical processors, degree 4, three separate runs):

| Implementation | Median ms | Speedup |
|---|---|---|
| Sequential | 101–116 | 1.00x |
| `Parallel.For` | 31–35 | 3.24–3.33x |
| `Parallel.ForEach` | 33–37 | 3.07–3.29x |
| PLINQ (ordered) | 34–36 | 3.01–3.21x |

In eight runs on the same computer, speedup varied from about 2.5x to 3.6x. The differences between the three parallel rows are inside this variation. They do not show that one API is faster.

### Discussion questions

**In-Class Discussion**

- **Q1** — If a machine has 12 logical processors, why might a degree of parallelism of four provide better results?
- **Q2** — If a parallel implementation is faster in a console application, should we use the same configuration inside an ASP.NET Core endpoint?

**Self-Study and Additional Discussion**

- **Q3** — What makes shipment pricing suitable for data parallelism?
- **Q4** — When should we choose `Parallel.For` instead of `Parallel.ForEach`?
- **Q5** — Why is an async lambda dangerous inside a synchronous `Parallel.ForEach` overload?
- **Q6** — Does `MaxDegreeOfParallelism` specify an exact thread count?
- **Q7** — Does PLINQ preserve input order automatically?
- **Q8** — Why can `AsOrdered` introduce additional overhead?
- **Q9** — Why must a PLINQ query be materialized inside the measurement boundary?
- **Q10** — Why can parallel execution be slower than sequential execution?
- **Q11** — How does load imbalance affect completion time?
- **Q12** — How can local aggregation reduce contention?
- **Q13** — Does 4x speedup on eight processing resources mean that CPU utilization is exactly 50%?
- **Q14** — What limits speedup according to Amdahl's Law?
- **Q15** — What happens when 100 simultaneous ASP.NET Core requests each start their own parallel loop?

### Instructor answer key

1. It may leave processors for other work, reduce contention for caches and memory, and reduce switching. Logical processors can share a physical core. It is not a rule. A higher degree may also be faster, so measure.
2. Not without testing. A server runs many requests at the same time, and they share the processors. Each request with four workers can raise latency for the others. Measure under realistic load.
3. The items are independent, the shared data is read-only, and the work is CPU-bound.
4. `Parallel.For` for index ranges and indexed access. `Parallel.ForEach` for collections.
5. The lambda becomes `async void`. The loop does not await it, and exceptions are not handled by the loop. Use `Parallel.ForEachAsync` for asynchronous bodies.
6. No. It is an upper limit on concurrent operations. The runtime can use fewer, and different threads over time.
7. No. Use `AsOrdered` when the order matters.
8. Results that finish early may wait for earlier ones, and the merge must restore the order.
9. The query is deferred. Without materialization, the timer does not include the calculation.
10. Partitioning, scheduling, synchronization and merging have costs. Small items, shared state or a busy machine can make these costs larger than the gain.
11. The batch ends when the last worker ends. Idle workers lower efficiency.
12. Workers update their own values and combine them at the end, so they rarely touch shared state.
13. No. Efficiency is 50% under the assumption of eight resources. Utilization is a different measurement. Workers can spin, wait for memory or share the machine with other processes.
14. The sequential part. With 10% sequential work, speedup stays below 10x.
15. The loops compete for the same ThreadPool and processors. The total can be hundreds of runnable work items. Latency rises and throughput may fall. A per-request limit does not limit the whole process. Higher parallelism does not guarantee better production throughput.

### L5 Staff Engineer considerations

- Decide the goal first: shorter batch time, higher throughput or lower latency. They can conflict.
- Make correctness checks part of every performance comparison.
- In a server, set a budget for CPU work across all requests, not only inside one loop.
- Large batch work may need a queue and a separate worker service with its own capacity.
- Choose the simplest version that meets the target. Keep the sequential version as a reference.

**L5 question (2 minutes):** The pricing batch must run during business hours on the same servers as the tracking API. What do you measure, and what do you limit?

### Optional instructor reading

- **Caches and memory** — Workers share memory bandwidth and some caches. Writes by different cores to nearby memory can move cache lines between cores (false sharing). These effects can limit speedup.
- **Warm-up** — The .NET JIT can recompile hot code during execution. Early runs can be slower, so the demo warms up more than once.
- **Partitioning** — The default partitioners use different strategies for arrays, lists and other sequences. Custom partitioners are outside this module.
- **Other measurements** — M10 and LAB02 use deeper measurement. BenchmarkDotNet gives more reliable results than one `Stopwatch` demo.

## M09 — Thread Safety and Deadlocks

### Learning objectives

After this module, you can:

- Explain why a thread-safe collection does not make a whole workflow safe.
- Use an atomic dictionary operation to reserve a business key.
- Name the four deadlock conditions.
- Prevent circular wait with one lock order.

### Teaching plan (15 minutes)

| Minutes | Topic |
|---|---|
| 3 | Thread-safe collections |
| 3 | Atomic operations vs. compound operations |
| 3 | Deadlock conditions and lock ordering |
| 4 | Instructor demonstration |
| 2 | L5 engineering discussion |

### Business scenarios

1. Two workers receive the same shipment. Only one shipment label must be created.
2. Two capacity transfers use the same two warehouses in opposite directions. Both must finish.

### Prerequisites

- [M07](#m07--synchronization-and-shared-state): race conditions, atomicity and `lock`
- .NET 10 SDK and Windows PowerShell 5.1 or later
- No API and no open port

M07 protected one shared value or a few related fields. M09 applies the same ideas to collections and to two locks.

### Thread-safe collections

| Type | Order | Typical use |
|---|---|---|
| `ConcurrentDictionary<TKey,TValue>` | No guaranteed order | Find and update values by key |
| `ConcurrentBag<T>` | Unordered | Items that the same threads add and take |
| `ConcurrentQueue<T>` | First in, first out | Work passed from producers to consumers |
| `ConcurrentStack<T>` | Last in, first out | Reuse the newest item first |
| Preallocated array | By index | Known item count, one writer for each index |

[LAB01](../labs/LAB01/README.md) must return results in input order. `ConcurrentBag` cannot promise that. A queue would give completion order, not input order. An array with one slot for each input item is simpler.

### Atomic operations vs. compound operations

| Operation | Atomic meaning |
|---|---|
| `TryAdd` | Add the key only if it is missing |
| `TryGetValue` | Read the value if the key exists |
| `TryUpdate` | Replace the value only if it still equals the expected value |
| `TryRemove` | Remove the key and return the value |

Each call is thread-safe. **Two calls together are not one atomic operation.**

**Check-then-act** is a common race: check a condition, then act on the answer. The answer can be old when you act.

```mermaid
sequenceDiagram
    participant A as Worker A
    participant D as Dictionary
    participant B as Worker B
    A->>D: ContainsKey(SHP-0001)?
    D-->>A: no
    B->>D: ContainsKey(SHP-0001)?
    D-->>B: no
    A->>A: create label
    B->>B: create label
    A->>D: register
    B->>D: register
    Note over D: 1 entry, but 2 labels
```

A thread-safe collection protects **its own data**. It does not know your business rule, such as "one label for each shipment".

The fix in the demo is to **reserve first**: call `TryAdd` before creating the label. Only the caller that gets `true` continues.

Reservation has limits:

- It works in **one process** only. Application replicas do not share it.
- Registration does not prove that the external operation succeeded.
- A failure after reservation needs a recovery decision. Otherwise the key can stay in `Processing`.
- A restart loses in-memory reservations.

### Deadlocks

A **deadlock** happens when threads wait for each other and none can continue. All four **Coffman conditions** must be true:

| Condition | In the warehouse example |
|---|---|
| Mutual exclusion | Only one thread can hold a warehouse lock |
| Hold and wait | A worker keeps one lock while it wants another |
| No preemption | A lock cannot be taken away from its owner |
| Circular wait | A waits for B, and B waits for A |

```mermaid
flowchart LR
    A[Worker A] -->|holds| W1[Warehouse 1 lock]
    A -.wants.-> W2[Warehouse 2 lock]
    B[Worker B] -->|holds| W2
    B -.wants.-> W1
```

### Consistent lock ordering

Give each resource a stable unique ID. Always take the lower ID lock first, for every transfer direction. Then a worker cannot hold a higher lock while it waits for a lower one. A circle cannot form.

This works only for resources whose **every** user follows the same rule. It does not prevent other deadlocks, such as blocking on a task inside a lock.

### Four different problems

| Problem | What happens | Typical sign |
|---|---|---|
| Race condition | Correctness depends on timing | Wrong results, sometimes |
| Deadlock | Threads wait for each other without end | Work stops |
| Lock contention | Threads wait for a busy lock, then continue | Lower throughput |
| ThreadPool starvation | Too few free workers for the queued work | Slow or delayed processing ([M02](day-01.md)) |

### Demonstration

Source: [ThreadSafetyAndDeadlocks.cs](../demos/M09/ThreadSafetyAndDeadlocks.cs).

From the repository root:

```powershell
dotnet run -c Release --file demos/M09/ThreadSafetyAndDeadlocks.cs
$LASTEXITCODE
```

Exit code `0` means that all checks passed.

The demo never creates a real deadlock. In part 2A, each worker holds its first lock and tries the other with `TryEnter`, which does not block. A `Barrier` with a time limit keeps both first locks held until both attempts have finished.

### Four-minute instructor walkthrough

Run the demo **before** you start talking. See [slow startup](../README.md#troubleshooting-slow-dotnet-startup-optional).

| Minute | Show | Say |
|---|---|---|
| 1 | `RunCheckThenActAsync` and row A | "The dictionary is thread-safe. We still created two labels." |
| 2 | `RunAtomicReservationAsync` and row B | "`TryAdd` decides the owner in one step." |
| 3 | `RunOppositeLockOrdering` and output 2A | "Each holds one lock and needs the other. With `lock`, this could stop forever." |
| 4 | `RunOrderedTransfersAsync` and output 2B | "Both workers take warehouse 1 first. The circle cannot form." |

### Expected observations

These results must be the same in every successful run:

| Part | Expected result |
|---|---|
| 1A check, then act | 1 entry, 2 labels |
| 1B `TryAdd` reservation | 1 entry, 1 label, status `Registered` |
| 2A opposite order | Both hold a first lock. Neither gets the second. Both threads end. |
| 2B consistent order | Warehouse 1 = 110, warehouse 2 = 90, total 200, 2 transfers |

Part 2A shows a **potential** circular dependency. It is not a deadlock that happened.

### Discussion questions

**In-Class Discussion**

- **Q1** — Can a thread-safe collection still produce an incorrect business result?
- **Q2** — Can two individually correct locking operations create a deadlock when combined?

**Self-Study and Additional Discussion**

- **Q3** — Why is `ContainsKey` followed by an update a potential race condition?
- **Q4** — How does `TryAdd` improve the registration workflow?
- **Q5** — Can a `GetOrAdd` value factory execute more than once?
- **Q6** — Why is `ConcurrentBag` unsuitable when input order must be preserved?
- **Q7** — When is a preallocated array simpler than a concurrent collection?
- **Q8** — What are the four necessary deadlock conditions?
- **Q9** — How does consistent lock ordering prevent circular wait?
- **Q10** — What is the difference between lock contention and deadlock?
- **Q11** — Does a thread-safe in-memory dictionary prevent duplicate work across application replicas?
- **Q12** — What happens if a worker fails after successfully reserving a shipment ID?

### Instructor answer key

1. Yes. Each collection operation can be thread-safe while a workflow of several operations is not.
2. Yes. Each method can lock correctly, but if one takes A then B and another takes B then A, they can wait for each other.
3. Another thread can change the dictionary between the check and the update.
4. It checks and inserts in one atomic step, so only one caller owns the key. It does not guarantee exactly-once external effects.
5. Yes. Under contention, several callers can run the factory. Only one value is stored. `AddOrUpdate` delegates can also run more than once.
6. It is unordered. It does not keep any input position.
7. When the item count is known and each writer owns one index. It needs no collection synchronization.
8. Mutual exclusion, hold and wait, no preemption and circular wait.
9. Every worker takes locks in the same order, so the wait relation cannot form a circle between those resources.
10. With contention, the owner releases the lock and waiting threads continue. With deadlock, no thread in the circle can continue.
11. No. Each process has its own dictionary. In-memory synchronization is process-local.
12. The reservation stays until code changes or removes it. The application needs an explicit recovery policy. A blind removal can repeat an external action that already happened.

More points for discussion:

- Cancelling a token does not release a `lock`. A lock does not observe cancellation.
- A thread-owned lock must be released by the thread that owns it. This is also why `await` is not allowed inside `lock`.
- `TryEnter` can show a conflicting acquisition without blocking.

### L5 Staff Engineer considerations

- State the business invariant first, such as "one label for each shipment". Then find where it can be enforced for **all** instances, for example a unique key in a database.
- Design for failure between reservation and completion: status, owner, time and a safe retry rule.
- Avoid holding two locks when you can. If you must, document the order and keep it in one place.
- Do not call unknown code, I/O or callbacks while holding a lock.
- A timeout on lock acquisition can detect a problem. It is not a replacement for a correct design.

**L5 question (2 minutes):** Label creation calls an external provider. The provider call times out, and you do not know if the label exists. What must the design record, and who decides on a retry?

### Optional instructor reading

- **`GetOrAdd` with side effects** — Do not charge money or create labels directly in a value factory. Storing a `Lazy<T>` can make the work run once for each key in one process. A default `Lazy<T>` also caches an exception, so plan removal and retry.
- **`ConcurrentBag`** — It keeps per-thread lists and takes from other threads when its own list is empty. It is useful for object reuse by the same threads, not as a general replacement for a list.
- **Producer and consumer** — For asynchronous producer and consumer work, `System.Threading.Channels` is often a better choice than polling a `ConcurrentQueue`.
- **Recovery** — A production design can use a database unique constraint, an idempotency key and a stored status. These are outside this demo.

## M10 — Performance and Production Considerations

### Learning objectives

After this module, you can:

- Define what a time measurement includes and excludes.
- Read a BenchmarkDotNet result table.
- Separate method performance from system performance.
- Compare HTTP latency and throughput under concurrent load.
- Tell possible ThreadPool starvation apart from CPU saturation.

### Teaching plan (20 minutes)

| Minutes | Topic |
|---|---|
| 4 | `Stopwatch` and measurement pitfalls |
| 5 | Prepared BenchmarkDotNet results |
| 7 | Blocking vs. async under concurrent load |
| 2 | ASP.NET Core production considerations |
| 2 | L5 engineering discussion |

### Connection to earlier modules

| Module | Used here |
|---|---|
| [M02](day-01.md) | The blocking and async endpoints, and ThreadPool starvation |
| [M04](day-01.md) | Bounded concurrency for the load |
| [M06](#m06--threads-and-task-scheduling) | Workers, processors and scheduling |
| [M08](#m08--cpu-parallelism) | `Parallel.For`, speedup and degree of parallelism |

### Prerequisites

- The modules above
- .NET 10 SDK and Windows PowerShell 5.1 or later
- Free ports 5001 and 5002
- Optional: `dotnet-counters`

### Measurement boundaries

A time has meaning only if you know what is inside it.

```text
generate data | warm-up | START -> allocate results + calculate -> STOP | check | print
```

Common mistakes:

- Measuring the first execution, which includes JIT compilation and other start-up work
- Timing data generation, console output or result checks
- Timing a lazy query that never runs
- Measuring a Debug build, or measuring with a debugger attached
- Drawing a conclusion from one run
- Comparing different workloads
- Running other heavy programs during the measurement

| | `Stopwatch` | BenchmarkDotNet |
|---|---|---|
| Good for | A whole workflow, such as a batch or an HTTP call | Comparing methods |
| Warm-up and repetition | You design them | Managed by the tool |
| Statistics | You calculate them | Reported |
| Memory | Not included | `MemoryDiagnoser` |
| Process | Your process | Separate processes, Release build |

### Benchmark project

Source: [Program.cs](../benchmarks/Benchmark/Program.cs). It uses [Pricing.cs](../src/ShipmentPricing.Core/Pricing.cs).

- `Sequential` is the **baseline**.
- The parallel method now lives in [ParallelPricing.cs](../src/ShipmentPricing.Core/ParallelPricing.cs). [LAB02](LAB02/README.md) uses the same code.
- Both price 10,000 shipments against 2,000 routes and return all results. Result allocation is measured. Data generation is not.
- `Verify` compares all results before any measurement. A difference stops the program.
- `[MemoryDiagnoser]` reports allocations.

Prepare the results **before** the class:

```powershell
dotnet run -c Release --project benchmarks/Benchmark
```

### Prepared benchmark results

Environment of this sample: BenchmarkDotNet 0.15.8, Windows 11, AMD Ryzen 7 7445HS (6 physical, 12 logical processors), .NET SDK 10.0.405, .NET 10.0.16, degree of parallelism 4, **DefaultJob**. The run took about one minute.

| Method | Mean | Error | StdDev | Ratio | Allocated |
|---|---|---|---|---|---|
| `Sequential` | 463.1 ms | 9.11 ms | 18.60 ms | 1.00 | 468.91 KB |
| `ParallelFor` | 149.9 ms | 2.86 ms | 3.17 ms | 0.32 | 470.9 KB |

Measurements used after outlier handling: 51 for `Sequential` and 19 for `ParallelFor`. One `ParallelFor` outlier was removed.

This sample was measured before LAB02, with two methods. The project now runs four methods. See the [LAB02 results](LAB02/README.md#benchmarkdotnet-results-prepared).

These numbers describe one computer. Your numbers will differ.

| Column | Meaning |
|---|---|
| Mean | Average time of one operation |
| Error | Half of the 99.9% confidence interval of the mean |
| StdDev | How much the measurements spread around the mean |
| Ratio | Time compared with the baseline. Below 1 is faster. |
| Allocated | Managed memory allocated in one operation |

- **Ratio and speedup** are reciprocals when you calculate both from the same timing values:
  - Ratio = ParallelTime / SequentialTime = 149.9 / 463.1 = **0.32**
  - Speedup = SequentialTime / ParallelTime = 463.1 / 149.9 = **3.09x**
- BenchmarkDotNet calculates `Ratio` from the measurements and rounds it. So 1 / 0.32 = 3.13 is not exactly the speedup from the means.
- **Allocated** is not the peak memory of the process. It counts allocations, including memory that the GC can free soon. Here both methods are close, which fits with allocations on worker threads being counted.
- M08 measured 2,000 shipments with `Stopwatch`. Do not compare those times with this table.

### ThreadPool starvation

**ThreadPool starvation** means that work waits in queues because there are not enough free workers. A common cause is blocking: `.Result` or `.Wait()` keeps a worker while it does nothing useful. The pool adds workers, but this takes time.

```mermaid
flowchart LR
    R[New requests] --> Q[ThreadPool queue: pending work]
    HC[HTTP response arrives] --> Q
    Q -.waits for a free worker.-> W
    subgraph W[ThreadPool workers]
        W1[Blocked on .Result]
        W2[Blocked on .Result]
        W3[Blocked on .Result]
    end
```

The blocked workers wait for work that is itself waiting in the queue.

| | CPU saturation | ThreadPool starvation |
|---|---|---|
| Processors | Busy | Often mostly idle |
| Queue | Work waits for CPU time | Work waits for a free worker |
| Typical cause | Too much calculation | Blocking on I/O or locks |
| Typical fix | Less work, better algorithm, limits, more capacity | Remove the blocking |

Async code does not prevent CPU saturation. It does not prevent overload of a downstream service either.

### Latency and throughput

- **Latency** — Time for one request. **Throughput** — Requests completed in one second.
- **Average** — Hides slow requests.
- **P50** — Half of the samples are at or below this value.
- **P95** — 95% of the samples are at or below this value.
- **Max** — The slowest sample.

The demo uses the **nearest-rank** method: sort the samples and take position `ceil(p × n / 100)`.

96 requests are a small sample. It is not a production SLA. An SLA needs realistic traffic, a long period and agreed error rules.

### HTTP load demonstration

Sources: [BlockingVsAsyncLoad.cs](../demos/M10/BlockingVsAsyncLoad.cs) and [M02Endpoints.cs](../src/ShipmentTracking.Api/M02Endpoints.cs). Traffic stays on the local APIs.

Build, then start each API in its own terminal:

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
```

Run the load in a third terminal:

```powershell
dotnet run -c Release --file demos/M10/BlockingVsAsyncLoad.cs
dotnet run -c Release --file demos/M10/BlockingVsAsyncLoad.cs -- --reverse
```

Options: `--mode blocking|async|both`, `--reverse` (async first) and `--long` (960 requests, for runtime counters).

In class, run **only the first command**, once. Use the prepared results for other orders.

Default load: 96 requests for each endpoint, at most 24 at the same time. The carrier answers after 500 ms.

- **Total elapsed** — From scheduling the first request to the end of the last one.
- **Latency** — From the start of one HTTP call until its body is read. Waiting for a load slot is not included. Only successful requests are in the latency table.
- **Exit code** — `1` if any request fails. For the blocking endpoint this can happen. The table still shows the measurements.

The server gives up after two seconds and returns `504`. The client waits up to ten seconds.

### Expected observations

Do not promise a number. The async endpoint was stable on the sample computer. The blocking endpoint was not.

Samples from the computer above. Latency values are for successful requests only.

| Order and server | Endpoint | OK | Elapsed ms | OK/s | P50 ms | P95 ms | Max ms |
|---|---|---|---|---|---|---|---|
| Blocking first, fresh server (3 runs) | blocking | 81–85 of 96 | 6,436–7,447 | 10.9–13.2 | 1,026–2,000 | 3,359–3,902 | 3,867–4,404 |
| | async | 96 of 96 | 2,042–2,058 | 46.6–47.0 | 509–514 | 515–516 | 515–516 |
| Async first, fresh server (2 runs) | async | 96 of 96 | 2,061–2,072 | 46.3–46.6 | 512–513 | 518–529 | 519–529 |
| | blocking | 96 of 96 | 4,393–4,822 | 19.9–21.9 | 1,013–1,018 | 1,532–2,019 | 1,532–2,019 |
| Warm server, second demo run (1 run) | async | 96 of 96 | 2,052 | 46.8 | 511 | 515 | 516 |
| | blocking | 96 of 96 | 2,033 | 47.2 | 502 | 517 | 517 |
| `--long`, one run each | blocking | 960 of 960 | 24,347 | 39.4 | 513 | 1,357 | 2,379 |
| | async | 960 of 960 | 20,425 | 47.0 | 511 | 516 | 534 |

#### Measured observations

- In several fresh-server runs, blocking requests had higher latency and timeouts. In the three runs in the table, blocking had P50 1,026–2,000 ms, P95 3,359–3,902 ms, 10.9–13.2 successful requests per second and 11–15 failures of 96. Async had P50 509–514 ms, P95 515–516 ms, 46.6–47.0 requests per second and no failures.
- Across 12 fresh-server runs with blocking first, 10 had failures, from 0 to 26 of 96.
- In some runs, the mock received fewer than 96 calls.
- On a warm server (1 run), blocking had no failures, P50 502 ms, P95 517 ms and 47.2 requests per second.
- In the `--long` runs, all requests succeeded. Blocking had P50 513 ms, P95 1,357 ms and 39.4 requests per second. Async had P50 511 ms, P95 516 ms and 47.0 requests per second.
- CPU time was measured only in these successful `--long` runs: about 4 seconds in more than 20 seconds, on 12 processors.
- 24 calls of 500 ms allow at most about 48 requests per second.

#### Possible explanations (not proven)

- Blocked workers may delay queued work, so some requests reach the two-second limit, possibly before they call the carrier.
- ThreadPool adaptation may explain the difference between fresh and warm servers. An earlier scenario can leave more workers in the pool. The available measurements do not prove this.
- Other warm-up effects, such as compiled code and open connections, may also play a part.

#### Confirmed root cause

**None.** ThreadPool starvation is **suspected and not confirmed**, because ThreadPool counters were not collected. The CPU measurements come from successful runs, so they **cannot rule out CPU saturation** during the failing runs.

Because the server state affects the result, **restart the Tracking API** for a fair comparison.

### Runtime counters (optional)

This is optional. If `dotnet-counters` is installed, find the **server** process and monitor it. In class, watch it during the one live run, which gives only a few samples. Use `--long` for a longer study outside the 20-minute module:

```powershell
dotnet-counters ps
dotnet-counters monitor --process-id <ShipmentTracking.Api PID> --counters System.Runtime --refresh-interval 1
```

Do not monitor the load generator. Watch these values together, for the idle state, the blocking load and the async load:

- `dotnet.thread_pool.thread.count`
- `dotnet.thread_pool.queue.length`
- `dotnet.thread_pool.work_item.count`
- `dotnet.process.cpu.time`

A starvation pattern is: a queue that stays above zero, a thread count that keeps growing, low CPU use and slow responses. One of these signals alone is not enough.

### Seven-minute instructor walkthrough

**Before the class**

1. Build, and prepare the benchmark results.
2. Open the terminals: mock, Tracking API and load. Add a counter terminal only if you will use `dotnet-counters`.
3. Start both APIs and run the load demo once, so that it is compiled.
4. Restart the Tracking API, so that the server is fresh. Keep both APIs running.
5. Keep the [expected observations](#expected-observations) table open.

| Minute | Show | Say |
|---|---|---|
| 1 | Both M02 methods | "Same carrier call. One line holds a thread." |
| 2 | `SendAsync` and `Parallel.ForEachAsync` | "24 at a time. This is what one latency sample includes." |
| 3 | Run the demo once | "Predict failures, P50 and P95." |
| 4 | Both live tables and the status lines | "Failed requests are part of the result." |
| 5 | Prepared rows: async first, and warm server | "Order and server state can change the result." |
| 6 | Prepared `--long` rows. Counters only if they are already running. | "Which signal is missing to confirm our idea?" |
| 7 | Conclusions and limits | "Suspected is not confirmed." |

If the blocking endpoint does not fail in the live run, say so. That is also a result.

### ASP.NET Core production considerations

- Use async all the way for I/O. Do not use `.Result` or `.Wait()` in request code.
- Set limits: concurrency, timeouts and queue sizes. Async alone does not limit load.
- A per-request `Parallel.For` multiplies with the number of requests.
- Monitor latency percentiles, error rate, CPU and ThreadPool signals together.
- A console benchmark does not predict production throughput.
- A fixed-concurrency load waits for a response before it sends the next request. Real users do not always wait, so real overload can be worse.

### Discussion questions

**In-Class Discussion**

- **Q1** — If a method becomes three times faster in BenchmarkDotNet, does the complete application become three times faster?
- **Q2** — If HTTP latency increases while CPU utilization remains low, which resources should we investigate?

**Self-Study and Additional Discussion**

- **Q3** — Why is measuring the first execution often misleading?
- **Q4** — Why should input generation remain outside the measured workload?
- **Q5** — When is `Stopwatch` sufficient?
- **Q6** — What does BenchmarkDotNet provide that a simple `Stopwatch` measurement does not?
- **Q7** — What is the difference between Mean and StdDev?
- **Q8** — What is the difference between benchmark ratio and speedup?
- **Q9** — Does allocated memory represent peak process memory usage?
- **Q10** — Why can P95 increase while average latency remains acceptable?
- **Q11** — What runtime signals can indicate ThreadPool starvation?
- **Q12** — How does CPU saturation differ from ThreadPool starvation?
- **Q13** — Why can executing blocking code first affect the following async measurements?
- **Q14** — Why does wrapping CPU work in `Task.Run` not create additional CPU capacity in ASP.NET Core?
- **Q15** — What happens when many web requests independently start CPU-intensive parallel loops?
- **Q16** — Why is a successful console benchmark insufficient evidence for a production deployment decision?

### Instructor answer key

1. No. Only the time spent in that method gets shorter. I/O, queues and other code stay the same. Amdahl's Law applies.
2. Blocked ThreadPool workers, connection pools, locks and semaphores, downstream services, database calls and timeouts.
3. It includes JIT compilation, loading, new connections and cold caches.
4. It is not the work that you want to compare, and it can hide the difference.
5. For a clear, longer workflow where you need an approximate duration, with repeated runs and a stated boundary.
6. Warm-up, many measurements, separate processes, outlier handling, statistics and allocation data.
7. Mean is the average. StdDev is the spread of the measurements.
8. Ratio is new time divided by baseline time. Speedup is baseline time divided by new time.
9. No. It is the amount allocated per operation, not the memory held at one moment.
10. A small group of requests can become much slower while most stay fast. The average changes little.
11. A growing thread count, a queue that stays above zero, slow or timed-out work and low CPU use, seen together over time.
12. With saturation, processors are busy. With starvation, workers are blocked or missing while processors can be idle.
13. The pool can have added workers, and code and connections are warm. The state of the server has changed.
14. It moves work to another worker of the same pool. The processors are the same.
15. The loops compete for the same processors and pool. Latency rises for all requests.
16. It does not include real traffic, I/O, shared limits, errors, memory pressure or several instances.

### L5 Staff Engineer considerations

- Write the question and the success rule before you measure, for example "P95 below 800 ms at 24 concurrent requests, with no errors".
- Report failures next to latency. Latency of successful requests alone can look better than reality.
- Change one thing at a time, and record the environment.
- Treat one local run as a lead for investigation, not as a proof.
- Prefer removing blocking over raising ThreadPool minimums.

**L5 question (2 minutes):** P95 rose after a release, but average latency and CPU did not. What do you check first, and what evidence would change your decision?

### Optional instructor reading

- **Shorter benchmark job** — `dotnet run -c Release --project benchmarks/Benchmark -- --job short` is faster. It uses only three measured iterations, so the uncertainty is much larger. In one sample, the Error of `Sequential` was 1,337 ms for a mean of 507 ms. Do not present it as a production benchmark.
- **Installing the tool** — `dotnet tool install --global dotnet-counters`. This changes your user tool setup. Do it only if your environment allows it.
- **Counter display** — On the runtime used here, the thread count and queue length are published as counter instruments. A tool can then show the change in each interval instead of the current value. Check the label in your tool version. `work_item.count` counts completed work items. It is not requests per second.
- **More signals** — `dotnet.gc.pause.time`, `dotnet.gc.heap.total_allocated` and `dotnet.monitor.lock_contentions` can help to exclude other causes.
- **Open and closed load** — The demo is a closed model: a fixed number of requests in progress. An open model sends requests at a fixed rate and shows queue growth better. Use a proper load-testing tool for that.

## LAB02 — Parallel Shipment Pricing Engine

Duration: 35 minutes. Price 10,000 shipments with `Parallel.For`, `Parallel.ForEach` and PLINQ, check every result, and measure speedup for several degrees of parallelism and workload sizes.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/ShipmentPricing.Console -- --lab
```

Open the [LAB02 guide](LAB02/README.md).
