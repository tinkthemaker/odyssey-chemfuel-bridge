using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using OdysseyChemfuelBridge.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace OdysseyChemfuelBridge
{
    public class CompProperties_GravPipeBridge : CompProperties
    {
        public CompProperties_GravPipeBridge()
        {
            compClass = typeof(CompGravPipeBridge);
        }
    }

    /// <summary>
    /// Zero-tick GravEngine bridge component providing live physical/pipe fuel breakdown,
    /// per-engine draw-mode/scope overrides, and one-click onboard tank top-up from pipes.
    /// </summary>
    public class CompGravPipeBridge : ThingComp
    {
        // -1 = follow global mod setting; otherwise enum int (0/1/2) or bool int (0/1).
        public int priorityOverride = -1;
        public int mapWideOverride = -1;

        public bool HasPriorityOverride => priorityOverride >= 0;
        public bool HasMapWideOverride => mapWideOverride >= 0;

        public ConsumptionPriority EffectivePriority =>
            GravFuelAggregator.ResolvePriority(priorityOverride, ChemfuelBridgeMod.Settings?.consumptionPriority ?? ConsumptionPriority.PipeFirst);

        public bool EffectiveIncludeMapWide =>
            GravFuelAggregator.ResolveIncludeMapWide(mapWideOverride, ChemfuelBridgeMod.Settings?.includeMapWidePipeStorages ?? false);

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref priorityOverride, "ocbPriorityOverride", -1);
            Scribe_Values.Look(ref mapWideOverride, "ocbMapWideOverride", -1);
        }

        public static string GetPriorityLabel(ConsumptionPriority priority)
        {
            return priority switch
            {
                ConsumptionPriority.PhysicalTanksFirst => "OCB_PriorityShort_Tanks".Translate(),
                ConsumptionPriority.Proportional => "OCB_PriorityShort_Proportional".Translate(),
                _ => "OCB_PriorityShort_Pipe".Translate()
            };
        }

        public void CyclePriorityOverride()
        {
            priorityOverride = priorityOverride switch
            {
                -1 => (int)ConsumptionPriority.PipeFirst,
                (int)ConsumptionPriority.PipeFirst => (int)ConsumptionPriority.PhysicalTanksFirst,
                (int)ConsumptionPriority.PhysicalTanksFirst => (int)ConsumptionPriority.Proportional,
                _ => -1
            };
        }

        public void ToggleMapWideOverride()
        {
            bool next = !EffectiveIncludeMapWide;
            mapWideOverride = next ? 1 : 0;
        }

        public override string CompInspectStringExtra()
        {
            if (parent is not Building_GravEngine engine || !engine.Spawned || !PipeNetReflectionAdapter.IsAvailable)
                return null;

            FuelPoolSnapshot snap = GravEngineFuelPatches.GetLiveSnapshot(engine, EffectiveIncludeMapWide);
            if (snap.PipeCapacity <= GravFuelAggregator.Epsilon)
                return "OCB_InspectNoPipe".Translate();

            string modeLabel = GetPriorityLabel(EffectivePriority);
            return "OCB_InspectPool".Translate(
                snap.PhysicalStored.ToString("F0"),
                snap.PipeStored.ToString("F0"),
                snap.TotalStored.ToString("F0"),
                snap.TotalCapacity.ToString("F0"),
                modeLabel);
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            if (parent is not Building_GravEngine engine || !engine.Spawned || engine.Faction != Faction.OfPlayer)
                yield break;
            if (!PipeNetReflectionAdapter.IsAvailable)
                yield break;

            string modeLabel = GetPriorityLabel(EffectivePriority);
            string drawDesc = HasPriorityOverride
                ? "OCB_GizmoDrawModeDescOverride".Translate(modeLabel)
                : "OCB_GizmoDrawModeDescGlobal".Translate(modeLabel);
            yield return new Command_Action
            {
                defaultLabel = "OCB_GizmoDrawModeLabel".Translate(modeLabel),
                defaultDesc = drawDesc,
                icon = ContentFinder<Texture2D>.Get("UI/OdysseyChemfuelBridge/DrawMode", reportFailure: false)
                       ?? ContentFinder<Texture2D>.Get("Things/Item/Resource/Chemfuel", reportFailure: false),
                action = CyclePriorityOverride
            };

            bool mapWide = EffectiveIncludeMapWide;
            yield return new Command_Toggle
            {
                defaultLabel = "OCB_GizmoMapWideLabel".Translate(),
                defaultDesc = "OCB_GizmoMapWideDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/OdysseyChemfuelBridge/ScopeToggle", reportFailure: false)
                       ?? ContentFinder<Texture2D>.Get("Things/Item/Resource/Chemfuel", reportFailure: false),
                isActive = () => mapWide,
                toggleAction = ToggleMapWideOverride
            };

            var topUp = new Command_Action
            {
                defaultLabel = "OCB_GizmoTopUpLabel".Translate(),
                defaultDesc = "OCB_GizmoTopUpDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/OdysseyChemfuelBridge/TopUpTanks", reportFailure: false)
                       ?? ContentFinder<Texture2D>.Get("Things/Item/Resource/Chemfuel", reportFailure: false),
                action = () =>
                {
                    float moved = TopUpOnboardTanks(engine);
                    if (moved > GravFuelAggregator.Epsilon)
                        Messages.Message("OCB_MsgTopUpDone".Translate(moved.ToString("F0")), engine, MessageTypeDefOf.TaskCompletion, historical: false);
                }
            };

            float previewMove = ComputePotentialTopUp(engine);
            if (previewMove <= GravFuelAggregator.Epsilon)
            {
                FuelPoolSnapshot snap = GravEngineFuelPatches.GetLiveSnapshot(engine, EffectiveIncludeMapWide);
                if (snap.PhysicalStored + GravFuelAggregator.Epsilon >= snap.PhysicalCapacity)
                    topUp.Disable("OCB_GizmoTopUpDisabledFull".Translate());
                else
                    topUp.Disable("OCB_GizmoTopUpDisabledEmpty".Translate());
            }
            yield return topUp;
        }

        private float ComputePotentialTopUp(Building_GravEngine engine)
        {
            var tanks = GravEngineFuelPatches.CollectPhysicalTankComps(engine, out HashSet<int> tankIds);
            if (tanks.Count == 0)
                return 0f;

            var deficits = new List<float>(tanks.Count);
            for (int i = 0; i < tanks.Count; i++)
                deficits.Add(Math.Max(0f, tanks[i].Props.fuelCapacity - tanks[i].Fuel));

            GravEngineFuelPatches.FilterEligiblePipeStorages(engine, tankIds, EffectiveIncludeMapWide, out List<PipeStorageEntry> entries);
            float pipeAvail = 0f;
            for (int i = 0; i < entries.Count; i++)
                pipeAvail += GravFuelAggregator.SanitizeNonNegative(entries[i].Stored);

            return GravFuelAggregator.PlanTankTopUp(deficits, pipeAvail).TotalTransfer;
        }

        /// <summary>
        /// Draws chemfuel from eligible pipe storages to fill onboard physical CompRefuelable tanks.
        /// Returns the exact amount transferred into physical tanks.
        /// </summary>
        public float TopUpOnboardTanks(Building_GravEngine engine)
        {
            if (engine == null || !engine.Spawned || !PipeNetReflectionAdapter.IsAvailable)
                return 0f;

            var tanks = GravEngineFuelPatches.CollectPhysicalTankComps(engine, out HashSet<int> tankIds);
            if (tanks.Count == 0)
                return 0f;

            var deficits = new List<float>(tanks.Count);
            for (int i = 0; i < tanks.Count; i++)
                deficits.Add(Math.Max(0f, tanks[i].Props.fuelCapacity - tanks[i].Fuel));

            List<ResolvedPipeStorage> eligible = GravEngineFuelPatches.FilterEligiblePipeStorages(
                engine, tankIds, EffectiveIncludeMapWide, out List<PipeStorageEntry> entries);
            if (eligible.Count == 0)
                return 0f;

            float pipeAvail = 0f;
            for (int i = 0; i < entries.Count; i++)
                pipeAvail += GravFuelAggregator.SanitizeNonNegative(entries[i].Stored);

            TankTopUpPlan plan = GravFuelAggregator.PlanTankTopUp(deficits, pipeAvail);
            if (plan.TotalTransfer <= GravFuelAggregator.Epsilon)
                return 0f;

            float drawn = PipeNetReflectionAdapter.DrawFromStorages(eligible, plan.TotalTransfer);
            float remainingToFill = drawn;
            float filled = 0f;

            for (int i = 0; i < tanks.Count && remainingToFill > GravFuelAggregator.Epsilon; i++)
            {
                float want = Math.Min(plan.Transfers[i], remainingToFill);
                if (want <= GravFuelAggregator.Epsilon)
                    continue;
                tanks[i].Refuel(want);
                filled += want;
                remainingToFill = Math.Max(0f, remainingToFill - want);
            }

            return filled;
        }
    }

    public class CompProperties_LegacyTankMigrator : CompProperties
    {
        public CompProperties_LegacyTankMigrator()
        {
            compClass = typeof(CompLegacyTankMigrator);
        }
    }

    /// <summary>
    /// Strictly scoped one-way legacy fuel importer attached additively to vanilla
    /// ChemfuelTank and LargeChemfuelTank. Never writes tags during Saving and never runs on
    /// unrelated pipe storages.
    /// </summary>
    public class CompLegacyTankMigrator : ThingComp
    {
        public override void PostExposeData()
        {
            base.PostExposeData();

            if (Scribe.mode != LoadSaveMode.LoadingVars)
                return;
            if (ChemfuelBridgeMod.Settings?.migrateLegacyTankFuel == false)
                return;

            XmlNode fuelNode = Scribe.loader?.curXmlParent?["fuel"];
            string defName = parent?.def?.defName;
            bool hasFuelNode = fuelNode != null;
            float parsedFuel = 0f;
            if (hasFuelNode && !float.TryParse(fuelNode.InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedFuel))
                return;

            if (!LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, defName, hasFuelNode, parsedFuel))
                return;

            CompRefuelable refuelable = parent.TryGetComp<CompRefuelable>();
            if (refuelable == null)
                return;

            float space = refuelable.Props.fuelCapacity - refuelable.Fuel;
            if (space <= GravFuelAggregator.Epsilon)
                return;

            float toAdd = Math.Min(parsedFuel, space);
            refuelable.Refuel(toAdd);
            if (ChemfuelBridgeMod.Settings?.verboseLogging == true)
                Log.Message($"[Odyssey-Chemfuel Bridge] Migrated {toAdd:F1} legacy fuel into {parent.LabelCap}.");
        }
    }
}
