# .NET 11 / C# 15 Modernization Audit and Adoption Plan

Date: 2026-12-09
Scope: `LocoSwap` WPF app, `LocoSwap.Language`, `LocoSwap.Tests`
Status: Planning only; no source changes in this task.

## 1. Goal

Assess how much of the codebase already uses .NET 11 runtime/library features and C# 15 language features, then define a phased, low-risk adoption plan. The plan prioritizes behavior-preserving modernization first and defers preview/unstable features.

## 2. Current state

- Target frameworks are already `net11.0-windows` / `net11.0`; `NET11_MIGRATION_AUDIT.md` is stale because it still describes the repo as `net8.0-windows` / `net8.0`.
- C# 15 is the default language version for `net11.0` projects. No explicit `LangVersion` is set.
- `LocoSwap.csproj`: `ImplicitUsings=disable`, `Nullable=disable`.
- `LocoSwap.Language.csproj`: `ImplicitUsings=enable`, `Nullable=enable`.
- Already used modern syntax:
  - Collection expressions: `Utilities.sourceArray`, `List<string> list = []`.
  - Switch expressions: `App.SetLanguageDictionary`.
  - `??=`, `Random.Shared`, `File.Move(..., overwrite: true)`, target-typed `new`, `using var`.
  - `InvalidDataException` handling around several ZIP reads.
- Not yet used:
  - File-scoped namespaces, records, `init`/`required`, primary constructors.
  - C# 15 union types, closed hierarchies, collection expression arguments, extension indexers, labeled `break`/`continue`.
  - .NET 11 process run-and-capture APIs, LINQ `FullJoin`/tuple joins, `EqualityComparer.Create`, source-generated JSON, in-memory stream adapters, Zstandard.
- Tests are minimal: 2 xUnit tests in `LogicTests.cs`.

## 3. Findings by area

### 3.1 Language hygiene

- All hand-written `.cs` files use block-scoped namespaces. Generated designer files should remain untouched.
- `Vehicle`, `ModelBase`, DTOs, and result structs still use verbose property/backing-field patterns. C# 14 `field` and primary constructors are not used.
- `Tuple<...>` is used in `AvailableVehicle`, `VehicleGenerator`, `Utilities.GetUUIDLongs`, and scenario scanning code. Named tuples or small records would be clearer.
- `string.Format` is still used in `Vehicle`, `Utilities`, `TsSerializer`, and XAML code-behind.
- `VehicleAvailibilityResult` is a mutable public struct with public fields; a `readonly struct` or record struct would be safer.

### 3.2 .NET 11 library adoption

- `TsSerializer` manually creates `Process`, redirects streams, awaits output, and handles timeout. .NET 11 `Process.RunAndCaptureTextAsync` can replace most of this and reduce pipe-deadlock risk.
- ZIP CRC32 validation is already handled in several places, but every `ZipFile.OpenRead` / `ZipArchive` access path should be audited for `InvalidDataException`.
- `System.Text.Json` deserialization in `NativeSerz` uses runtime reflection. A `JsonSerializerContext` would improve trimming/AOT readiness and can be extended when unions are introduced.
- `Route.ToggleArchive` merges scenario completion dictionaries manually; LINQ tuple-returning joins / `FullJoin` may simplify reconciliation.
- `ModelBase.SetProperty` uses `EqualityComparer<T>.Default`; no change needed unless key-based comparers are introduced.
- Zstandard, in-memory stream adapters, and IEEE decimal types are not needed by current functionality and should remain out of scope unless a concrete use case appears.

### 3.3 C# 15 feature candidates

- Union types: candidate for parse/load results where code currently uses `bool` + `out` parameters or thrown exceptions, e.g. `NativeSerz.TryParseVehicleBin`, vehicle availability outcomes, scenario load results. This is a larger API change.
- Closed hierarchies: candidate for `Vehicle` subclasses only after separating concrete base behavior from abstract hierarchy. Not suitable directly because `Vehicle` is instantiated directly.
- Collection expression arguments: candidate for `HashSet<string>(StringComparer.OrdinalIgnoreCase)` and capacity-sized lists in scanning code.
- Extension indexers: candidate for `IEnumerable<XElement>` / vehicle list indexing in scenario editing, but optional.
- Labeled `break`/`continue`: candidate for nested scanning loops in `ScenarioEditWindow` and `AvailableVehicle`.
- Memory safety: remains preview; do not enable in production without a separate experimental branch.

## 4. Phased plan

### Phase 0: Baseline and audit correction

1. Update `NET11_MIGRATION_AUDIT.md` to reflect completed `net11.0` targets and current package versions.
2. Add a `Directory.Build.props` only if desired for central TFM/analyzer settings; otherwise keep project-level settings.
3. Record baseline: build all projects and run `LocoSwap.Tests`.
4. Keep a rollback branch based on the last known-good `net8.0` state.

Affected files:
- `NET11_MIGRATION_AUDIT.md`
- Optional new `Directory.Build.props`

### Phase 1: Low-risk language modernization

