using System;
using System.Collections.Generic;

namespace OdysseyChemfuelBridge.Core
{
    public enum ConsumptionPriority
    {
        PipeFirst = 0,
        PhysicalTanksFirst = 1,
        Proportional = 2
    }

    public readonly struct PipeStorageEntry
    {
        public readonly int ThingId;
        public readonly float Stored;
        public readonly float Capacity;
        public readonly bool OnValidSubstructure;

        public PipeStorageEntry(int thingId, float stored, float capacity, bool onValidSubstructure)
        {
            ThingId = thingId;
            Stored = stored;
            Capacity = capacity;
            OnValidSubstructure = onValidSubstructure;
        }
    }

    public readonly struct FuelPoolSnapshot
    {
        public readonly float PhysicalStored;
        public readonly float PhysicalCapacity;
        public readonly float PipeStored;
        public readonly float PipeCapacity;

        public float TotalStored => PhysicalStored + PipeStored;
        public float TotalCapacity => PhysicalCapacity + PipeCapacity;

        public FuelPoolSnapshot(float physicalStored, float physicalCapacity, float pipeStored, float pipeCapacity)
        {
            PhysicalStored = physicalStored;
            PhysicalCapacity = physicalCapacity;
            PipeStored = pipeStored;
            PipeCapacity = pipeCapacity;
        }
    }

    public readonly struct FuelConsumptionPlan
    {
        public readonly bool Allowed;
        public readonly float RequestedCost;
        public readonly float PipeDraw;
        public readonly float PhysicalDraw;
        public readonly string Reason;

        public FuelConsumptionPlan(bool allowed, float requestedCost, float pipeDraw, float physicalDraw, string reason)
        {
            Allowed = allowed;
            RequestedCost = requestedCost;
            PipeDraw = pipeDraw;
            PhysicalDraw = physicalDraw;
            Reason = reason;
        }
    }

    /// <summary>
    /// Pure, deterministic dual-pool aggregation and consumption planning for
    /// Building_GravEngine + VCHE_ChemfuelNet. Fully testable without RimWorld runtime.
    /// </summary>
    public static class GravFuelAggregator
    {
        public const float Epsilon = 0.001f;

        public static float SanitizeNonNegative(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                return 0f;
            return value;
        }

        public static FuelPoolSnapshot Aggregate(
            float physicalStored,
            float physicalCapacity,
            IReadOnlyCollection<int> physicalTankIds,
            IReadOnlyList<PipeStorageEntry> pipeStorages,
            bool includeMapWidePipeStorages)
        {
            float safePhysStored = SanitizeNonNegative(physicalStored);
            float safePhysCap = SanitizeNonNegative(physicalCapacity);

            if (pipeStorages == null || pipeStorages.Count == 0)
                return new FuelPoolSnapshot(safePhysStored, safePhysCap, 0f, 0f);

            float pipeStored = 0f;
            float pipeCap = 0f;
            HashSet<int> seenIds = physicalTankIds != null && physicalTankIds.Count > 0
                ? new HashSet<int>(physicalTankIds)
                : new HashSet<int>();

            for (int i = 0; i < pipeStorages.Count; i++)
            {
                PipeStorageEntry entry = pipeStorages[i];
                if (!includeMapWidePipeStorages && !entry.OnValidSubstructure)
                    continue;
                if (!seenIds.Add(entry.ThingId))
                    continue;

                pipeStored += SanitizeNonNegative(entry.Stored);
                pipeCap += SanitizeNonNegative(entry.Capacity);
            }

            return new FuelPoolSnapshot(safePhysStored, safePhysCap, pipeStored, pipeCap);
        }

        public static FuelConsumptionPlan PlanConsumption(
            float cost,
            float physicalAvailable,
            float pipeAvailable,
            ConsumptionPriority priority,
            bool atomicConsumption)
        {
            float safeCost = SanitizeNonNegative(cost);
            float safePhys = SanitizeNonNegative(physicalAvailable);
            float safePipe = SanitizeNonNegative(pipeAvailable);

            if (safeCost <= Epsilon)
                return new FuelConsumptionPlan(true, 0f, 0f, 0f, "zero-cost");

            float total = safePhys + safePipe;
            if (total + Epsilon < safeCost && atomicConsumption)
                return new FuelConsumptionPlan(false, safeCost, 0f, 0f, "insufficient-combined-fuel");

            float pipeDraw;
            float physicalDraw;

            switch (priority)
            {
                case ConsumptionPriority.PhysicalTanksFirst:
                    physicalDraw = Math.Min(safeCost, safePhys);
                    pipeDraw = Math.Min(safeCost - physicalDraw, safePipe);
                    break;

                case ConsumptionPriority.Proportional:
                    if (total <= Epsilon)
                    {
                        pipeDraw = 0f;
                        physicalDraw = 0f;
                    }
                    else
                    {
                        float cappedCost = Math.Min(safeCost, total);
                        pipeDraw = cappedCost * (safePipe / total);
                        physicalDraw = cappedCost - pipeDraw;
                        if (physicalDraw > safePhys)
                        {
                            physicalDraw = safePhys;
                            pipeDraw = Math.Min(cappedCost - physicalDraw, safePipe);
                        }
                    }
                    break;

                case ConsumptionPriority.PipeFirst:
                default:
                    pipeDraw = Math.Min(safeCost, safePipe);
                    physicalDraw = Math.Min(safeCost - pipeDraw, safePhys);
                    break;
            }

            return new FuelConsumptionPlan(true, safeCost, SanitizeNonNegative(pipeDraw), SanitizeNonNegative(physicalDraw), "ok");
        }

