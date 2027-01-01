# LAB02 — Parallel Shipment Pricing Engine

## Learning objectives

After this lab, you can:

- Run the same pricing rule sequentially and in parallel.
- Prove that parallel results are correct before you compare speed.
- Measure speedup, normalized efficiency and throughput.
- Choose a degree of parallelism (DOP) with evidence, for a stated situation.

## Schedule (35 minutes)

| Time | Minutes | Topic | Led by |
|---|---:|---|---|
| 0–3 | 3 | Business requirements | Instructor |
| 3–8 | 5 | Sequential baseline | Instructor |
| 8–15 | 7 | Parallel implementations and the completion counter | Instructor |
| 15–20 | 5 | Exercise Part 1 — Predict | Participants |
| 20–26 | 6 | Exercise Part 2 — Observe | Participants |
| 26–30 | 4 | Exercise Part 3 — Explain | Participants |
| 30–35 | 5 | L5 engineering discussion | All |

**Instructor tip** — Build before the class, and run the lab mode once. Prepare the BenchmarkDotNet results before the class. Participants do not run BenchmarkDotNet in the lab.

## Business requirements

A logistics company has 10,000 shipments and 2,000 routes. For each shipment, it must choose the cheapest route.

- Every shipment gets exactly one result.
- Results stay in input order.
- Money uses `decimal`.
- When two routes have the same cost, the **lower route ID** wins.
- Parallel versions must give exactly the same results as the sequential version.

## Prerequisites

- [M06 to M10](../day-02.md)
- .NET 10 SDK and Windows PowerShell 5.1 or later
- No API and no open port

**Participant preparation** — Before the lab starts, build the solution in Release mode:

```powershell
dotnet build -c Release -m:1
```

The classroom command uses `--no-build`, so it does not build the code for you.

## Project responsibilities

```mermaid
flowchart TD
    subgraph Core[ShipmentPricing.Core]
        P[Pricing: data, Cheapest, Sequential]
        PP[ParallelPricing: For, ForEach, PLINQ]
        PP --> P
    end
    C[ShipmentPricing.Console: checks and experiments] --> Core
    B[Benchmark: BenchmarkDotNet] --> Core
```

| Part | Source |
|---|---|
| Business rule and dataset | [Pricing.cs](../../src/ShipmentPricing.Core/Pricing.cs) |
| Parallel implementations | [ParallelPricing.cs](../../src/ShipmentPricing.Core/ParallelPricing.cs) |
| Console entry point and baseline | [Program.cs](../../src/ShipmentPricing.Console/Program.cs) |
| Experiments and counter exercise | [Lab.cs](../../src/ShipmentPricing.Console/Lab.cs) |
| Correctness checks | [Checks.cs](../../src/ShipmentPricing.Console/Checks.cs) |
| Benchmark | [Benchmark Program.cs](../../benchmarks/Benchmark/Program.cs) |

## Pricing formula and dataset

$$
cost = fixedFee + distance \times (costPerKm + weight \times costPerKgKm)
$$

- The data uses the fixed random seed `42`, so each run has the same input.
- 10,000 shipments × 2,000 routes = **20,000,000** route evaluations.
- The first three shipments are fixed examples.

## Walkthrough

### Sequential baseline

`Pricing.Sequential` calls `Pricing.Cheapest` for each shipment. It is the **business reference** and the **time baseline**.

The console application without arguments still runs only this baseline:

```powershell
dotnet run -c Release --no-build --project src/ShipmentPricing.Console
```

### Parallel implementations

All three call the same `Pricing.Cheapest`.

| Method | Key points to show |
|---|---|
| `WithParallelFor` | `ParallelOptions`, preallocated array, `results[i]` |
| `WithParallelForEach` | Indexed overload gives the input position. Synchronous body. |
| `WithPlinq` | `AsParallel().AsOrdered()`, `WithDegreeOfParallelism`, `ToArray()` |

Each method rejects a DOP of zero or less. `WithPlinq` also rejects a DOP above 512, which is the PLINQ limit.

