# CHANGELOG 1.7.0.2 (20-12-2026)
* The slightly faulty handling of the scenario database has been fixed. Completed or failed scenarios are now marked correctly again

# CHANGELOG 1.7.0.1 (15-12-2026)
* Fixed scenario saving after editing
* Added more debug information and error handling for file manipulation

# CHANGELOG 1.7.0.0 (10-12-2026)
* Now the program startup command accepts parameters through which you can set the opening of a special route and an editing scenario window at once. Needed for external launch (TSC Check tool)
* Ported project to .NET 11 (net11.0-windows / net11.0)
* Removed explicit System.Configuration.ConfigurationManager reference
* Updated test packages to .NET 11 compatible versions
* Added CRC32/ZIP error handling for .ap archives
* New switchable Light/Dark UI system from .NET11
* New own rust-based .bin parcer replacing serz.exe dependency in some functions and speeding up search and vehicle existence
* Optimized vehicle .bin scanning: single .ap archive open per file, in-memory entry parsing, cached metadata, RailVehicles filtering, throttled progress
* Reduced native parser traversal overhead
* Modernized codebase for .NET 11/C# 15:
  * File-scoped namespaces reduce boilerplate and keep one namespace per file
  * Named tuples replace `Tuple<...>` in `AvailableVehicle`, `VehicleGenerator`, and `Utilities.GetUUIDLongs`, improving readability of capacity/UUID pairs
  * String interpolation replaces `string.Format` in vehicle paths, serializer temp names, and scenario backups
  * `VehicleAvailibilityResult` is now a `readonly record struct`, preventing accidental mutation and clarifying availability data
  * C# 15 union type (`NativeParseResult`) represents native vehicle metadata parsing as either successful metadata or an error, removing `bool` + `out` ambiguity
  * LINQ `FullJoin` merges scenario completion dictionaries in `Route.ToggleArchive` without manual key filtering
  * Source-generated `JsonSerializerContext` improves NativeSerz JSON deserialization and AOT/trimming readiness
  * `TsSerializer` uses .NET 11 `Process.RunAndCaptureTextAsync`/`RunAndCaptureText`, reducing pipe-deadlock risk while preserving 60s timeout and cancellation
  * Implicit usings enabled in the main project
  * Consistent `is`/`is not null` checks and blueprint-kind pattern matching in `AvailableVehicle`
  * Micro-optimizations: static frozen lookup tables in `Utilities`, null-safe `CargoCount`
  * Collection-expression arguments now pass explicit capacity/comparer in `Utilities` (visited set) and `Route.ToggleArchive` (scenario DB entries)
  * Nullable objects are now clearly defined in accordance with the latest practices
  * CSProj file cleaned from useless properties

# CHANGELOG 1.6.1.0 (05-01-2024)
* When selecting a missing vehicle, automatically focus the closest matching asset folder
* Add Dutch translation
* Improve Russian translation
* Add titles to `Change number` and `List all vehicles` windows

# CHANGELOG 1.6.0.0 (30-12-2023)
* Added ability to archive routes (AutoArchive)
* Added option to have symbols to show if scenarios are missing any stock on scenario list page
* Presets filter now also considers XML paths
* Enlarged `vehicle to be replaced` thumbnail
* Updated Russian translation
* Added an `Open manual` button
* Vehicle number now preserved if the new vehicle has no numbering list
* Moved the player train icon in front of the consist name

# CHANGELOG 1.5.1.0 (25-02-2023)
* Fix crash when listing scenarios on routes with no `Scenarios` dir
* Handle malformed `ScenarioProperties.xml`

# CHANGELOG 1.5.0.0 (22-02-2023)
* Vehicule number now preserved by default if involved in couple/uncouple operations
* Scenarios inside .ap files can now be viewed and edited
* Filters now search on input words individually
* Option to hide played scenarios added
* Fix Assets directory tree scrolling to previously selected item
* Scenario completion status now shown as `?` when SDBCache.bin is erroneous
* Italian language added
* Case now ignored when matching rolling stock paths

# CHANGELOG 1.4.0.0 (25-01-2023)
* Length of missing and available vehicles displayed
* Filters added for routes and scenarios lists
* Scenarios completion status now displayed
* Scenario author now displayed
* French language added
* Free roam and Quick drive scenarios now identified as such in the `Player train` field

# CHANGELOG 1.3.0.0 (21-12-2022)
* Option to apply rules to all stocks added
* The [LoSw] suffix is now a setting and can be modified or disabled
* Scenarios list now shows scenario informations (time of day, season, duration)
* Replacement rules and scanned vehicles can now be filtered with a text field
* App now has an icon :)
* Various quality of life improvements

# CHANGELOG 1.2.0.0 (23-11-2022)
* Automatically create replacement rules every time you hit Replace all (can be disabled with a ticking box)
* Vehicles missing but with existing replacement rules will now show with yellow dots, and an Apply all rules button is provided to apply all your rules at once
* Drastically speed up the scanning of .ap files by first looking for a RailVehicles folder (and only looking in it if there is one)
* Scanned vehicles list does not empty anymore when scanning a new folder
* Fixed some portals or waypoints breaking (those containing line returns, `Tonbridge Dn Fast` on the Chatham is your typical suspect)
* Edited scenarios now appended with a [LoSw] suffix
* Fixed crash when wagon blueprint does not feature a cCargoComponent
