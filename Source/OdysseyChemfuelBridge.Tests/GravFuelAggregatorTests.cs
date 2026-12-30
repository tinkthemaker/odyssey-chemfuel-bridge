using OdysseyChemfuelBridge.Core;
using Xunit;

namespace OdysseyChemfuelBridge.Tests
{
    public class GravFuelAggregatorTests
    {
        [Fact]
        public void Aggregate_SumsPhysicalAndPipePools_AndExcludesDuplicateHybridTank()
        {
            var physicalIds = new[] { 101, 202 };
            var pipeEntries = new[]
            {
                new PipeStorageEntry(202, 500f, 1000f, onValidSubstructure: true),  // already counted physically
                new PipeStorageEntry(303, 1200f, 4500f, onValidSubstructure: true), // eligible
                new PipeStorageEntry(404, 800f, 4500f, onValidSubstructure: false), // off-ship
            };

            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(
                physicalStored: 500f,
                physicalCapacity: 1000f,
                physicalTankIds: physicalIds,
                pipeStorages: pipeEntries,
                includeMapWidePipeStorages: false);

            Assert.Equal(500f, snap.PhysicalStored);
            Assert.Equal(1200f, snap.PipeStored);
            Assert.Equal(1700f, snap.TotalStored);
            Assert.Equal(5500f, snap.TotalCapacity);
        }

        [Fact]
        public void Aggregate_IncludeMapWide_IncludesOffShipPipeStorages_WhileStillDeduplicating()
        {
            var physicalIds = new[] { 202 };
            var pipeEntries = new[]
            {
                new PipeStorageEntry(202, 500f, 1000f, onValidSubstructure: true),
                new PipeStorageEntry(303, 1200f, 4500f, onValidSubstructure: true),
                new PipeStorageEntry(404, 800f, 4500f, onValidSubstructure: false),
            };

            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(500f, 1000f, physicalIds, pipeEntries, includeMapWidePipeStorages: true);

            Assert.Equal(2000f, snap.PipeStored);
            Assert.Equal(2500f, snap.TotalStored);
            Assert.Equal(10000f, snap.TotalCapacity);
        }

        [Fact]
        public void Aggregate_NullOrDisconnected_ReturnsSanitizedPhysicalBaseline()
        {
            FuelPoolSnapshot snap = GravFuelAggregator.Aggregate(2500f, 2500f, null, null, includeMapWidePipeStorages: false);
            Assert.Equal(2500f, snap.TotalStored);
            Assert.Equal(2500f, snap.TotalCapacity);

            FuelPoolSnapshot bad = GravFuelAggregator.Aggregate(float.NaN, -10f, null, new[]
            {
                new PipeStorageEntry(1, float.PositiveInfinity, float.NaN, true)
            }, true);
            Assert.Equal(0f, bad.TotalStored);
            Assert.Equal(0f, bad.TotalCapacity);
        }

        [Fact]
        public void PlanConsumption_PipeFirst_DrawsPipeThenPhysical()
        {
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(1200f, 500f, 1000f, ConsumptionPriority.PipeFirst, atomicConsumption: true);
            Assert.True(plan.Allowed);
            Assert.Equal(1000f, plan.PipeDraw, 3);
            Assert.Equal(200f, plan.PhysicalDraw, 3);
        }

        [Fact]
        public void PlanConsumption_PhysicalFirst_DrawsPhysicalThenPipe()
        {
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(1200f, 500f, 1000f, ConsumptionPriority.PhysicalTanksFirst, atomicConsumption: true);
            Assert.True(plan.Allowed);
            Assert.Equal(500f, plan.PhysicalDraw, 3);
            Assert.Equal(700f, plan.PipeDraw, 3);
        }

        [Fact]
        public void PlanConsumption_Proportional_SplitsByPoolShare()
        {
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(300f, 500f, 1000f, ConsumptionPriority.Proportional, atomicConsumption: true);
            Assert.True(plan.Allowed);
            Assert.Equal(200f, plan.PipeDraw, 3);
            Assert.Equal(100f, plan.PhysicalDraw, 3);
        }

        [Fact]
        public void PlanConsumption_AtomicShortfall_RefusesDrain()
        {
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(2000f, 500f, 1000f, ConsumptionPriority.PipeFirst, atomicConsumption: true);
            Assert.False(plan.Allowed);
            Assert.Equal(0f, plan.PipeDraw);
            Assert.Equal(0f, plan.PhysicalDraw);
        }

