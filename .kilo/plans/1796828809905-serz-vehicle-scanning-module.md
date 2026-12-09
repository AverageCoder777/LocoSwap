# Plan: Rust `serz` vehicle-scanning module for LocoSwap

## Goal

Replace LocoSwap's slow `serz.exe` process-based conversion of **vehicle `.bin` files** with a reusable Rust native module built from the existing `serz` parser. The module must parse vehicle blueprints directly into structured metadata, without creating intermediate XML, and be safe to call from multiple threads. Only the **vehicle discovery/scan** path changes; route, scenario, and save paths remain on the legacy serializer.

## Current behavior

- `LocoSwap/Utilities.cs` resolves `serz.exe` from the Train Simulator path (`GetSerzPath`).
- `LocoSwap/TsSerializer.cs` spawns `serz.exe` per file, copies `.bin` to temp, waits up to 60s, and returns a temp `.xml` path.
- `LocoSwap/XmlDocumentLoader.cs` loads that XML.
- `LocoSwap/AvailableVehicle.cs` (`InitializeAsync`) converts `.bin -> XML -> XDocument`, then extracts:
  - blueprint kind (`cEngineBlueprint`, `cWagonBlueprint`, `cTenderBlueprint`, `cReskinBlueprint`);
  - `Name`, preferred `DisplayName`, `CollisionLength`;
  - reskin target provider/product/blueprint from `ReskinAssetBpId`;
  - `EntityCount` from `cEntityContainerBlueprint-sChild`;
  - `CargoComponents` from `CargoDef`;
  - `NumberingList` CSV path from `NumberingList/cCSVContainer/CsvFile`.
- `LocoSwap/ScenarioEditWindow.xaml.cs` already scans loose `.bin` and `.ap` entries with `SemaphoreSlim(dop)` and `AvailableVehicle.CreateAsync`, so the bottleneck is per-file process startup plus XML disk I/O.

## Rust capability to reuse

- `TSC-Check-Tool/src/common/serz` contains `SerzReader`, `SerzNode`, and direct AST traversal.
- `TSC-Check-Tool/src/assets/checker.rs::extract_asset_references_from_serz` demonstrates parsing `.bin` bytes directly with `SerzReader::new(&bytes).parse()` and walking `SerzNode` without XML.
- The same approach can extract vehicle metadata directly.

## Proposed module

Create a new Rust crate:

```text
E:\Документы\GitHub\LocoSwap\native\locoswap_serz\
  Cargo.toml
  src/lib.rs
  src/serz/        # copied/adapted from TSC-Check-Tool/src/common/serz
  src/vehicle.rs   # vehicle metadata extraction
  src/ffi.rs       # C ABI
```

`Cargo.toml`:

```toml
[package]
name = "locoswap_serz"
version = "0.1.0"
edition = "2024"

[lib]
crate-type = ["cdylib", "rlib"]

[dependencies]
serde = { version = "1", features = ["derive"] }
serde_json = "1"
```

Only `serde`/`serde_json` are required for the vehicle path. `rayon` is optional and not needed if batching stays in C#. The parser itself is stateless and reentrant.

## FFI contract

```rust
#[repr(C)]
pub enum LsSerzStatus {
    Ok = 0,
    InvalidArgument = 1,
    IoError = 2,
    ParseError = 3,
    NotVehicle = 4,
    Panic = 5,
}

#[no_mangle]
pub extern "C" fn ls_serz_free_string(ptr: *mut c_char);

#[no_mangle]
pub extern "C" fn ls_serz_parse_vehicle_bin(
    path: *const c_char,
    language: *const c_char,   // e.g. "en", "ru"; empty = default English
    out_json: *mut *mut c_char,
) -> LsSerzStatus;

#[no_mangle]
pub extern "C" fn ls_serz_parse_vehicle_bytes(
    data: *const u8,
    len: usize,
    language: *const c_char,
    out_json: *mut *mut c_char,
) -> LsSerzStatus;
```

