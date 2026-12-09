# .NET 11 Migration Audit — LocoSwap

Date: 2026-12-09  
Scope: LocoSwap WPF app, LocoSwap.Language library, LocoSwap.Tests  
Current target: `net8.0-windows` / `net8.0`  
Proposed target: `net11.0-windows` / `net11.0`

## 1. Executive summary

- Migration is technically feasible: a trial build of all three projects against `net11.0-windows` / `net11.0` completes with **0 errors** and existing tests pass (2/2).
- The only build warning is `NU1510`: `System.Configuration.ConfigurationManager` is already provided by the .NET 11 shared framework and should no longer be referenced explicitly.
- .NET 11 is a **Standard Term Support (STS)** release (about 18–24 months of support). .NET 8 and .NET 9 reach end of support on **2026-11-10**. If long-term stability matters more than newest features, consider **.NET 10 LTS** (supported until 2028-11) instead.
- For this WPF desktop app the expected benefit is mainly **runtime/performance and reliability fixes**, plus C# 15 language features. WPF itself gets no new APIs in .NET 11 beyond bug fixes (mixed-mode assemblies, DWM, Fluent backdrop, weak events).

## 2. Should you upgrade to .NET 11?

**Yes, if:**
- You want to stay on a supported runtime after 2026-11-10.
- You want C# 15 (union types, closed hierarchies, collection expression arguments, extension indexers, labeled `break`/`continue`).
- You want runtime improvements (Runtime Async preview, JIT improvements, NativeAOT improvements) and WPF reliability fixes.
- Your deployment hardware meets the new minimum CPU requirements (x86-64-v2: SSE4.2, POPCNT, etc.).

**Consider .NET 10 LTS instead, if:**
- You depend on many third-party libraries that may lag on .NET 11.
- You have limited test coverage and want the smallest supported jump.
- You need support beyond ~2028-05.

**Risks specific to this app:**
- Deployment on older VMs/industrial hardware may fail due to new minimum CPU requirements.
- .NET 11 changed `double` → `decimal` conversion rounding (destination-type). This app has no `decimal` arithmetic, so impact is low, but re-check any future numeric code.
- CRC32 validation was added when reading ZIP entries. LocoSwap reads Train Simulator `.ap` archives; a corrupted archive that previously loaded may now throw `InvalidDataException`.
- `ZipArchive.CreateAsync` now eagerly loads entries (only relevant if async ZIP APIs are added later).

## 3. Required project changes

### 3.1 Target frameworks

| Project | File | From | To |
|---|---|---|---|
| LocoSwap | `LocoSwap/LocoSwap.csproj` | `net8.0-windows` | `net11.0-windows` |
| LocoSwap.Language | `LocoSwap.Language/LocoSwap.Language.csproj` | `net8.0` | `net11.0` |
| LocoSwap.Tests | `LocoSwap.Tests/LocoSwap.Tests.csproj` | `net8.0-windows` | `net11.0-windows` |

### 3.2 Package references

- Remove from `LocoSwap.csproj`:
  ```xml
  <PackageReference Include="System.Configuration.ConfigurationManager" Version="10.0.16" />
  ```
  (provided by the shared framework; currently emits `NU1510`).
- Update `Serilog.Sinks.Console` and `Serilog.Sinks.File` to versions tested against .NET 11.
- Update test packages:
  - `Microsoft.NET.Test.Sdk` from `17.8.0` to a .NET 11 compatible release.
  - `xunit` / `xunit.runner.visualstudio` to current stable releases.
  Note: VSTest no longer depends on `Newtonsoft.Json` in .NET 11; this app does not use it directly.
- Remove legacy `LocoSwap/packages.config` (targets `net48`, leftover from pre-.NET migration). It is not used by SDK-style projects.

### 3.3 App.config

`LocoSwap/App.config` references `System.Configuration.ConfigurationManager` with `Version=10.0.0.0`. Update both type strings to `Version=11.0.0.0` (assembly version in .NET 11 shared framework is `11.0.0.0`):

```xml
<sectionGroup name="userSettings" type="System.Configuration.UserSettingsGroup, System.Configuration.ConfigurationManager, Version=11.0.0.0, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51">
<section name="LocoSwap.Properties.Settings" type="System.Configuration.ClientSettingsSection, System.Configuration.ConfigurationManager, Version=11.0.0.0, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51" ... />
```

### 3.4 SDK / tooling

- Install .NET 11 SDK (`11.0.101` or newer) on dev machines and CI agents.
- Update `global.json` if the repo pins an SDK version.
- Use Visual Studio 2026 or VS Code + C# Dev Kit for full .NET 11 support.

## 4. Code-level changes and checks

### 4.1 ZIP archive reading (high priority)

Files: `AvailableVehicle.cs`, `MainWindow.xaml.cs`, `Route.cs`, `Scenario.cs`, `ScenarioEditWindow.xaml.cs`, `VehicleAvailibility.cs`.

All use `ZipFile.OpenRead` / `ZipArchive` synchronously. .NET 11 adds CRC32 validation on read. Wrap archive access in `try/catch (InvalidDataException)` and log/skip bad archives instead of crashing.

