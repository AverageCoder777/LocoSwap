# LocoSwap
Utility to swap rolling stock of DTG's Train Simulator Classic scenarios.

App icon legal mention :
[Architecture et ville icônes créées par Freepik - Flaticon](https://www.flaticon.com/fr/icones-gratuites/architecture-et-ville)

## Build

Requires .NET 11 SDK (or newer) for clean (non-contained) version.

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