Rules:
- Every exported function wraps its body in `std::panic::catch_unwind`.
- On success, allocate a NUL-terminated UTF-8 JSON string with `CString::into_raw`/`Box::into_raw` and return it through `out_json`.
- C# must release it with `ls_serz_free_string`.
- No global mutable state; each call creates its own `SerzReader`.
- Paths are UTF-8. C# passes `Marshal.StringToCoTaskMemUTF8` or uses `DllImport` charset with manual conversion.

## JSON schema

```json
{
  "blueprintKind": "Engine|Wagon|Tender|Reskin|Unknown",
  "name": "string",
  "displayName": {
    "English": "string",
    "French": "string"
  },
  "preferredDisplayName": "string",
  "length": 12.34,
  "entityCount": 0,
  "cargo": [
    { "capacity": "string", "altEncoding": "string" }
  ],
  "numberingListPath": "string",
  "isReskin": false,
  "reskin": {
    "provider": "string",
    "product": "string",
    "blueprintId": "string"
  }
}
```

`preferredDisplayName` uses the same language preference order as `Utilities.DetermineDisplayName`, with the requested language passed in. `displayName` preserves all language entries so C# can rebuild the `Localisation-cUserLocalisedString` XElement needed by `Scenario.ReplaceVehicle`.

## C# integration

Add `LocoSwap/NativeSerz.cs`:

```csharp
static class NativeSerz
{
    [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
    static extern int ls_serz_parse_vehicle_bin(IntPtr path, IntPtr language, out IntPtr outJson);

    [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
    static extern void ls_serz_free_string(IntPtr ptr);

    public static bool TryParseVehicleBin(string path, string language, out VehicleBinMetadata metadata, out string error);
}
```

Add DTOs:
- `VehicleBinMetadata`
- `NativeCargoMetadata`
- `NativeReskinMetadata`

Modify `AvailableVehicle.InitializeAsync`:
1. Keep existing provider/product/blueprint initialization from `binPath`.
2. Resolve `actualBinPath` (including `.ap` extraction) as today.
3. Try `NativeSerz.TryParseVehicleBin(actualBinPath, Settings.Default.Language, ...)`.
4. On success:
   - set `Name`, `DisplayName = metadata.PreferredDisplayName`, `Length`, `Type`, `EntityCount`, `CargoComponents`, `NumberingList`.
   - rebuild `_nameLocalisedString` from `metadata.DisplayName`.
   - if reskin, read reskin provider/product/blueprint from metadata; then recursively call the native parser on `Path.ChangeExtension(XmlPath, "bin")` to fill `Type`, `EntityCount`, `CargoComponents`, `NumberingList` for the main vehicle (same as current behavior).
5. On missing DLL / non-zero status / exception, fall back to the current `TsSerializer.LoadAsync` path so functionality is preserved during migration.
6. Keep `VehicleAvailibility.GetNumberingList(location)` for CSV parsing; only the vehicle `.bin` parse changes.

`ScenarioEditWindow.xaml.cs` needs no structural change; it already calls `AvailableVehicle.CreateAsync` under a semaphore. Optionally increase `dop` or switch to `Parallel.ForEach` with `MaxDegreeOfParallelism`, but keep cancellation checks.

## Build and deployment

- Build Rust with `cargo build --release` in `native/locoswap_serz`.
- Copy `target/release/locoswap_serz.dll` to the LocoSwap output directory.
- Add an MSBuild target in `LocoSwap.csproj`:

```xml
<Target Name="BuildNativeSerz" BeforeTargets="Build">
  <Exec Command="cargo build --release" WorkingDirectory="$(MSBuildThisFileDirectory)..\native\locoswap_serz" />
  <Copy SourceFiles="$(MSBuildThisFileDirectory)..\native\locoswap_serz\target\release\locoswap_serz.dll" DestinationFolder="$(TargetDir)" SkipUnchangedFiles="true" />
</Target>
```

- Add the DLL as content in publish scripts if self-contained publishing is used.
- If Rust toolchain is unavailable in an environment, the fallback path keeps the app working, but release builds should require the DLL.

## Thread safety and performance

- No locks or shared caches in Rust.
- C# keeps `SemaphoreSlim` scan orchestration; native calls are fast and synchronous.
- Wrap native calls in `Task.Run(..., cancellationToken)` inside `AvailableVehicle.CreateAsync` when invoked from scan tasks, so the async scan threads are not blocked.
- Cancellation remains cooperative: a native parse that has started cannot be aborted, but files are small and parse time is expected to be much lower than process startup.

