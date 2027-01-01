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

## Later work

The concurrent endpoint, shared gate, parallel pricing and the M02–M10 demos are later exercises.
