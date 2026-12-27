using System.Globalization;
using System.Xml;
using OdysseyChemfuelBridge.Core;
using RimWorld;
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
    /// Lightweight zero-tick marker component attached additively to Building_GravEngine.
    /// </summary>
    public class CompGravPipeBridge : ThingComp
    {
    }

    public class CompProperties_LegacyTankMigrator : CompProperties
    {
        public CompProperties_LegacyTankMigrator()
        {
            compClass = typeof(CompLegacyTankMigrator);
        }
    }

    /// <summary>
    /// Strictly scoped one-way legacy &lt;fuel&gt; XML importer attached additively to vanilla
    /// ChemfuelTank and LargeChemfuelTank. Never writes tags during Saving and never runs on
    /// unrelated PipeSystem storages.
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

            float toAdd = System.Math.Min(parsedFuel, space);
            refuelable.Refuel(toAdd);
            if (ChemfuelBridgeMod.Settings?.verboseLogging == true)
                Log.Message($"[Odyssey-Chemfuel Bridge] Migrated {toAdd:F1} legacy fuel into {parent.LabelCap}.");
        }
    }
}