**Indexed result ownership** — Each index is processed once, so each array slot has one writer. No lock is needed. The array is read after the loop has finished.

### Completion counter exercise

`CountCompleted` in [Lab.cs](../../src/ShipmentPricing.Console/Lab.cs) solves two different problems:

| Shared data | Why it is safe |
|---|---|
| `results[i]` | Only one iteration writes this slot |
| `completedShipments` | All iterations write it, so it needs `Interlocked.Increment` |

The final count must be 10,000. The exercise is **not timed**. An atomic counter in only one strategy would make the comparison unfair.

### Correctness validation

| Check | Content |
|---|---|
| T08 | All three parallel versions: 10,000 results, input order, route ID and total cost equal to the sequential result |
| T12 | 50 kg and 5 km → route 1. 20 km → route 2. 10 km is a tie → route 1, also with reversed route order. At least two routes win in the full data. |
| Edge cases | Empty input, one shipment, DOP 1, invalid DOP, empty routes |
| Every measured run | Compared with the reference, outside the timed part |

A difference stops the lab with exit code `1` and shows the first wrong index. The number of winning routes is reported, not required.

### Experiments

| Experiment | What changes | What stays |
|---|---|---|
| 01 Strategies | Sequential, `For`, `ForEach`, PLINQ | 10,000 shipments, DOP `min(4, processors)` |
| 02 DOP | 1, 2, 4, 8, processors, 2 × processors | `Parallel.For`, 10,000 shipments |
| 03 Workload size | 10, 100, 1,000, 10,000 shipments | 2,000 routes, sequential and `Parallel.For` |

Duplicate DOP values are removed, and very large machines are limited to 64. A DOP above the processor count is marked **oversubscription**. A DOP is a limit. It does not promise that the same number of threads run at the same time.

## Measurement method

- `Stopwatch` in a Release build
- Three warm-up passes, not measured
- Median of 3 samples, and of 31 samples for 10 and 100 shipments
- The starting configuration rotates between rounds
- **Included:** pricing, result allocation, parallel scheduling, PLINQ materialization
- **Excluded:** data generation, checks, console output, the counter exercise, process startup

Experiment 02 reuses the DOP 4 result of experiment 01 and the same sequential median. Experiment 03 reuses the 10,000-shipment results.

Formulas, where `T` is the median time:

$$
Speedup = \frac{T_{sequential}}{T_{parallel}}
$$

$$
Normalized\ efficiency = \frac{Speedup}{DOP} \times 100\%
$$

$$
Throughput = \frac{shipments}{T\ in\ seconds}
$$

Normalized efficiency is **not** CPU utilization. A value a little above 100% is measurement variation.

## Run the lab

