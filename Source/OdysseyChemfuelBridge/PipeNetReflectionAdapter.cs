using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using OdysseyChemfuelBridge.Core;
using RimWorld;
using Verse;

namespace OdysseyChemfuelBridge
{
    public sealed class ResolvedPipeStorage
    {
        public readonly Thing Parent;
        public readonly object CompStorage;
        public readonly object PipeNet;
        public readonly PipeStorageEntry Entry;

        public ResolvedPipeStorage(Thing parent, object compStorage, object pipeNet, PipeStorageEntry entry)
        {
            Parent = parent;
            CompStorage = compStorage;
            PipeNet = pipeNet;
            Entry = entry;
        }
    }

    /// <summary>
    /// Isolated soft-compat reflection adapter for VEF PipeSystem's VCHE_ChemfuelNet.
    /// Holds zero compile-time references to VEF.dll or PipeSystem.dll and fails closed
    /// to empty/0f if PipeSystem or VCHE_ChemfuelNet is absent.
    /// </summary>
    [StaticConstructorOnStartup]
    public static class PipeNetReflectionAdapter
    {
        public const string ChemfuelNetDefName = "VCHE_ChemfuelNet";

        private static readonly bool Ready;
        private static readonly Type PipeNetManagerType;
        private static readonly FieldInfo PipeNetsField;
        private static readonly FieldInfo PipeNetDefField;
        private static readonly FieldInfo PipeNetStoragesField;
        private static readonly PropertyInfo AmountStoredProp;
        private static readonly PropertyInfo StorageCapacityProp;
        private static readonly FieldInfo CompParentField;
        private static readonly MethodInfo DrawAmongStorageMethod;

        static PipeNetReflectionAdapter()
        {
            try
            {
                PipeNetManagerType = GenTypes.GetTypeInAnyAssembly("PipeSystem.PipeNetManager");
                Type pipeNetType = GenTypes.GetTypeInAnyAssembly("PipeSystem.PipeNet");
                Type compStorageType = GenTypes.GetTypeInAnyAssembly("PipeSystem.CompResourceStorage");
                if (PipeNetManagerType == null || pipeNetType == null || compStorageType == null)
                    return;

                PipeNetsField = PipeNetManagerType.GetField("pipeNets", BindingFlags.Instance | BindingFlags.Public);
                PipeNetDefField = pipeNetType.GetField("def", BindingFlags.Instance | BindingFlags.Public);
                PipeNetStoragesField = pipeNetType.GetField("storages", BindingFlags.Instance | BindingFlags.Public);
                AmountStoredProp = compStorageType.GetProperty("AmountStored", BindingFlags.Instance | BindingFlags.Public);
                StorageCapacityProp = compStorageType.GetProperty("StorageCapacity", BindingFlags.Instance | BindingFlags.Public);
                CompParentField = typeof(ThingComp).GetField("parent", BindingFlags.Instance | BindingFlags.Public);

                Type listOfStorageType = typeof(List<>).MakeGenericType(compStorageType);
                DrawAmongStorageMethod = pipeNetType.GetMethod(
                    "DrawAmongStorage",
                    BindingFlags.Instance | BindingFlags.Public,
                    binder: null,
                    types: new[] { typeof(float), typeof(float).MakeByRefType(), listOfStorageType, typeof(bool) },
                    modifiers: null);

                Ready = PipeNetsField != null
                    && PipeNetDefField != null
                    && PipeNetStoragesField != null
                    && AmountStoredProp != null
                    && StorageCapacityProp != null
                    && CompParentField != null
                    && DrawAmongStorageMethod != null;

                if (!Ready && ChemfuelBridgeMod.Settings?.verboseLogging == true)
                    Log.Warning("[Odyssey-Chemfuel Bridge] PipeSystem reflection contract mismatch; pipe bridge disabled safely.");
            }
            catch (Exception ex)
            {
                Ready = false;
                Log.Warning($"[Odyssey-Chemfuel Bridge] Failed to bind PipeSystem reflection adapter: {ex.Message}");
            }
        }