### 4.2 Process execution

`TsSerializer.cs` uses `Process.WaitForExitAsync()` (available since .NET 5) and sync reads. No API break, but consider .NET 11 process helpers (`Process.RunAndCapture` etc.) only if simplifying. Not required.

### 4.3 Serilog

`App.xaml.cs` configures Serilog. Verify sink versions and `Log.CloseAndFlush()` behavior. No code change required, but test log creation/archiving (`ArchivePreviousLog`).

### 4.4 WPF specifics

- `FrameworkElement.LanguageProperty.OverrideMetadata` and `XmlLanguage.GetLanguage` remain supported.
- `Microsoft.Win32.OpenFolderDialog` (used in `Utilities.ChangeTsPath`) is supported on .NET 6+.
- Self-contained publishing on .NET 11 automatically includes `ijwhost.dll` for mixed-mode assemblies. No manifest change needed.
- WPF weak-event fixes in .NET 11 address `WeakEventTable.Purge` enumeration issues. If `EnableWeakEventMemoryImprovements` is enabled, verify no regressions.

### 4.5 Language/nullable settings

- `LocoSwap.csproj` has `ImplicitUsings=disable`, `Nullable=disable`.
- `LocoSwap.Language.csproj` has `ImplicitUsings=enable`, `Nullable=enable`.
- No change required for .NET 11. Optional modernization: enable nullable in main project and fix warnings.

### 4.6 Settings migration

`App.xaml.cs` contains legacy settings migration from .NET Framework `user.config`. Keep as-is; verify `Settings.Default.Upgrade()` still works on .NET 11. Test on a machine with old settings.

## 5. Breaking changes to review (8 → 11)

Review the full list for versions crossed (.NET 9, .NET 10, .NET 11), not only .NET 11. Most relevant categories for this app:

- **Core libraries**
  - CRC32 validation when reading ZIP entries (behavioral).
  - `ZipArchive.CreateAsync` eagerly loads entries (behavioral).
  - `DeflateStream`/`GZipStream` write headers/footers for empty payload.
  - `Math.Round`/`MathF.Round` correctly rounded results (app uses `Math.Round(float, 2)` in `Vehicle.cs`).
  - `Environment.TickCount` consistency with Windows timeout (used in `StaticRandom`).
  - `Assembly.GetCallingAssembly` behavior when stack trace support disabled.
- **JIT/runtime**
  - Updated minimum hardware requirements (x86-64-v2).
  - Floating-point conversions to small integral types are saturating.
- **SDK/MSBuild**
  - NuGet restore no longer searches global packages folder for a higher version.
  - `NU1703` warns for packages using deprecated MonoAndroid assets (not applicable).
- **WPF**
  - No source-breaking changes listed; only reliability fixes.

Not applicable to this app: ASP.NET Core, MAUI, containers, cryptography, networking, EF Core.

## 6. Optional modernization (not required for migration)

- Adopt C# 15 features (union types for scenario/vehicle states, collection expression arguments).
- Enable Runtime Async preview:
  ```xml
  <PropertyGroup>
    <Features>runtime-async=on</Features>
  </PropertyGroup>
  ```
  Test dependencies and diagnostics before adopting.
- Enable nullable reference types in `LocoSwap.csproj`.
- Replace legacy `packages.config` artifacts and unused `WindowsAPICodePack` references (not referenced in code).
- Add `Directory.Build.props` to centralize TFM and analyzer settings.

## 7. Validation plan

1. Update TFMs and packages.
2. `dotnet restore LocoSwap.sln`
3. `dotnet build LocoSwap.sln` (expect 0 errors; resolve NU1510).
4. `dotnet test LocoSwap.Tests/LocoSwap.Tests.csproj`.
5. Run app manually:
   - Select TS path, load route/scenario.
   - Read .ap archives (routes, scenarios, vehicles).
   - Serialize/deserialize via `serz.exe`.
   - Settings upgrade path.
   - Log archiving.
6. Test on minimum supported hardware / VM.
7. Test self-contained publish if used.

## 8. Rollback

- Keep a branch with `net8.0-windows` until validation passes.
- .NET 8 support ends 2026-11-10; if migration slips, move to .NET 10 LTS as interim.
- Revert TFM and package versions; `App.config` version strings revert to `10.0.0.0`.

## 9. Checklist

- [ ] Update `LocoSwap.csproj` TFM to `net11.0-windows`
- [ ] Update `LocoSwap.Language.csproj` TFM to `net11.0`
- [ ] Update `LocoSwap.Tests.csproj` TFM to `net11.0-windows`
- [ ] Remove `System.Configuration.ConfigurationManager` PackageReference
- [ ] Update `App.config` ConfigurationManager version to `11.0.0.0`
- [ ] Update Serilog and test package versions
- [ ] Remove legacy `packages.config`
- [ ] Add CRC32/ZIP error handling
- [ ] Run build + tests
- [ ] Manual smoke test
- [ ] Update CI SDK
