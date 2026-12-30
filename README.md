# Odyssey–Chemfuel Network Bridge

Connects **Vanilla Chemfuel Expanded** pipe networks to **Odyssey** gravship engines for RimWorld 1.7.

## What it does
- Shared fuel pool: Gravship engines count and draw fuel from both physical chemfuel tanks (including modded tanks like GravTech) and connected chemfuel pipe storages, without double-counting.
- Configurable draw priority: Pick pipe network first (default), physical tanks first, or proportional draw in mod settings. Optionally allow map-wide pipe storages instead of only tanks sitting on gravship substructure.
- Safe for normal hauling and mid-save removal: Regular and modded chemfuel tanks keep their normal refuelling behavior, so colonist hauling keeps working and removing the mod leaves tank fuel intact.
- Legacy tank migration: Imports older saved fuel values on vanilla chemfuel tanks on load without touching unrelated pipe networks.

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
