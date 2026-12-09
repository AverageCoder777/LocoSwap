# .NET 11 Migration Audit — LocoSwap

Date: 2026-12-09  
Scope: LocoSwap WPF app, LocoSwap.Language library, LocoSwap.Tests  
Current target: `net11.0-windows` / `net11.0`  
Status: Migration and modernization complete.

## 1. Summary

- All projects target `net11.0-windows` / `net11.0`.
- .NET 11 SDK (`11.0.101`) in use.
- `LocoSwap.csproj`: `ImplicitUsings=enable`, `Nullable=disable`.
- `LocoSwap.Language.csproj`: `ImplicitUsings=enable`, `Nullable=enable`.
- `LocoSwap.Tests.csproj`: `ImplicitUsings=enable`, `Nullable=disable`.
- Build: 0 warnings, 0 errors. Tests: 2/2 pass.

## 2. Completed changes

- File-scoped namespaces across hand-written code.
- Named tuples in `AvailableVehicle`, `VehicleGenerator`, `Utilities`.
- String interpolation in `Vehicle`, `Utilities`, `TsSerializer`, `AvailableVehicle`, `Scenario`.
- `VehicleAvailibilityResult` as `readonly record struct`.
- Blueprint-kind/name pattern matching and `is`/`is not null` checks.
- .NET 11 process APIs in `TsSerializer` with 60s timeout and cancellation.
- ZIP/`.ap` reads wrapped with `InvalidDataException` handling.
- Source-generated JSON context for `NativeSerz`.
- `ImplicitUsings` enabled in main project.
- C# 15 union type for native vehicle metadata parsing.
- LINQ `FullJoin` in `Route.ToggleArchive`.
- Corrected stale `net8.0` migration audit content.
- Micro-optimizations: static frozen lookup tables in `Utilities`, null-safe `CargoCount`.

## 3. Deferred

- Global nullable enablement remains incremental/file-by-file.
- Closed hierarchies, extension indexers, labeled break/continue, and collection-expression arguments remain optional.