        [Fact]
        public void PlanConsumption_ZeroCost_ReturnsZeroDraws()
        {
            FuelConsumptionPlan plan = GravFuelAggregator.PlanConsumption(0f, 500f, 1000f, ConsumptionPriority.PipeFirst, atomicConsumption: true);
            Assert.True(plan.Allowed);
            Assert.Equal(0f, plan.PipeDraw);
            Assert.Equal(0f, plan.PhysicalDraw);
        }

        [Fact]
        public void ShortfallHonestRemainder_RoutesExactDifferenceToPhysicalPool()
        {
            float remainder = GravFuelAggregator.ComputeRemainingPhysicalDraw(cost: 200f, actualPipeDrawn: 120f, physicalAvailable: 500f);
            Assert.Equal(80f, remainder, 3);
        }

        [Fact]
        public void VanillaTotalFuelOverride_ProducesExactPhysicalFraction()
        {
            // cost=1200, physical=500, desiredPhysicalDraw=200 => override=3000 => ratio=0.4 => 500*0.4=200
            float overrideTotal = GravFuelAggregator.ComputeVanillaTotalFuelOverride(1200f, 500f, 200f);
            float actualPhysical = 500f * (1200f / overrideTotal);
            Assert.Equal(200f, actualPhysical, 3);

            // Zero physical draw yields +Infinity so vanilla draws 0 and still sets cooldown.
            Assert.True(float.IsPositiveInfinity(GravFuelAggregator.ComputeVanillaTotalFuelOverride(300f, 500f, 0f)));
        }

        [Fact]
        public void LegacyMigrationGuard_StrictlyScopesToLoadingVarsAndVanillaTanks()
        {
            Assert.True(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "ChemfuelTank", true, 120f));
            Assert.True(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "LargeChemfuelTank", true, 240f));

            Assert.False(LegacyMigrationGuard.ShouldMigrateLegacyFuel(false, "ChemfuelTank", true, 120f)); // Saving!
            Assert.False(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "VHGE_GasTank", true, 120f));  // Helixien!
            Assert.False(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "VNPE_NutrientPasteVat", true, 120f)); // VNPE!
            Assert.False(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "ChemfuelTank", false, 120f)); // No node!
            Assert.False(LegacyMigrationGuard.ShouldMigrateLegacyFuel(true, "ChemfuelTank", true, 0f));    // Empty!
        }

        [Fact]
        public void PlanTankTopUp_FillsInOrderUpToPipeAvailableAndSanitizesBadValues()
        {
            TankTopUpPlan plan = GravFuelAggregator.PlanTankTopUp(new[] { 100f, -5f, float.NaN, 250f, 300f }, pipeAvailable: 300f);
            Assert.Equal(300f, plan.TotalTransfer, 3);
            Assert.Equal(100f, plan.Transfers[0], 3);
            Assert.Equal(0f, plan.Transfers[1], 3);
            Assert.Equal(0f, plan.Transfers[2], 3);
            Assert.Equal(200f, plan.Transfers[3], 3);
            Assert.Equal(0f, plan.Transfers[4], 3);

            TankTopUpPlan empty = GravFuelAggregator.PlanTankTopUp(new[] { 100f }, pipeAvailable: 0f);
            Assert.Equal(0f, empty.TotalTransfer, 3);
        }

        [Fact]
        public void OverrideResolvers_RespectGlobalFallbackAndValidOverrides()
        {
            Assert.Equal(ConsumptionPriority.Proportional, GravFuelAggregator.ResolvePriority(-1, ConsumptionPriority.Proportional));
            Assert.Equal(ConsumptionPriority.PhysicalTanksFirst, GravFuelAggregator.ResolvePriority(1, ConsumptionPriority.PipeFirst));
            Assert.Equal(ConsumptionPriority.PipeFirst, GravFuelAggregator.ResolvePriority(99, ConsumptionPriority.PipeFirst));

            Assert.True(GravFuelAggregator.ResolveIncludeMapWide(-1, true));
            Assert.False(GravFuelAggregator.ResolveIncludeMapWide(0, true));
            Assert.True(GravFuelAggregator.ResolveIncludeMapWide(1, false));
        }
    }
}
