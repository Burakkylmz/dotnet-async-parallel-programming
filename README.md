# Async, Parallel, and Multithreaded Programming in .NET

Step 06 provides the sequential baselines. Use the .NET 10 SDK and PowerShell from the repository root.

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

## Later work

The concurrent endpoint, shared gate, parallel pricing and the M06–M10 demos are later exercises.
