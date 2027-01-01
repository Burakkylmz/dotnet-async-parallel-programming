# Async, Parallel, and Multithreaded Programming in .NET

Day 1 covers asynchronous I/O and concurrency. Pricing has a sequential baseline. Use the .NET 10 SDK and PowerShell from the repository root.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/ShipmentPricing.Console
./check.ps1
```

The check starts and stops both APIs. Leave ports 5001 and 5002 free. It checks input validation, order, errors, timeout and peak concurrency.

For manual tests, open two terminals and run one command in each.

```powershell
dotnet run --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
```

Use the request in [the course plan](course-plan.md). Query GET /metrics on both services. POST /metrics/reset clears idle counters.

Run the optional benchmark separately with `dotnet run -c Release --project benchmarks/Benchmark`. The console time is a single observation. Use repeated benchmark runs for comparisons.

Local Release sample: sequential batch 7,664 ms, peak 1. Pricing 553 ms, 8 winning routes. See the course plan for test scope.

## Troubleshooting: slow `dotnet` startup (optional)

- Run each demonstration once before training. The first run compiles file-based apps.
- First-run compilation and the environment configuration can affect startup time.
- The times that the demos print measure the workload only. They do not include CLI or application startup.
- Check startup time on the classroom computers.

If CLI telemetry adds to the startup delay on a computer, you can turn it off for the current PowerShell session:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
```

This is optional, and it may not make startup faster. It does not change permanent environment variables.

## M01 demo — Sequential vs. concurrent

Start the mock in one terminal. Run the demo in a second terminal. Both commands run from the repository root.

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --file demos/M01/SequentialVsConcurrent.cs
```

See the [Day 1 lab guide](labs/day-01.md) and the [demo source](demos/M01/SequentialVsConcurrent.cs).

## M02 demo — Blocking vs. async

Build, then start each API in its own terminal. Run the script in a third terminal.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
./demos/M02/CompareBlockingAndAsync.ps1
```

See the [M02 lab section](labs/day-01.md), the [endpoints](src/ShipmentTracking.Api/M02Endpoints.cs) and the [script](demos/M02/CompareBlockingAndAsync.ps1). The blocking endpoint is an anti-pattern for teaching only.

## M03 demos — Task coordination

Start the mock in one terminal for `WhenAll.cs`. The second demo needs no API.

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --file demos/M03/WhenAll.cs
dotnet run -c Release --file demos/M03/WhenAnyAndWhenEach.cs
```

See the [M03 lab section](labs/day-01.md), [WhenAll.cs](demos/M03/WhenAll.cs) and [WhenAnyAndWhenEach.cs](demos/M03/WhenAnyAndWhenEach.cs).

## M04 demo — Bounded concurrency

Start the mock in one terminal. Run the demo in a second terminal. No other client may use the mock during the run.

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --file demos/M04/BoundedConcurrency.cs
```

See the [M04 lab section](labs/day-01.md) and the [demo source](demos/M04/BoundedConcurrency.cs).

## M05 demo — Cancellation and timeouts

Start the mock in one terminal. Run the demo in a second terminal. No other client may use the mock during the run.

```powershell
dotnet run -c Release --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --file demos/M05/CancellationAndTimeouts.cs
```

See the [M05 lab section](labs/day-01.md) and the [demo source](demos/M05/CancellationAndTimeouts.cs).

## LAB01 — Concurrent Shipment Tracking API

| Endpoint | Behavior |
|---|---|
| `POST /tracking/sequential` | One carrier call at a time |
| `POST /tracking/concurrent` | At most three calls per batch |
| `POST /tracking/concurrent?sharedLimit=true` | Also at most three calls across all shared-mode batches (for class comparison only) |

Build, start each API in its own terminal, then run the validation in a third terminal.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
./labs/LAB01/Validate-Lab01.ps1
./labs/LAB01/Validate-Lab01.ps1 -Full
```

See the [LAB01 guide](labs/LAB01/README.md), the [endpoints](src/ShipmentTracking.Api/TrackingEndpoints.cs) and the [validation script](labs/LAB01/Validate-Lab01.ps1).

## Day 2

Day 2 covers CPU parallelism and thread safety. The [Day 2 lab guide](labs/day-02.md) now contains M06 to M10 and a link to LAB02.

### M06 demo — Threads and task scheduling

No API is needed. Run from the repository root.

```powershell
dotnet run -c Release --file demos/M06/ThreadsAndScheduling.cs
```

See the [M06 lab section](labs/day-02.md) and the [demo source](demos/M06/ThreadsAndScheduling.cs).

### M07 demo — Synchronization and shared state

No API is needed. Run from the repository root.

```powershell
dotnet run -c Release --file demos/M07/SynchronizationAndSharedState.cs
```

See the [M07 lab section](labs/day-02.md#m07--synchronization-and-shared-state) and the [demo source](demos/M07/SynchronizationAndSharedState.cs).

### M08 demo — CPU parallelism

No API is needed. Run from the repository root.

```powershell
dotnet run -c Release --file demos/M08/CpuParallelism.cs
```

See the [M08 lab section](labs/day-02.md#m08--cpu-parallelism) and the [demo source](demos/M08/CpuParallelism.cs).

### M09 demo — Thread safety and deadlocks

No API is needed. Run from the repository root.

```powershell
dotnet run -c Release --file demos/M09/ThreadSafetyAndDeadlocks.cs
```

See the [M09 lab section](labs/day-02.md#m09--thread-safety-and-deadlocks) and the [demo source](demos/M09/ThreadSafetyAndDeadlocks.cs).

### M10 demo — Performance and production considerations

Prepare the benchmark before the class. It takes about a minute.

```powershell
dotnet run -c Release --project benchmarks/Benchmark
```

Build, start each API in its own terminal, then run the HTTP load in a third terminal.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/CarrierMock.Api --no-launch-profile -- --urls http://localhost:5002
dotnet run -c Release --no-build --project src/ShipmentTracking.Api --no-launch-profile -- --urls http://localhost:5001
dotnet run -c Release --file demos/M10/BlockingVsAsyncLoad.cs
```

The load demo returns exit code 1 if any request fails. The blocking endpoint can cause this.

Optional, only if `dotnet-counters` is already installed. Monitor the Tracking API process while the demo runs with `-- --long`:

```powershell
dotnet-counters ps
dotnet-counters monitor --process-id <ShipmentTracking.Api PID> --counters System.Runtime --refresh-interval 1
```

See the [M10 lab section](labs/day-02.md#m10--performance-and-production-considerations), the [demo source](demos/M10/BlockingVsAsyncLoad.cs) and the [benchmark](benchmarks/Benchmark/Program.cs).

## LAB02 — Parallel Shipment Pricing Engine

No API is needed. Run from the repository root.

```powershell
dotnet build -c Release -m:1
dotnet run -c Release --no-build --project src/ShipmentPricing.Console -- --lab
```

Without `--lab`, the console application runs only the sequential baseline.

See the [LAB02 guide](labs/LAB02/README.md), the [parallel implementations](src/ShipmentPricing.Core/ParallelPricing.cs) and the [experiments](src/ShipmentPricing.Console/Lab.cs).
