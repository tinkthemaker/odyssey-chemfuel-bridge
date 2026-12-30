# Odyssey–Chemfuel Network Bridge

Connects **Vanilla Chemfuel Expanded** pipe networks to **Odyssey** gravship engines for RimWorld 1.7.

## What it does
- Shared fuel pool and live breakdown: Gravship engines count and draw fuel from both physical chemfuel tanks (including modded tanks like GravTech) and connected pipe storages, with a live onboard-vs-piped readout in the engine inspect pane.
- Per-engine gizmos: Cycle draw priority (pipe first, onboard tanks first, or proportional) and toggle map-wide pipe access directly on each gravship engine.
- One-click tank top-up: Fill onboard physical chemfuel tanks from connected base pipe storages before launch.
- Safe for normal hauling and mid-save removal: Regular and modded chemfuel tanks keep their normal refuelling behavior, so colonist hauling keeps working and removing the mod leaves tank fuel intact.
- Older save migration: Imports older saved fuel values on vanilla chemfuel tanks on load without touching unrelated pipe networks.

## Build & Test
```powershell
dotnet build Source/OdysseyChemfuelBridge.slnx -c Release
dotnet test Source/OdysseyChemfuelBridge.slnx -c Release
```
Opt-in RimWorld deployment:
```powershell
dotnet build Source/OdysseyChemfuelBridge.slnx -c Release -p:SkipRimWorldDeploy=false -p:RimWorldModsDir="D:/SteamLibrary/steamapps/common/RimWorld/Mods"
```

## License
MIT
