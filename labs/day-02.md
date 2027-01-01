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
