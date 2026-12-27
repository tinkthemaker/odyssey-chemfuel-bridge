using System;
using System.Collections.Generic;
using HarmonyLib;
using OdysseyChemfuelBridge.Core;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace OdysseyChemfuelBridge
{
    /// <summary>
    /// Three non-destructive Harmony 3.0 patches on Building_GravEngine:
    /// - TotalFuel (Postfix)
    /// - MaxFuel (Postfix)
    /// - ConsumeFuel(PlanetTile) (Prefix + Postfix + Finalizer, never returning false)
    /// </summary>
    [HarmonyPatch]
    internal static class GravEngineFuelPatches
    {
        [ThreadStatic]
        private static bool s_suppressPipeInTotalFuel;

        [ThreadStatic]
        private static float? s_overrideTotalFuelForConsume;

        [ThreadStatic]
        private static ConsumeContext s_consumeContext;

        private sealed class ConsumeContext
        {
            public Building_GravEngine Engine;
            public List<ResolvedPipeStorage> EligibleStorages;
            public FuelConsumptionPlan Plan;
            public bool DrawPipeInPostfix;
        }

        private static (float Stored, float Capacity, HashSet<int> TankIds) CollectPhysicalTanks(Building_GravEngine engine)
        {
            float stored = 0f;
            float capacity = 0f;
            var ids = new HashSet<int>();

            List<CompGravshipFacility> comps = engine.GravshipComponents;
            for (int i = 0; i < comps.Count; i++)
            {
                CompGravshipFacility fac = comps[i];
                if (fac?.parent == null || !fac.parent.Spawned || !fac.Props.providesFuel || !fac.CanBeActive)
                    continue;

                CompRefuelable refuelable = fac.parent.TryGetComp<CompRefuelable>();
                if (refuelable == null)
                    continue;

                ids.Add(fac.parent.thingIDNumber);
                stored += GravFuelAggregator.SanitizeNonNegative(refuelable.Fuel);
                capacity += GravFuelAggregator.SanitizeNonNegative(refuelable.Props.fuelCapacity);
            }

            return (stored, capacity, ids);
        }

        private static List<ResolvedPipeStorage> FilterEligiblePipeStorages(
            Building_GravEngine engine,
            HashSet<int> physicalTankIds,
            bool includeMapWide,
            out List<PipeStorageEntry> entries)
        {
            List<ResolvedPipeStorage> raw = PipeNetReflectionAdapter.GetChemfuelStorages(engine);
            var filtered = new List<ResolvedPipeStorage>(raw.Count);
            entries = new List<PipeStorageEntry>(raw.Count);
            var seen = new HashSet<int>(physicalTankIds);

            for (int i = 0; i < raw.Count; i++)
            {
                ResolvedPipeStorage item = raw[i];
                if (!includeMapWide && !item.Entry.OnValidSubstructure)
                    continue;
                if (!seen.Add(item.Entry.ThingId))
                    continue;
                filtered.Add(item);
                entries.Add(item.Entry);
            }

            return filtered;
        }

        [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.TotalFuel), MethodType.Getter)]
        [HarmonyPostfix]
        public static void TotalFuel_Postfix(Building_GravEngine __instance, ref float __result)
        {
            if (s_overrideTotalFuelForConsume.HasValue)
            {
                __result = s_overrideTotalFuelForConsume.Value;
                return;
            }
            if (s_suppressPipeInTotalFuel || __instance == null || !PipeNetReflectionAdapter.IsAvailable)
                return;
            if (__instance.TryGetComp<CompGravPipeBridge>() == null)
                return;

            bool includeMapWide = ChemfuelBridgeMod.Settings?.includeMapWidePipeStorages ?? false;
            var physical = CollectPhysicalTanks(__instance);
            FilterEligiblePipeStorages(__instance, physical.TankIds, includeMapWide, out List<PipeStorageEntry> entries);
            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(__result, physical.Capacity, physical.TankIds, entries, includeMapWide);
            __result = snap.TotalStored;
        }

        [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.MaxFuel), MethodType.Getter)]
        [HarmonyPostfix]
        public static void MaxFuel_Postfix(Building_GravEngine __instance, ref float __result)
        {
            if (__instance == null || !PipeNetReflectionAdapter.IsAvailable)
                return;
            if (__instance.TryGetComp<CompGravPipeBridge>() == null)
                return;

            bool includeMapWide = ChemfuelBridgeMod.Settings?.includeMapWidePipeStorages ?? false;
            var physical = CollectPhysicalTanks(__instance);
            FilterEligiblePipeStorages(__instance, physical.TankIds, includeMapWide, out List<PipeStorageEntry> entries);
            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(physical.Stored, __result, physical.TankIds, entries, includeMapWide);
            __result = snap.TotalCapacity;
        }

        [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.ConsumeFuel))]
        [HarmonyPrefix]
        public static bool ConsumeFuel_Prefix(Building_GravEngine __instance, PlanetTile tile)
        {
            s_consumeContext = null;
            s_overrideTotalFuelForConsume = null;

            if (__instance == null || !__instance.Spawned || __instance.Map == null || !PipeNetReflectionAdapter.IsAvailable)
                return true;
            if (__instance.TryGetComp<CompGravPipeBridge>() == null)
                return true;
            if (!GravshipUtility.TryGetPathFuelCost(__instance.Map.Tile, tile, out float cost, out _))
                return true;

            ChemfuelBridgeSettings settings = ChemfuelBridgeMod.Settings;
            bool includeMapWide = settings?.includeMapWidePipeStorages ?? false;
            bool atomic = settings?.atomicConsumption ?? true;
            ConsumptionPriority priority = settings?.consumptionPriority ?? ConsumptionPriority.PipeFirst;

            var physical = CollectPhysicalTanks(__instance);
            List<ResolvedPipeStorage> eligible = FilterEligiblePipeStorages(__instance, physical.TankIds, includeMapWide, out List<PipeStorageEntry> entries);
            if (eligible.Count == 0)
                return true;

            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(physical.Stored, physical.Capacity, physical.TankIds, entries, includeMapWide);
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(cost, snap.PhysicalStored, snap.PipeStored, priority, atomic);

            if (!plan.Allowed)
            {
                if (settings?.verboseLogging == true)
                    Log.Warning($"[Odyssey-Chemfuel Bridge] Refusing atomic fuel draw ({cost:F1} > {snap.TotalStored:F1} combined).");
                s_overrideTotalFuelForConsume = float.PositiveInfinity;
                return true;
            }

            if (priority == ConsumptionPriority.Proportional)
            {
                // Vanilla computes cost / TotalFuel; with TotalFuel = physical + pipe it consumes the exact proportional share.
                s_consumeContext = new ConsumeContext
                {
                    Engine = __instance,
                    EligibleStorages = eligible,
                    Plan = plan,
                    DrawPipeInPostfix = true
                };
                return true;
            }

            if (priority == ConsumptionPriority.PipeFirst)
            {
                float actualDrawn = PipeNetReflectionAdapter.DrawFromStorages(eligible, plan.PipeDraw);
                float remainingPhysical = GravFuelAggregator.ComputeRemainingPhysicalDraw(cost, actualDrawn, snap.PhysicalStored);
                s_overrideTotalFuelForConsume = GravFuelAggregator.ComputeVanillaTotalFuelOverride(cost, snap.PhysicalStored, remainingPhysical);
                return true;
            }

            // PhysicalTanksFirst: let vanilla drain up to physicalAvailable, then draw exact remainder from pipes in Postfix.
            s_overrideTotalFuelForConsume = GravFuelAggregator.ComputeVanillaTotalFuelOverride(cost, snap.PhysicalStored, plan.PhysicalDraw);
            s_consumeContext = new ConsumeContext
            {
                Engine = __instance,
                EligibleStorages = eligible,
                Plan = plan,
                DrawPipeInPostfix = true
            };
            return true;
        }

        [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.ConsumeFuel))]
        [HarmonyPostfix]
        public static void ConsumeFuel_Postfix()
        {
            ConsumeContext ctx = s_consumeContext;
            if (ctx == null || !ctx.DrawPipeInPostfix || ctx.Plan.PipeDraw <= GravFuelAggregator.Epsilon)
                return;

            PipeNetReflectionAdapter.DrawFromStorages(ctx.EligibleStorages, ctx.Plan.PipeDraw);
        }

        [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.ConsumeFuel))]
        [HarmonyFinalizer]
        public static Exception ConsumeFuel_Finalizer(Exception __exception)
        {
            s_suppressPipeInTotalFuel = false;
            s_overrideTotalFuelForConsume = null;
            s_consumeContext = null;
            return __exception;
        }
    }
}