From the repository root:

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/ShipmentPricing.Console -- --lab
$LASTEXITCODE
```

The experiments took about 13 seconds on the sample computer. Startup of `dotnet run` is extra. See [slow startup](../../README.md#troubleshooting-slow-dotnet-startup-optional).

## Expected results

Always expected: all checks `PASS`, counter 10,000, and exit code `0`.

Not guaranteed: times, speedup, the fastest strategy or the fastest DOP.

Samples from three runs on one computer (AMD Ryzen 7 7445HS, 6 physical and 12 logical processors, .NET 10.0.16).

**Experiment 01**

| Implementation | DOP | Median ms | Speedup | Shipments/s |
|---|---|---|---|---|
| Sequential | - | 444.5–446.7 | 1.00x | 22,385–22,497 |
| `Parallel.For` | 4 | 136.9–143.6 | 3.11–3.26x | 69,651–73,072 |
| `Parallel.ForEach` | 4 | 137.7–142.0 | 3.14–3.24x | 70,405–72,637 |
| Ordered PLINQ | 4 | 147.8–150.4 | 2.97–3.02x | 66,501–67,681 |

**Experiment 02** (`Parallel.For`)

| DOP | Median ms | Speedup | Normalized efficiency | Shipments/s |
|---|---|---|---|---|
| 1 | 442.1–453.1 | 0.98–1.01x | 98–101% | 22,070–22,622 |
| 2 | 222.9–229.3 | 1.94–2.00x | 97–100% | 43,606–44,855 |
| 4 | 136.9–143.6 | 3.11–3.26x | 78–82% | 69,651–73,072 |
| 8 | 87.1–88.9 | 5.00–5.13x | 63–64% | 112,532–114,860 |
| 12 | 69.9–79.5 | 5.59–6.39x | 47–53% | 125,839–142,999 |
| 24 (oversubscription) | 71.1–72.0 | 6.17–6.28x | 26% | 138,914–140,680 |

The fastest tested DOP was 24 in two runs and 12 in one run. The difference between 12 and 24 is inside the measurement variation.

**Experiment 03** (DOP 4)

| Shipments | Sequential ms | Parallel ms | Speedup |
|---|---|---|---|
| 10 | 0.451–0.455 | 0.199–0.277 | 1.63–2.29x |
| 100 | 4.464–4.536 | 1.731–1.758 | 2.54–2.62x |
| 1,000 | 44.064–45.453 | 13.427–14.565 | 3.11–3.35x |
| 10,000 | 444.506–446.738 | 136.852–143.572 | 3.11–3.26x |

`Parallel.For` was faster at every tested size. Even 10 shipments mean 20,000 route evaluations, which was enough work here. This does not show where a crossover would be.

### BenchmarkDotNet results (prepared)

Run before the class. It takes about one minute.

```powershell
dotnet run -c Release --project benchmarks/Benchmark
```

BenchmarkDotNet 0.15.8, DefaultJob, Windows 11, AMD Ryzen 7 7445HS (6 physical, 12 logical), .NET SDK 10.0.405, .NET 10.0.16, DOP 4:

| Method | Mean | Error | StdDev | Ratio | Allocated |
|---|---|---|---|---|---|
| `Sequential` | 436.0 ms | 2.32 ms | 2.06 ms | 1.00 | 468.91 KB |
| `ParallelFor` | 133.0 ms | 1.39 ms | 1.30 ms | 0.30 | 470.97 KB |
| `ParallelForEach` | 132.6 ms | 0.75 ms | 0.67 ms | 0.30 | 471.26 KB |
| `OrderedPlinq` | 147.7 ms | 0.96 ms | 0.85 ms | 0.34 | 473.2 KB |

Column meanings are in [M10](../day-02.md#m10--performance-and-production-considerations). Do not mix these values with the `Stopwatch` values. The tools measure in different ways.

### Limits of these measurements

- One computer, one day. Power settings, temperature and other programs change the results.
- Three samples are few. Treat small differences as noise.
- The data is synthetic and stays in memory. A real system also loads and saves data.

## Participant exercise

Everyone does the same exercise. There is no live coding.

### Part 1 — Predict (5 minutes)

Write your predictions before you run anything.

| Question | Prediction | Observation |
|---|---|---|
| Fastest implementation | | |
| Fastest tested DOP | | |
| Expected maximum speedup | | |
| Can DOP 12 give 12x speedup? | | |
| Does a DOP above the processor count help? | | |
| Do 10 shipments benefit from parallelism? | | |

### Part 2 — Observe (6 minutes)

```powershell
dotnet run -c Release --no-build --project src/ShipmentPricing.Console -- --lab
```

Complete the Observation column. Also record:

| Item | Your value |
|---|---|
| Sequential time | |
| `Parallel.For`, `Parallel.ForEach` and PLINQ times | |
| Throughput and speedup | |
| Normalized efficiency at each DOP | |
| Fastest tested DOP | |
| Workload-size comparison | |
| Correctness status | |

### Part 3 — Explain (4 minutes)

1. Why can speedup be lower than the configured DOP?
2. Why can a higher DOP reduce efficiency?
3. Why does workload size change the benefit?
4. Why must correctness be checked first?
5. Which configuration would you recommend for a dedicated batch-processing application?
6. Would you use the same configuration in an ASP.NET Core application?

### Instructor answer key for the exercise

1. Some work is not parallel, scheduling has a cost, and workers share physical cores, caches and memory.
2. Each extra worker adds less. Above the physical cores, workers share hardware. Efficiency divides the speedup by a larger number.
3. Partitioning and starting workers have a fixed cost. With little work, this cost is a larger share.
4. A fast wrong result has no value.
5. A reasonable answer: a DOP near the processor count, confirmed by measurement on the target machine, if the batch owns the machine. There is no universal value.
6. No, not without tests. Requests share the processors. A lower limit, a limit for the whole application, or a separate worker service can be better.

## Discussion questions

**In-Class Discussion**

- **Q1** — Is the fastest tested DOP always the best production configuration?
- **Q2** — Should we use the same CPU parallelism settings in a dedicated batch processor and a shared ASP.NET Core server?

**Self-Study and Additional Discussion**

- **Q3** — Why must all implementations use the same pricing algorithm and dataset?
- **Q4** — Why is a preallocated result array appropriate?
- **Q5** — Why is `Interlocked` required for a shared completion counter?
- **Q6** — Why is the atomic counter excluded from the main performance comparison?
- **Q7** — Why can DOP 1 be slower than sequential execution?
- **Q8** — Why is linear speedup uncommon?
- **Q9** — How does Amdahl's Law apply to shipment pricing?
- **Q10** — Why can increasing DOP introduce additional scheduling overhead?
- **Q11** — How can memory bandwidth limit parallel speedup?
- **Q12** — Why can ordered PLINQ introduce overhead?
- **Q13** — Does normalized efficiency equal CPU utilization?
- **Q14** — Why might a small workload be slower in parallel?
- **Q15** — Why can the fastest tested DOP change between runs?
- **Q16** — Why should BenchmarkDotNet and `Stopwatch` results be interpreted differently?
- **Q17** — What happens when multiple application requests independently start parallel CPU-bound loops?

## Instructor answer key

1. No. It is the fastest value among those tested, on one machine, with one load. Production also needs latency, fairness, cost and headroom.
2. Not automatically. A batch processor may use most of the machine. A server must share it between requests.
3. Otherwise a time difference can come from different work, not from the execution method.
4. The item count is known, each index has one writer, and input order is kept.
5. `completedShipments++` is a read-modify-write. Parallel updates can be lost.
6. It adds synchronization cost. In only one strategy, it would make the comparison unfair.
7. It does the same work and also pays for the parallel loop. The difference may be inside the noise.
8. Part of the work is sequential, workers share hardware, load can be unbalanced and coordination costs time.
9. The part that cannot run in parallel limits the speedup. Shipments are independent, so the parallel part is large, but not 100%.
10. More workers mean more partitions, more coordination and, above the processor count, more context switching.
11. Workers read memory through shared channels. If they wait for data, more workers do not help.
12. Results must be kept or merged in source order.
13. No. It is speedup divided by a configured limit. Utilization is measured on the processors.
14. Starting and coordinating workers can cost more than the saved time.
15. The differences between high DOP values are small, and background load changes between runs.
16. BenchmarkDotNet uses separate processes, many iterations and statistics. A `Stopwatch` run is a short observation in one process.
17. They compete for the same processors and ThreadPool. Latency can rise for all requests, and total throughput may fall. A per-loop limit does not limit the application.

## L5 Staff Engineer considerations

- Define the target first: batch finish time, throughput or latency of other work.
- Keep the sequential version. It is the reference for every later change.
- Make the DOP a configuration value, and choose it from measurements on the target machine.
- In a container, check the CPU limit. `Environment.ProcessorCount` follows what the process can use.
- Algorithm changes, such as fewer route evaluations, can matter more than more threads. Check the business rules before you change them.

## Production limitations

This lab does not include:

- Cancellation or progress reporting for long batches
- Saving results, restart after failure or partial results
- Input validation for real business data
- Limits shared between several requests or processes
- Distributed processing

### Optional reading

`Parallel.For` and `Parallel.ForEach` report body exceptions as `AggregateException`. The parallel methods check for empty routes before they start, so they throw the same exception type as the sequential rule.
