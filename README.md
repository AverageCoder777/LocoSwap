# LocoSwap
Utility to swap rolling stock of DTG's Train Simulator Classic scenarios.

App icon legal mention :
[Architecture et ville icônes créées par Freepik - Flaticon](https://www.flaticon.com/fr/icones-gratuites/architecture-et-ville)

A fork version translated to .NET11/C#15 and the Windows 11 design. Multiple code optimizations have been performed, and own rust bin file parser has been added, which runs many times faster than the original TSC serz.exe.

## Build for non-contained non-publish versions

Requires .NET 11 SDK (or newer).

```powershell
dotnet build LocoSwap\LocoSwap.csproj -c Release
```

## Run

```powershell
dotnet run --project LocoSwap\LocoSwap.csproj
```

## Publish

```powershell
dotnet publish LocoSwap\LocoSwap.csproj -c Release -r win-x64 --self-contained false
```
