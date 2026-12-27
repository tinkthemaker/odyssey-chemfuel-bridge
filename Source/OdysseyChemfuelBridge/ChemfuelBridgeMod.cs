using System;
using OdysseyChemfuelBridge.Core;
using UnityEngine;
using Verse;

namespace OdysseyChemfuelBridge
{
    public class ChemfuelBridgeSettings : ModSettings
    {
        public ConsumptionPriority consumptionPriority = ConsumptionPriority.PipeFirst;
        public bool includeMapWidePipeStorages;
        public bool atomicConsumption = true;
        public bool migrateLegacyTankFuel = true;
        public bool verboseLogging;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref consumptionPriority, "consumptionPriority", ConsumptionPriority.PipeFirst);
            Scribe_Values.Look(ref includeMapWidePipeStorages, "includeMapWidePipeStorages", false);
            Scribe_Values.Look(ref atomicConsumption, "atomicConsumption", true);
            Scribe_Values.Look(ref migrateLegacyTankFuel, "migrateLegacyTankFuel", true);
            Scribe_Values.Look(ref verboseLogging, "verboseLogging", false);
        }
    }

    public class ChemfuelBridgeMod : Mod
    {
        public const string HarmonyId = "tinkthemaker.odysseychemfuelbridge";
        public static ChemfuelBridgeSettings Settings { get; private set; }

        public ChemfuelBridgeMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<ChemfuelBridgeSettings>();
            if (!ModsConfig.OdysseyActive)
            {
                Log.Message("[Odyssey-Chemfuel Bridge] Odyssey not active; bridge remains dormant.");
                return;
            }

            var harmony = new HarmonyLib.Harmony(HarmonyId);
            harmony.PatchAll(typeof(ChemfuelBridgeMod).Assembly);
        }

        public override string SettingsCategory() => "OCB_SettingsCategory".Translate();

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);
            try
            {
                listing.Label("OCB_ConsumptionPriority".Translate());
                foreach (ConsumptionPriority priority in Enum.GetValues(typeof(ConsumptionPriority)))
                {
                    string key = priority switch
                    {
                        ConsumptionPriority.PipeFirst => "OCB_Priority_PipeFirst",
                        ConsumptionPriority.PhysicalTanksFirst => "OCB_Priority_PhysicalTanksFirst",
                        _ => "OCB_Priority_Proportional"
                    };
                    if (listing.RadioButton(key.Translate(), Settings.consumptionPriority == priority))
                        Settings.consumptionPriority = priority;
                }

                listing.GapLine();
                listing.CheckboxLabeled("OCB_IncludeMapWide".Translate(), ref Settings.includeMapWidePipeStorages, "OCB_IncludeMapWideDesc".Translate());
                listing.CheckboxLabeled("OCB_AtomicConsumption".Translate(), ref Settings.atomicConsumption, "OCB_AtomicConsumptionDesc".Translate());
                listing.CheckboxLabeled("OCB_MigrateLegacyFuel".Translate(), ref Settings.migrateLegacyTankFuel, "OCB_MigrateLegacyFuelDesc".Translate());
                listing.CheckboxLabeled("OCB_VerboseLogging".Translate(), ref Settings.verboseLogging);
            }
            finally
            {
                listing.End();
            }
        }
    }
}