## Migration and compatibility

- Keep `TsSerializer`, `XmlDocumentLoader`, and old `AvailableVehicle` XML path as fallback.
- Add a setting or compile-time flag `UseNativeSerz` (default true) for rollback.
- Do not change scenario editing, saving, or route scanning.
- Preserve `NameLocalisedString` by reconstructing it from JSON language entries.

## Risks

- Rust parser must exactly preserve TS serialization quirks; reuse the proven `SerzReader` rather than reimplementing.
- `gettext!` calls in copied TSC code must be replaced with `format!` or removed; the vehicle module should not depend on i18n.
- Native DLL architecture must match the .NET process (x64).
- `.ap` extraction still happens in C# before native parsing.
- If the DLL is missing, fallback must be transparent and logged.

## Validation

1. `cargo test` in `native/locoswap_serz` with sample vehicle `.bin` files covering engine, wagon, tender, and reskin.
2. Compare native metadata against the legacy `TsSerializer` path for a sample set of vehicles (name, display name, length, entity count, cargo, numbering path, reskin data).
3. `dotnet build LocoSwap.sln` with the native build target.
4. Run LocoSwap vehicle scan and verify:
   - scan time reduction;
   - no temp XML files created for vehicle discovery;
   - `.ap` and loose `.bin` scans both work;
   - reskin vehicles still load main vehicle metadata;
   - replacement flow still has `NameLocalisedString`.
5. Test cancellation during scan.
6. Test missing-DLL fallback.

## Open questions

- Should the native module also return raw `DisplayName` XML for perfect round-tripping, or is a language map sufficient? Recommended: language map plus reconstruction in C#.
- Should `NumberingList` CSV parsing also move to Rust later? Recommended: out of scope for this plan; keep existing C# CSV loader.
```

Then call open_plan and plan_exit. Need ensure not implement. We'll write file.<|end|><|start|><|start|>assistant to=write<|channel|>analysis <|constrain|>xml<|message|><rfl:parameter name="content">
# Plan: Rust `serz` vehicle-scanning module for LocoSwap

## Goal

Replace LocoSwap's slow `serz.exe` process-based conversion of **vehicle `.bin` files** with a reusable Rust native module built from the existing `serz` parser. The module must parse vehicle blueprints directly into structured metadata, without creating intermediate XML, and be safe to call from multiple threads. Only the **vehicle discovery/scan** path changes; route, scenario, and save paths remain on the legacy serializer.

## Current behavior

- `LocoSwap/Utilities.cs` resolves `serz.exe` from the Train Simulator path (`GetSerzPath`).
- `LocoSwap/TsSerializer.cs` spawns `serz.exe` per file, copies `.bin` to temp, waits up to 60s, and returns a temp `.xml` path.
- `LocoSwap/XmlDocumentLoader.cs` loads that XML.
- `LocoSwap/AvailableVehicle.cs` (`InitializeAsync`) converts `.bin -> XML -> XDocument`, then extracts:
  - blueprint kind (`cEngineBlueprint`, `cWagonBlueprint`, `cTenderBlueprint`, `cReskinBlueprint`);
  - `Name`, preferred `DisplayName`, `CollisionLength`;
  - reskin target provider/product/blueprint from `ReskinAssetBpId`;
  - `EntityCount` from `cEntityContainerBlueprint-sChild`;
  - `CargoComponents` from `CargoDef`;
  - `NumberingList` CSV path from `NumberingList/cCSVContainer/CsvFile`.
- `LocoSwap/ScenarioEditWindow.xaml.cs` already scans loose `.bin` and `.ap` entries with `SemaphoreSlim(dop)` and `AvailableVehicle.CreateAsync`, so the bottleneck is per-file process startup plus XML disk I/O.

## Rust capability to reuse

- `TSC-Check-Tool/src/common/serz` contains `SerzReader`, `SerzNode`, and direct AST traversal.
- `TSC-Check-Tool/src/assets/checker.rs::extract_asset_references_from_serz` demonstrates parsing `.bin` bytes directly with `SerzReader::new(&bytes).parse()` and walking `SerzNode` without XML.
- The same approach can extract vehicle metadata directly.

## Proposed module

Create a new Rust crate:

```text
E:\Документы\GitHub\LocoSwap\native\locoswap_serz\
  Cargo.toml
  src/lib.rs
  src/serz/        # copied/adapted from TSC-Check-Tool/src/common/serz
  src/vehicle.rs   # vehicle metadata extraction
  src/ffi.rs       # C ABI