1. Convert hand-written files to file-scoped namespaces, excluding generated designer files.
2. Replace `Tuple<...>` with named tuples in:
   - `AvailableVehicle.CargoComponents`
   - `VehicleGenerator.GenerateVehicle`
   - `Utilities.GetUUIDLongs`
3. Replace `string.Format` with interpolation in `Vehicle`, `Utilities`, `TsSerializer`, and XAML code-behind.
4. Convert `VehicleAvailibilityResult` to a `readonly struct` or record struct with init-only properties.
5. Apply collection expressions and collection expression arguments where capacity/comparer is known.
6. Use pattern matching for blueprint-kind and blueprint-name branches in `AvailableVehicle`.
7. Use `is not null` / `is null` consistently in touched files.

Affected files:
- `LocoSwap/Utilities.cs`
- `LocoSwap/ModelBase.cs`
- `LocoSwap/Vehicle.cs`
- `LocoSwap/AvailableVehicle.cs`
- `LocoSwap/VehicleGenerator.cs`
- `LocoSwap/VehicleAvailibility.cs`
- `LocoSwap/Scenario.cs`
- `LocoSwap/ScenarioEditWindow.xaml.cs`
- `LocoSwap/TsSerializer.cs`

### Phase 2: .NET 11 library adoption

1. Refactor `TsSerializer.BinToXmlAsync` and `TsSerializer.Save` to evaluate `Process.RunAndCaptureTextAsync` / `Process.RunAndCaptureText`. Preserve cancellation, timeout, and process termination behavior. Keep the current implementation as fallback until tests pass.
2. Audit all ZIP access points and ensure each `ZipFile.OpenRead` / `ZipArchive` usage is wrapped in `try/catch (InvalidDataException)` with useful logging:
   - `AvailableVehicle.cs`
   - `MainWindow.xaml.cs`
   - `Route.cs`
   - `Scenario.cs`
   - `ScenarioEditWindow.xaml.cs`
   - `VehicleAvailibility.cs`
3. Add a `JsonSerializerContext` for `NativeSerz` DTOs and use it in `TryParseVehicleBin` / `TryParseVehicleBytes`.
4. Evaluate replacing manual dictionary merging in `Route.ToggleArchive` with LINQ `FullJoin` or tuple-returning joins.
5. Keep Zstandard, in-memory stream adapters, and decimal types out of scope unless a concrete requirement appears.

Affected files:
- `LocoSwap/TsSerializer.cs`
- `LocoSwap/NativeSerz.cs`
- `LocoSwap/Route.cs`
- ZIP-reading files listed above

### Phase 3: C# 15-specific adoption

1. Introduce union types for one low-risk result path first, e.g. native vehicle metadata parsing, and update callers/tests.
2. Introduce closed hierarchies only after creating an abstract base and preserving concrete instantiation/binding requirements.
3. Apply extension indexers only where they remove repeated `.ElementAt` indexing and improve readability.
4. Apply labeled `break`/`continue` to nested scanning loops after confirming control-flow equivalence.
5. Keep memory-safety preview features in a separate experimental branch.

Affected files:
- `LocoSwap/NativeSerz.cs`
- `LocoSwap/AvailableVehicle.cs`
- `LocoSwap/ScenarioEditWindow.xaml.cs`
- New or modified domain result types as needed

### Phase 4: Nullable and implicit usings

1. Enable `Nullable=enable` in `LocoSwap.csproj` either globally or file-by-file for touched files.
2. Enable `ImplicitUsings=enable` and remove redundant usings.
3. Fix warnings; do not suppress broadly except for generated files.
4. Add/expand tests for null-sensitive utilities such as `Utilities.DetermineDisplayName`.

Affected files:
- `LocoSwap/LocoSwap.csproj`
- All hand-written `.cs` files under `LocoSwap/`

## 5. Validation

1. `dotnet restore LocoSwap.sln`
2. `dotnet build LocoSwap.sln`
3. `dotnet test LocoSwap.Tests/LocoSwap.Tests.csproj`
4. Manual smoke test:
   - Select TS path
   - Load route and scenario
   - Read vehicles from disk and `.ap` archives
   - Replace/insert/remove vehicles
   - Save scenario
   - Settings upgrade and log archiving
5. Test corrupted `.ap` archive handling (`InvalidDataException` path).
6. If self-contained publishing is used, test on minimum supported CPU.

## 6. Risks

- Enabling nullable globally may expose latent null-reference issues across WPF code-behind.
- Union/closed-hierarchy refactors can affect data binding and serialization.
- `Process.RunAndCaptureTextAsync` timeout and cancellation semantics must be verified before removing manual process code.
- Preview memory-safety features are not production-ready.
- .NET 11 is STS; if support lifetime matters more than newest features, .NET 10 LTS remains the fallback.

## 7. Open questions

- Should nullable be enabled globally or only in newly touched files?
- Should union types be adopted for domain results now, or deferred until the API stabilizes?
- Is .NET 11 STS acceptable, or should the project standardize on .NET 10 LTS for longer support?
- Should `Directory.Build.props` be introduced, or should settings remain project-local?
