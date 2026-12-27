# Odyssey–Chemfuel Network Bridge

Clean-room RimWorld **1.7** (`.NET 10` / Waylith) bridge connecting **Vanilla Chemfuel Expanded** (`VCHE_ChemfuelNet`) pipe storages with **Odyssey**'s `Building_GravEngine` — without stripping `CompRefuelable` from vanilla or modded gravship tanks (including `GravTech`'s 2,500-capacity tank) and without polluting unrelated `PipeSystem` saves.

## Features
- **Dual-pool fuel aggregation (`TotalFuel` & `MaxFuel`):** Sums both linked `CompRefuelable` tanks and eligible `VCHE_ChemfuelNet` storages with `thingIDNumber` double-count exclusion.
- **Non-destructive `ConsumeFuel(PlanetTile)`:** Zero `return false` overrides, zero direct `cooldownCompleteTick` mutation, and atomic shortfall protection.
- **Configurable consumption priority:** `PipeFirst` (default), `PhysicalTanksFirst`, or `Proportional`, plus optional map-wide vs. gravship-footprint pipe filtering.
- **Additive XML patches:** Preserves `CompProperties_Refuelable` and third-party comps on `ChemfuelTank` and `LargeChemfuelTank` so manual hauling (`Haul Smarter` / vanilla) continues working and removing the mod mid-save preserves tank fuel.
- **Scoped legacy save migration:** Imports `<fuel>` only during `LoadSaveMode.LoadingVars` on `ChemfuelTank` and `LargeChemfuelTank` — zero stray tags written to `Helixien`, `NutrientPaste`, `Deepchem`, or empty storages.
- **Zero tick overhead** and **zero hard assembly references** to `VEF.dll` / `PipeSystem.dll`.

## Building & Testing
```powershell
dotnet build Source/OdysseyChemfuelBridge.sln -c Release
dotnet test Source/OdysseyChemfuelBridge.sln -c Release
```
Local RimWorld deployment is strictly opt-in (`-p:SkipRimWorldDeploy=false -p:RimWorldModsDir=...`).

## License
MIT