```

`Cargo.toml`:

```toml
[package]
name = "locoswap_serz"
version = "0.1.0"
edition = "2024"

[lib]
crate-type = ["cdylib", "rlib"]

[dependencies]
serde = { version = "1", features = ["derive"] }
serde_json = "1"
```

Only `serde`/`serde_json` are required for the vehicle path. `rayon` is optional and not needed if batching stays in C#. The parser itself is stateless and reentrant.

## FFI contract

```rust
#[repr(C)]
pub enum LsSerzStatus {
    Ok = 0,
    InvalidArgument = 1,
    IoError = 2,
    ParseError = 3,
    NotVehicle = 4,
    Panic = 5,
}

#[no_mangle]
pub extern "C" fn ls_serz_free_string(ptr: *mut c_char);

#[no_mangle]
pub extern "C" fn ls_serz_parse_vehicle_bin(
    path: *const c_char,
    language: *const c_char,   // e.g. "en", "ru"; empty = default English
    out_json: *mut *mut c_char,
) -> LsSerzStatus;

#[no_mangle]
pub extern "C" fn ls_serz_parse_vehicle_bytes(
    data: *const u8,
    len: usize,
    language: *const c_char,
    out_json: *mut *mut c_char,
) -> LsSerzStatus;
```

Rules:
- Every exported function wraps its body in `std::panic::catch_unwind`.
- On success, allocate a NUL-terminated UTF-8 JSON string with `CString::into_raw`/`Box::into_raw` and return it through `out_json`.
- C# must release it with `ls_serz_free_string`.
- No global mutable state; each call creates its own `SerzReader`.
- Paths are UTF-8. C# passes `Marshal.StringToCoTaskMemUTF8` or uses `DllImport` charset with manual conversion.

## JSON schema

```json
{
  "blueprintKind": "Engine|Wagon|Tender|Reskin|Unknown",
  "name": "string",
  "displayName": {
    "English": "string",
    "French": "string"
  },
  "preferredDisplayName": "string",
  "length": 12.34,
  "entityCount": 0,
  "cargo": [
    { "capacity": "string", "altEncoding": "string" }
  ],
  "numberingListPath": "string",
  "isReskin": false,
  "reskin": {
    "provider": "string",
    "product": "string",
    "blueprintId": "string"
  }
}
```

`preferredDisplayName` uses the same language preference order as `Utilities.DetermineDisplayName`, with the requested language passed in. `displayName` preserves all language entries so C# can rebuild the `Localisation-cUserLocalisedString` XElement needed by `Scenario.ReplaceVehicle`.

## C# integration

Add `LocoSwap/NativeSerz.cs`:

```csharp
static class NativeSerz
{
    [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
    static extern int ls_serz_parse_vehicle_bin(IntPtr path, IntPtr language, out IntPtr outJson);

    [DllImport("locoswap_serz", CallingConvention = CallingConvention.Cdecl)]
    static extern void ls_serz_free_string(IntPtr ptr);

    public static bool TryParseVehicleBin(string path, string language, out VehicleBinMetadata metadata, out string error);
}
```

Add DTOs:
- `VehicleBinMetadata`
- `NativeCargoMetadata`
- `NativeReskinMetadata`

Modify `AvailableVehicle.InitializeAsync`:
1. Keep existing provider/product/blueprint initialization from `binPath`.
2. Resolve `actualBinPath` (including `.ap` extraction) as today.
3. Try `NativeSerz.TryParseVehicleBin(actualBinPath, Settings.Default.Language, ...)`.
4. On success:
   - set `Name`, `DisplayName = metadata.PreferredDisplayName`, `Length`, `Type`, `EntityCount`, `CargoComponents`, `NumberingList`.
   - rebuild `_nameLocalisedString` from `metadata.DisplayName`.
   - if reskin, read reskin provider/product/blueprint from metadata; then recursively call the native parser on `Path.ChangeExtension(XmlPath, "bin")` to fill `Type`, `EntityCount`, `CargoComponents`, `NumberingList` for the main vehicle (same as current behavior).
5. On missing DLL / non-zero status / exception, fall back to the current `TsSerializer.LoadAsync` path so functionality is preserved during migration.
6. Keep `VehicleAvailibility.GetNumberingList(location)` for CSV parsing; only the vehicle `.bin` parse changes.

`ScenarioEditWindow.xaml.cs` needs no structural change; it already calls `AvailableVehicle.CreateAsync` under a semaphore. Optionally increase `dop` or switch to `Parallel.ForEach` with `MaxDegreeOfParallelism`, but keep cancellation checks.

## Build and deployment

- Build Rust with `cargo build --release` in `native/locoswap_serz`.
- Copy `target/release/locoswap_serz.dll` to the LocoSwap output directory.
- Add an MSBuild target in `LocoSwap.csproj`:

```xml
<Target Name="BuildNativeSerz" BeforeTargets="Build">
  <Exec Command="cargo build --release" WorkingDirectory="$(MSBuildThisFileDirectory)..\native\locoswap_serz" />
  <Copy SourceFiles="$(MSBuildThisFileDirectory)..\native\locoswap_serz\target\release\locoswap_serz.dll" DestinationFolder="$(TargetDir)" SkipUnchangedFiles="true" />
</Target>
```

- Add the DLL as content in publish scripts if self-contained publishing is used.
- If Rust toolchain is unavailable in an environment, the fallback path keeps the app working, but release builds should require the DLL.

## Thread safety and performance

- No locks or shared caches in Rust.
- C# keeps `SemaphoreSlim` scan orchestration; native calls are fast and synchronous.
- Wrap native calls in `Task.Run(..., cancellationToken)` inside `AvailableVehicle.CreateAsync` when invoked from scan tasks, so the async scan threads are not blocked.
- Cancellation remains cooperative: a native parse that has started cannot be aborted, but files are small and parse time is expected to be much lower than process startup.

## Migration and compatibility

- Keep `TsSerializer`, `XmlDocumentLoader`, and old `AvailableVehicle` XML path as fallback.
- Add a setting or compile-time flag `UseNativeSerz` (default true) for rollback.
- Do not change scenario editing, saving, or route scanning.
- Preserve `NameLocalisedString` by reconstructing it from JSON language entries.

## Risks

- Rust parser must exactly preserve TS serialization quirks; reuse the proven `SerzReader` rather than reimplementing.
- `gettext!` calls in copied TSC code must be replaced with `format!` or removed; the vehicle module should not depend on i18n.
- Native DLL architecture must match the .NET process (x64).
- `.ap` extraction still happens in C# before native parsing.
- If the DLL is missing, fallback must be transparent and logged.

## Validation

1. `cargo test` in `native/locoswap_serz` with sample vehicle `.bin` files covering engine, wagon, tender, and reskin.
2. Compare native metadata against the legacy `TsSerializer` path for a sample set of vehicles (name, display name, length, entity count, cargo, numbering path, reskin data).
3. `dotnet build LocoSwap.sln` with the native build target.
4. Run LocoSwap vehicle scan and verify:
   - scan time reduction;
   - no temp XML files created for vehicle discovery;
   - `.ap` and loose `.bin` scans both work;
   - reskin vehicles still load main vehicle metadata;
   - replacement flow still has `NameLocalisedString`.
5. Test cancellation during scan.
6. Test missing-DLL fallback.

## Open questions

- Should the native module also return raw `DisplayName` XML for perfect round-tripping, or is a language map sufficient? Recommended: language map plus reconstruction in C#.
- Should `NumberingList` CSV parsing also move to Rust later? Recommended: out of scope for this plan; keep existing C# CSV loader.
```

path: E:\Документы\GitHub\LocoSwap\.kilo\plans\1796828809905-serz-vehicle-scanning-module.md