        public static bool IsAvailable => Ready;

        public static List<ResolvedPipeStorage> GetChemfuelStorages(Building_GravEngine engine)
        {
            var results = new List<ResolvedPipeStorage>();
            if (!Ready || engine == null || !engine.Spawned || engine.Map == null)
                return results;

            MapComponent manager = engine.Map.GetComponent(PipeNetManagerType);
            if (manager == null)
                return results;

            if (PipeNetsField.GetValue(manager) is not IList pipeNets || pipeNets.Count == 0)
                return results;

            for (int i = 0; i < pipeNets.Count; i++)
            {
                object pipeNet = pipeNets[i];
                if (pipeNet == null)
                    continue;

                if (PipeNetDefField.GetValue(pipeNet) is not Def netDef
                    || !string.Equals(netDef.defName, ChemfuelNetDefName, StringComparison.Ordinal))
                    continue;

                if (PipeNetStoragesField.GetValue(pipeNet) is not IList storages || storages.Count == 0)
                    continue;

                for (int j = 0; j < storages.Count; j++)
                {
                    object storageComp = storages[j];
                    if (storageComp == null)
                        continue;

                    if (CompParentField.GetValue(storageComp) is not Thing parent
                        || !parent.Spawned
                        || parent.Map != engine.Map)
                        continue;

                    float stored = GravFuelAggregator.SanitizeNonNegative(Convert.ToSingle(AmountStoredProp.GetValue(storageComp) ?? 0f));
                    float capacity = GravFuelAggregator.SanitizeNonNegative(Convert.ToSingle(StorageCapacityProp.GetValue(storageComp) ?? 0f));
                    bool onSubstructure = engine.OnValidSubstructure(parent);

                    results.Add(new ResolvedPipeStorage(
                        parent,
                        storageComp,
                        pipeNet,
                        new PipeStorageEntry(parent.thingIDNumber, stored, capacity, onSubstructure)));
                }
            }

            return results;
        }

        /// <summary>
        /// Draws up to requestedAmount from eligible VCHE_ChemfuelNet storages and returns
        /// the exact total actually drawn across participating nets.
        /// </summary>
        public static float DrawFromStorages(List<ResolvedPipeStorage> eligibleStorages, float requestedAmount)
        {
            float remaining = GravFuelAggregator.SanitizeNonNegative(requestedAmount);
            if (!Ready || eligibleStorages == null || eligibleStorages.Count == 0 || remaining <= GravFuelAggregator.Epsilon)
                return 0f;

            // Group storages by owning PipeNet instance so DrawAmongStorage operates per net.
            var byNet = new Dictionary<object, List<object>>();
            for (int i = 0; i < eligibleStorages.Count; i++)
            {
                ResolvedPipeStorage item = eligibleStorages[i];
                if (item.PipeNet == null || item.CompStorage == null)
                    continue;
                if (!byNet.TryGetValue(item.PipeNet, out List<object> list))
                {
                    list = new List<object>();
                    byNet[item.PipeNet] = list;
                }
                list.Add(item.CompStorage);
            }

            Type compStorageType = DrawAmongStorageMethod.GetParameters()[2].ParameterType.GetGenericArguments()[0];
            Type typedListType = typeof(List<>).MakeGenericType(compStorageType);
            float totalDrawn = 0f;

            foreach (KeyValuePair<object, List<object>> kvp in byNet)
            {
                if (remaining <= GravFuelAggregator.Epsilon)
                    break;

                if (Activator.CreateInstance(typedListType) is not IList typedList)
                    continue;

                for (int i = 0; i < kvp.Value.Count; i++)
                    typedList.Add(kvp.Value[i]);

                object[] args = { remaining, 0f, typedList, true };
                DrawAmongStorageMethod.Invoke(kvp.Key, args);
                float drawn = GravFuelAggregator.SanitizeNonNegative(args[1] is float f ? f : 0f);
                totalDrawn += drawn;
                remaining = Math.Max(0f, remaining - drawn);
            }

            return totalDrawn;
        }
    }
}