        /// <summary>
        /// Computes the exact remaining amount that physical CompRefuelable tanks must supply
        /// after the pipe network reports the actual amount drawn (shortfall-honest).
        /// </summary>
        public static float ComputeRemainingPhysicalDraw(float cost, float actualPipeDrawn, float physicalAvailable)
        {
            float safeCost = SanitizeNonNegative(cost);
            float safeDrawn = SanitizeNonNegative(actualPipeDrawn);
            float safePhys = SanitizeNonNegative(physicalAvailable);
            float remainder = Math.Max(0f, safeCost - safeDrawn);
            return Math.Min(remainder, safePhys);
        }

        /// <summary>
        /// Computes the effective TotalFuel override so vanilla Building_GravEngine.ConsumeFuel
        /// (which multiplies each tank's fuel by cost / TotalFuel) draws exactly desiredPhysicalDraw
        /// without skipping vanilla cooldown or downstream Harmony patches.
        /// </summary>
        public static float ComputeVanillaTotalFuelOverride(float cost, float physicalAvailable, float desiredPhysicalDraw)
        {
            float safeCost = SanitizeNonNegative(cost);
            float safePhys = SanitizeNonNegative(physicalAvailable);
            float safeDesired = Math.Min(SanitizeNonNegative(desiredPhysicalDraw), safePhys);

            if (safeCost <= Epsilon || safePhys <= Epsilon || safeDesired <= Epsilon)
                return float.PositiveInfinity;

            return safeCost * (safePhys / safeDesired);
        }

        public static ConsumptionPriority ResolvePriority(int overrideValue, ConsumptionPriority globalDefault)
        {
            return overrideValue >= 0 && Enum.IsDefined(typeof(ConsumptionPriority), overrideValue)
                ? (ConsumptionPriority)overrideValue
                : globalDefault;
        }

        public static bool ResolveIncludeMapWide(int overrideValue, bool globalDefault)
        {
            return overrideValue switch
            {
                0 => false,
                1 => true,
                _ => globalDefault
            };
        }

        /// <summary>
        /// Plans a deterministic one-click top-up transfer from connected pipe storages into onboard
        /// physical tanks in order, capping each tank at its deficit and total at pipeAvailable.
        /// </summary>
        public static TankTopUpPlan PlanTankTopUp(IReadOnlyList<float> tankDeficits, float pipeAvailable)
        {
            float remaining = SanitizeNonNegative(pipeAvailable);
            if (tankDeficits == null || tankDeficits.Count == 0)
                return new TankTopUpPlan(Array.Empty<float>(), 0f);

            var transfers = new float[tankDeficits.Count];
            float total = 0f;
            for (int i = 0; i < tankDeficits.Count; i++)
            {
                if (remaining <= Epsilon)
                    break;
                float deficit = SanitizeNonNegative(tankDeficits[i]);
                if (deficit <= Epsilon)
                    continue;
                float amount = Math.Min(deficit, remaining);
                transfers[i] = amount;
                total += amount;
                remaining = Math.Max(0f, remaining - amount);
            }

            return new TankTopUpPlan(transfers, total);
        }
    }

    /// <summary>
    /// Strict guard ensuring legacy &lt;fuel&gt; XML migration executes only during LoadingVars
    /// on vanilla chemfuel tank definitions, never during Saving or on unrelated PipeSystem storages.
    /// </summary>
    public readonly struct TankTopUpPlan
    {
        public readonly float[] Transfers;
        public readonly float TotalTransfer;

        public TankTopUpPlan(float[] transfers, float totalTransfer)
        {
            Transfers = transfers ?? Array.Empty<float>();
            TotalTransfer = totalTransfer;
        }
    }

    public static class LegacyMigrationGuard
    {
        public static bool IsTargetTankDef(string defName)
        {
            return string.Equals(defName, "ChemfuelTank", StringComparison.Ordinal)
                || string.Equals(defName, "LargeChemfuelTank", StringComparison.Ordinal);
        }

        public static bool ShouldMigrateLegacyFuel(
            bool isLoadingVars,
            string defName,
            bool hasFuelXmlNode,
            float parsedFuel)
        {
            if (!isLoadingVars || !hasFuelXmlNode || !IsTargetTankDef(defName))
                return false;

            return GravFuelAggregator.SanitizeNonNegative(parsedFuel) > GravFuelAggregator.Epsilon;
        }
    }
}
