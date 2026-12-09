# .NET 11 Migration Audit — LocoSwap

Date: 2026-12-09  
Scope: LocoSwap WPF app, LocoSwap.Language library, LocoSwap.Tests  
Current target: `net11.0-windows` / `net11.0`  
Status: Migration complete; this audit supersedes the stale `net8.0` description.

## 1. Summary

- All three projects already target `net11.0-windows` / `net11.0`.
- The .NET 11 SDK (`11.0.101`) is in use.
- `LocoSwap.csproj`: `ImplicitUsings=enable`, `Nullable=disable`.
- `LocoSwap.Language.csproj`: `ImplicitUsings=enable`, `Nullable=enable`.
- `LocoSwap.Tests.csproj`: `ImplicitUsings=enable`, `Nullable=disable`.
- Build and tests pass: `dotnet build LocoSwap.sln` (0 warnings, 0 errors), `dotnet test LocoSwap.Tests/LocoSwap.Tests.csproj` (2/2).

## 2. Completed changes

- Removed stale `net8.0` migration guidance.
- CRC32/ZIP read paths are wrapped with `InvalidDataException` handling in `AvailableVehicle.cs`, `MainWindow.xaml.cs`, `Route.cs`, `Scenario.cs`, `ScenarioEditWindow.xaml.cs`, and `VehicleAvailibility.cs`.
- `TsSerializer` uses .NET 11 `Process.RunAndCaptureTextAsync` / `Process.RunAndCaptureText`, preserving 60s timeout and cancellation.
- Source-generated JSON context (`NativeSerzJsonContext`) added for `NativeSerz` DTOs.
- Language modernization applied: file-scoped namespaces, named tuples, string interpolation, `VehicleAvailibilityResult` record struct, pattern matching, and `is`/`is not` checks.

## 3. Remaining optional work

- Incremental nullable adoption in `LocoSwap.csproj` (currently disabled).
- Phase 3 C# 15 features (union types, closed hierarchies, extension indexers) remain deferred.
- Manual smoke testing of `.ap` archives and process timeout behavior.