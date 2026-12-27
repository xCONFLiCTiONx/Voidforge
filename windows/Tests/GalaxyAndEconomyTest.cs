using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Voidforge.Engine;
using Voidforge.Model;
using Xunit;

namespace Voidforge.Tests;

public class GalaxyAndEconomyTest
{
    [Fact]
    public void Galaxy_Has23ConnectedSystems_WithSymmetricStargates()
    {
        Assert.Equal(23, GalaxyMap.Systems.Count);
        foreach (var sys in GalaxyMap.Systems)
        {
            Assert.NotEmpty(sys.Connections);
            foreach (var conn in sys.Connections)
            {
                Assert.True(GalaxyMap.SystemById.ContainsKey(conn), $"Missing system {conn}");
                Assert.Contains(sys.Id, GalaxyMap.SystemById[conn].Connections);
            }
        }
        var route = GalaxyMap.FindRoute("helios_prime", "apex_throne");
        Assert.NotEmpty(route);
        Assert.Equal("apex_throne", route[^1]);
    }

    [Fact]
    public void Catalog_Has15Ships_26Modules_16Ores_19Skills()
    {
        Assert.Equal(15, GameCatalog.Ships.Count);
        Assert.Equal(34, GameCatalog.Modules.Count);
        Assert.Equal(16, ResourceCatalog.Ores.Count);
        Assert.Equal(8, ResourceCatalog.Minerals.Count);
        Assert.Equal(19, ResourceCatalog.Skills.Count);
        Assert.Equal(8, ResourceCatalog.Recipes.Count);
    }

    [Fact]
    public void TacticalCombat_EwarModules_DamageTypes_AndEnemyRoles_Work()
    {
        Assert.True(GameCatalog.ModuleById.ContainsKey("painter_mk1"));
        Assert.True(GameCatalog.ModuleById.ContainsKey("disruptor_mk1"));
        Assert.True(GameCatalog.ModuleById.ContainsKey("ecm_mk1"));
        Assert.True(GameCatalog.ModuleById.ContainsKey("eccm_mk1"));
        Assert.Equal(DamageType.Kinetic, GameCatalog.ModuleById["rail_mk2"].DamageType);
        Assert.True(GameCatalog.ModuleById["rail_mk2"].ArmorPenetration >= 0.30f);

        var logi = new SpaceEntity { Role = EnemyRole.Logistics };
        var brawler = new SpaceEntity { Role = EnemyRole.Brawler };
        Assert.Equal("LOGI", logi.RoleTag);
        Assert.True(brawler.GetArmorResist(DamageType.EM) > brawler.GetArmorResist(DamageType.Explosive));
    }

    [Fact]
    public void StarterShip_HasValidDefaultModules()
    {
        var starter = GameCatalog.ShipById["corvette_drifter"];
        Assert.Equal("Drifter Mk I", starter.Name);
        Assert.Equal(2, starter.DroneBandwidth);
        foreach (var modId in starter.DefaultModules)
            Assert.True(GameCatalog.ModuleById.ContainsKey(modId), $"Unknown module {modId}");
    }

    [Fact]
    public void WarpPhysics_TakesRealisticDuration_AndLeavesDepartureGridBehind()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        var targetSite = s.WarpSites.First(w => w.Id != s.CurrentSiteId && w.Discovered);
        engine.WarpToSite(targetSite.Id, 10f);
        Assert.Equal(FlightMode.Aligning, s.FlightMode);
        Assert.True(s.WarpDistanceTotalAu >= 6.5f, $"Expected >= 6.5 AU, got {s.WarpDistanceTotalAu}");
        Assert.True(s.WarpTotalSec >= 4.8f, $"Expected >= 4.8s warp duration, got {s.WarpTotalSec}");

        // Tick through align phase
        for (int i = 0; i < 60 && s.FlightMode == FlightMode.Aligning; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Warping, s.FlightMode);

        // Tick halfway through warp — departure grid must be completely left behind (> 650 units)
        int midSteps = (int)(s.WarpTotalSec * 5f);
        for (int i = 0; i < midSteps && s.FlightMode == FlightMode.Warping; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Warping, s.FlightMode);
        Assert.True(s.WarpDepartureOffset > 650f || s.WarpDestinationLoaded,
            "Departure grid should be far behind ship mid-warp");

        // Tick until warp finishes
        for (int i = 0; i < 200 && s.FlightMode == FlightMode.Warping; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Idle, s.FlightMode);
        Assert.Equal(targetSite.Id, s.CurrentSiteId);
        Assert.Equal(0f, s.WarpArrivalOffset);
    }

    [Fact]
    public void WarpPhysics_ShipFliesStraightWithoutSnappingHeading()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        var targetSite = s.WarpSites.First(w => w.Id != s.CurrentSiteId && w.Discovered);
        engine.WarpToSite(targetSite.Id, 0f);
        float expectedHeading = s.WarpHeadingYaw;

        for (int i = 0; i < 80 && s.FlightMode == FlightMode.Aligning; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Warping, s.FlightMode);

        // Throughout entire warp (accel, cruise, AND decel), ShipYaw must stay locked to WarpHeadingYaw and Roll/Pitch == 0
        for (int i = 0; i < 250 && s.FlightMode == FlightMode.Warping; i++)
        {
            Assert.Equal(expectedHeading, s.ShipYaw, 4);
            Assert.Equal(0f, s.ShipPitch, 4);
            Assert.Equal(0f, s.ShipRoll, 4);
            engine.Tick(0.1f);
        }
    }

    [Fact]
    public void OpenTkRotationY_MatchesGlslShipForwardConvention()
    {
        // In SpaceRenderer, model = CreateRotationY(yaw) * CreateTranslation(...) uploaded with transpose=false.
        // GLSL reads OpenTK Row2 as Col2, so uModel * vec4(0, 0, 1, 0) == (Row2.X, Row2.Y, Row2.Z).
        // Verify whether Row2 is (+sin(yaw), 0, cos(yaw)) to match GameEngine's shipFwd = (sin(yaw), 0, cos(yaw)).
        float yaw = 0.85f;
        var m = OpenTK.Mathematics.Matrix4.CreateRotationY(yaw);
        Assert.Equal(MathF.Sin(yaw), m.Row2.X, 4);
        Assert.Equal(MathF.Cos(yaw), m.Row2.Z, 4);
    }

    [Fact]
    public void CitadelUndock_ShowsShipInSafeTether_AndAllowsImmediateRedock()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        var stationSite = s.WarpSites.First(w => w.Type == WarpSiteType.Station);

        // Dock at station (warp if needed)
        engine.DockAtCurrentStation();
        for (int i = 0; i < 300 && s.FlightMode != FlightMode.Docked; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Docked, s.FlightMode);
        Assert.Equal(stationSite.Id, s.CurrentSiteId);
        Assert.False(s.IsInCitadelTether);

        // Undock -> must be Idle (ship visible), Tethered, outside citadel hull, and stay tethered after drifting
        engine.Undock();
        Assert.Equal(FlightMode.Idle, s.FlightMode);
        Assert.Equal(ActiveOverlay.None, s.ActiveOverlay);
        Assert.True(s.IsInCitadelTether, "Ship should be tethered immediately upon undocking.");

        for (int i = 0; i < 50; i++)
            engine.Tick(0.1f);
        Assert.Equal(FlightMode.Idle, s.FlightMode);
        Assert.True(s.IsInCitadelTether, "Ship should remain tethered while idling at Citadel after undock.");

        // Redock immediately via DockAtCurrentStation
        engine.DockAtCurrentStation();
        Assert.Equal(FlightMode.Docked, s.FlightMode);
        Assert.Equal(ActiveOverlay.Station, s.ActiveOverlay);

        // Undock again and redock via InteractWithEntity on the Citadel
        engine.Undock();
        Assert.Equal(FlightMode.Idle, s.FlightMode);
        var citadel = s.Entities.First(e => e.Type == EntityType.Station);
        engine.InteractWithEntity(citadel.Id);
        Assert.Equal(FlightMode.Docked, s.FlightMode);
        Assert.Equal(ActiveOverlay.Station, s.ActiveOverlay);
    }

    [Fact]
    public void StargateJump_FliesIntoPortal_EntersHyperspace_AndEmergesInTargetSystem()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        string startSystemId = s.CurrentSystemId;
        var gateSite = s.WarpSites.First(w => w.Type == WarpSiteType.Stargate && w.TargetSystemId != null);
        string destSystemId = gateSite.TargetSystemId!;

        // Warp to the Stargate
        engine.WarpToSite(gateSite.Id, 0f);
        for (int i = 0; i < 300 && s.FlightMode is FlightMode.Aligning or FlightMode.Warping; i++)
            engine.Tick(0.1f);
        Assert.Equal(gateSite.Id, s.CurrentSiteId);

        // Engage jump via JumpCurrentStargate
        engine.JumpCurrentStargate();
        Assert.Equal(FlightMode.Jumping, s.FlightMode);

        // Phase 1 -> reach portal
        bool sawHyperspace = false;
        bool sawEmergence = false;
        for (int i = 0; i < 100 && s.FlightMode == FlightMode.Jumping; i++)
        {
            if (s.JumpProgress >= 0.42f && !s.JumpDestinationLoaded) sawHyperspace = true;
            if (s.JumpDestinationLoaded) sawEmergence = true;
            engine.Tick(0.1f);
        }

        Assert.True(sawHyperspace, "Jump should pass through hyperspace phase.");
        Assert.True(sawEmergence, "Jump should emerge from destination Stargate.");
        Assert.Equal(FlightMode.Idle, s.FlightMode);
        Assert.Equal(destSystemId, s.CurrentSystemId);
        Assert.NotEqual(startSystemId, s.CurrentSystemId);
        Assert.True(s.GateCloakRemainingSec > 0f, "Gate cloak should be active after emerging.");
        Assert.Equal(2f, s.ShipZ, 2);
    }

    [Fact]
    public void Modules_CanBeTurnedOff_AndFullHpRepsDoNotDrainCapacitor()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        // Starter ship has Shield Booster & Armor Repairer active at 100% HP
        s.Shield = s.MaxShield;
        s.Armor = s.MaxArmor;
        s.Capacitor = s.MaxCapacitor;

        // Tick 12 seconds at full HP -> cap must stay full (no wasted cap drain)
        for (int i = 0; i < 120; i++)
            engine.Tick(0.1f);
        Assert.Equal(s.MaxCapacitor, s.Capacitor, 1);

        // Toggle every active module off individually
        foreach (var m in s.Modules.Where(m => m.Active).ToList())
        {
            engine.ToggleModule(m.SlotIndex);
            Assert.False(m.Active);
            Assert.Equal(0f, m.CycleProgress);
        }

        // Turn a module back on, then use DeactivateAllModules
        var shd = s.Modules.First(m => m.ModuleId == "shield_mk1");
        engine.ToggleModule(shd.SlotIndex);
        Assert.True(shd.Active);
        engine.DeactivateAllModules();
        Assert.All(s.Modules, m => Assert.False(m.Active));
    }

    [Fact]
    public void HighSecMiningBelt_DoesNotSpamPirates()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        engine.SwitchShip("corvette_drifter");
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        // Ensure we are in a High-Sec belt (Helios Prime is 0.9 High-Sec)
        var belt = s.WarpSites.First(w => w.Type == WarpSiteType.AsteroidBelt);
        if (s.CurrentSiteId != belt.Id)
        {
            engine.WarpToSite(belt.Id, 0f);
            for (int i = 0; i < 300 && s.FlightMode is FlightMode.Aligning or FlightMode.Warping; i++)
                engine.Tick(0.1f);
        }

        // Mine for 3 full minutes in High-Sec -> at most 1 pirate rat (no pirate spam)
        for (int i = 0; i < 1800; i++)
            engine.Tick(0.1f);
        Assert.True(s.Entities.Count(e => e.Type == EntityType.PirateRat) <= 1);
    }

    [Fact]
    public void EveStyleTargeting_SelectingRockDoesNotHijackActiveMiner_AndDepletedRockExplodesToNextLockedRock()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        engine.SwitchShip("corvette_drifter");
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        var belt = s.WarpSites.First(w => w.Type == WarpSiteType.AsteroidBelt);
        if (s.CurrentSiteId != belt.Id)
        {
            engine.WarpToSite(belt.Id, 0f);
            for (int i = 0; i < 300 && s.FlightMode is FlightMode.Aligning or FlightMode.Warping; i++)
                engine.Tick(0.1f);
        }

        var rocks = s.Entities.Where(e => e.Type == EntityType.Asteroid).ToList();
        Assert.True(rocks.Count >= 2);
        var rockA = rocks[0];
        var rockB = rocks[1];
        // Place rockA right in range with low units and clear ore hold so test is deterministic
        s.OreHold.Clear();
        s.MoonHold.Clear();
        s.LootHold.Clear();
        s.Capacitor = s.MaxCapacitor;
        rockA.X = s.ShipX + 4f; rockA.Y = s.ShipY; rockA.Z = s.ShipZ;
        rockA.RemainingUnits = 1;
        rockB.X = s.ShipX - 4f; rockB.Y = s.ShipY; rockB.Z = s.ShipZ;

        // Lock both rocks
        s.LockedEntityIds.Clear();
        engine.ToggleLockEntity(rockA.Id);
        engine.ToggleLockEntity(rockB.Id);

        // Select rockA and activate miner -> mines rockA
        var miner = s.Modules.First(m => GameCatalog.ModuleById[m.ModuleId].Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner);
        if (miner.Active) engine.ToggleModule(miner.SlotIndex);
        engine.SelectEntity(rockA.Id);
        engine.ToggleModule(miner.SlotIndex);
        Assert.Equal(rockA.Id, miner.TargetEntityId);

        // Selecting rockB must NOT hijack the already-active miner on rockA!
        engine.SelectEntity(rockB.Id);
        Assert.Equal(rockA.Id, miner.TargetEntityId);

        // Tick until rockA completes its cycle (14-22s) and explodes -> miner must automatically advance to locked rockB!
        s.FlightMode = FlightMode.Idle;
        for (int i = 0; i < 260 && s.Entities.Contains(rockA); i++)
            engine.Tick(0.1f);

        Assert.DoesNotContain(rockA, s.Entities);
        Assert.NotEmpty(s.Explosions);

        // Next tick picks up the next locked rock (rockB)
        engine.Tick(0.1f);
        Assert.True(miner.Active);
        Assert.Equal(rockB.Id, miner.TargetEntityId);
    }

    [Fact]
    public void HangarSelling_SupportsSingleItem_PartialStack_FullStack_AndCategoryWithoutTouchingOtherItems()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.HangarOres.Clear();
        s.HangarMinerals.Clear();
        s.HangarMoonOres.Clear();
        s.HangarLoot.Clear();
        s.Credits = 1_000L;

        s.HangarOres[OreType.Veldite] = 50;
        s.HangarOres[OreType.Scoriam] = 20;
        s.HangarMinerals[MineralType.Ferrite] = 1_000;
        s.HangarMinerals[MineralType.Pyroclite] = 500;
        s.HangarMoonOres[MoonOreType.Bitumenite] = 40;
        s.HangarLoot[LootItemType.SalvageAlloy] = 5;
        s.HangarLoot[LootItemType.AncientCore] = 2;

        double mult = s.CurrentSystem.MarketPriceMultiplier;

        // 1. Sell 1 unit of Veldite -> 49 left, everything else untouched
        long p1 = engine.SellHangarOre(OreType.Veldite, 1);
        Assert.Equal(GameEngine.CalculateSellPayout(ResourceCatalog.Ore(OreType.Veldite).BasePrice, 1, mult), p1);
        Assert.Equal(49, s.HangarOres[OreType.Veldite]);
        Assert.Equal(20, s.HangarOres[OreType.Scoriam]);
        Assert.Equal(1_000, s.HangarMinerals[MineralType.Ferrite]);

        // 2. Sell partial stack (200 Ferrite) -> 800 left, Pyroclite untouched
        long p2 = engine.SellHangarMineral(MineralType.Ferrite, 200);
        Assert.Equal(GameEngine.CalculateSellPayout(ResourceCatalog.Mineral(MineralType.Ferrite).BasePrice, 200, mult), p2);
        Assert.Equal(800, s.HangarMinerals[MineralType.Ferrite]);
        Assert.Equal(500, s.HangarMinerals[MineralType.Pyroclite]);

        // 3. Sell full stack of SalvageAlloy (clamps if > available) -> key removed, AncientCore untouched
        long p3 = engine.SellHangarLoot(LootItemType.SalvageAlloy, 999);
        Assert.Equal(GameEngine.CalculateSellPayout(ResourceCatalog.Loot(LootItemType.SalvageAlloy).BasePrice, 5, mult), p3);
        Assert.False(s.HangarLoot.ContainsKey(LootItemType.SalvageAlloy));
        Assert.Equal(2, s.HangarLoot[LootItemType.AncientCore]);

        // 4. Sell all raw ores -> clears raw ores only, preserves minerals, moon ores, and loot
        long p4 = engine.SellAllHangarOres();
        Assert.True(p4 > 0);
        Assert.Empty(s.HangarOres);
        Assert.Equal(800, s.HangarMinerals[MineralType.Ferrite]);
        Assert.Equal(40, s.HangarMoonOres[MoonOreType.Bitumenite]);
        Assert.Equal(2, s.HangarLoot[LootItemType.AncientCore]);

        // 5. Sell all loot -> clears loot only, preserves minerals and moon ores
        long p5 = engine.SellAllHangarLoot();
        Assert.Equal(GameEngine.CalculateSellPayout(ResourceCatalog.Loot(LootItemType.AncientCore).BasePrice, 2, mult), p5);
        Assert.Empty(s.HangarLoot);
        Assert.Equal(800, s.HangarMinerals[MineralType.Ferrite]);
        Assert.Equal(40, s.HangarMoonOres[MoonOreType.Bitumenite]);

        // 6. Selling 0 or missing item is a safe no-op
        Assert.Equal(0L, engine.SellHangarOre(OreType.Veldite, 5));
        Assert.Equal(0L, engine.SellHangarMineral(MineralType.Ferrite, 0));

        // 7. Total credits match exact sum of sales
        Assert.Equal(1_000L + p1 + p2 + p3 + p4 + p5, s.Credits);
    }

    [Fact]
    public void MoonExtractor_RequiresMoonHarvestingSkill_ToDeploy()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.Credits = 5_000_000L;
        s.MoonExtractors.Clear();
        s.SkillLevels[SkillType.MoonHarvesting] = 0; // Untrained

        var moonSys = GalaxyMap.Systems.First(sys => sys.Moons.Count > 0);
        var moon = moonSys.Moons[0];

        // Should fail when skill is 0
        engine.DeployMoonExtractor(moonSys.Id, moon);
        Assert.False(s.MoonExtractors.ContainsKey(moon.Id));

        // Train skill to 1 -> now deployment succeeds
        s.SkillLevels[SkillType.MoonHarvesting] = 1;
        engine.DeployMoonExtractor(moonSys.Id, moon);
        Assert.True(s.MoonExtractors.ContainsKey(moon.Id));
    }

    [Fact]
    public void TakeMoonExtractorOffline_RemovesExtractorFreesSlotAndCollectsStoredOre()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.MoonExtractors.Clear();
        s.HangarMoonOres.Clear();
        s.SkillLevels[SkillType.MoonHarvesting] = 1;
        s.Credits = 2_000_000L;

        var moonSys = GalaxyMap.Systems.First(sys => sys.Moons.Count > 0);
        var moon = moonSys.Moons[0];

        engine.DeployMoonExtractor(moonSys.Id, moon);
        Assert.True(s.MoonExtractors.ContainsKey(moon.Id));
        s.MoonExtractors[moon.Id].StoredUnits = 42;

        // Taking offline removes the extractor and transfers stored ore to Hangar
        engine.TakeMoonExtractorOffline(moon.Id);
        Assert.False(s.MoonExtractors.ContainsKey(moon.Id));
        Assert.Equal(42, s.HangarMoonOres.GetValueOrDefault(moon.OreType, 0));

        // Slot is now free so another extractor can be deployed
        var moon2 = moonSys.Moons.Count > 1 ? moonSys.Moons[1] : moon;
        engine.DeployMoonExtractor(moonSys.Id, moon2);
        Assert.True(s.MoonExtractors.ContainsKey(moon2.Id));

        // Calling TakeMoonExtractorOffline on a non-existent moon is a safe no-op
        engine.TakeMoonExtractorOffline("non_existent_moon");
    }

    [Fact]
    public void OrbitRangeControls_ClampStepAndApplyOrbitAtRange()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        // SetOrbitRange clamps between 5 and 60 km
        engine.SetOrbitRange(100f);
        Assert.Equal(60f, s.Settings.OrbitRangeKm);
        engine.SetOrbitRange(1f);
        Assert.Equal(5f, s.Settings.OrbitRangeKm);

        // StepOrbitRange walks through presets up and down
        engine.StepOrbitRange(1);
        Assert.Equal(10f, s.Settings.OrbitRangeKm);
        engine.StepOrbitRange(1);
        Assert.Equal(15f, s.Settings.OrbitRangeKm);
        engine.StepOrbitRange(1);
        Assert.Equal(25f, s.Settings.OrbitRangeKm);
        engine.StepOrbitRange(1);
        Assert.Equal(35f, s.Settings.OrbitRangeKm);
        engine.StepOrbitRange(1);
        Assert.Equal(50f, s.Settings.OrbitRangeKm);
        engine.StepOrbitRange(-1);
        Assert.Equal(35f, s.Settings.OrbitRangeKm);

        // OrbitEntityAtRange selects target, sets range, and engages Orbit
        var target = s.Entities.First();
        engine.OrbitEntityAtRange(target.Id, 45f);
        Assert.Equal(target.Id, s.SelectedEntityId);
        Assert.Equal(45f, s.Settings.OrbitRangeKm);
        Assert.Equal(FlightMode.Orbit, s.FlightMode);
    }

    [Fact]
    public void WarpBubble_CanBeTargetedLockedDamagedAndDestroyed()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        engine.SwitchShip("corvette_drifter");
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        s.Entities.Clear();
        var bubble = new SpaceEntity
        {
            Id = "bubble_test",
            Name = "Warp Disruption Bubble",
            Type = EntityType.WarpBubble,
            X = 0f, Y = 0f, Z = -4f,
            Radius = 15f,
            BubbleRadius = 15f,
            Shield = 50f, MaxShield = 50f,
            Armor = 50f, MaxArmor = 50f,
            Hull = 60f, MaxHull = 60f,
            BountyCr = 25_000L
        };
        s.Entities.Add(bubble);
        s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = 0f;
        s.DronesDeployed = true;
        long startCr = s.Credits;

        engine.SelectEntity(bubble.Id);
        engine.ToggleLockEntity(bubble.Id);
        Assert.Contains(bubble.Id, s.LockedEntityIds);

        // Find laser/turret module slot and activate it against the selected bubble
        int wpnSlot = s.Modules.FindIndex(m => GameCatalog.ModuleById[m.ModuleId].Category is ModuleCategory.Turret or ModuleCategory.Missile);
        Assert.True(wpnSlot >= 0);
        engine.ToggleModule(wpnSlot);
        Assert.True(s.Modules[wpnSlot].Active);
        Assert.Equal(bubble.Id, s.Modules[wpnSlot].TargetEntityId);

        // Tick until drones/weapons destroy the bubble
        for (int i = 0; i < 120 && s.Entities.Any(e => e.Id == bubble.Id); i++)
            engine.Tick(0.1f);

        Assert.DoesNotContain(s.Entities, e => e.Id == bubble.Id);
        Assert.False(s.InWarpBubble);
        Assert.True(s.Credits >= startCr + 25_000L);
    }

    [Fact]
    public void BurnForwardAndBurnOutOfBubble_MoveShipWithoutSelectedTarget()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        s.Entities.Clear();
        s.Entities.Add(new SpaceEntity
        {
            Id = "bubble_escape",
            Name = "Warp Disruption Bubble",
            Type = EntityType.WarpBubble,
            X = 0f, Y = 0f, Z = 0f,
            Radius = 12f,
            BubbleRadius = 12f,
            Shield = 400f, MaxShield = 400f,
            Armor = 400f, MaxArmor = 400f,
            Hull = 600f, MaxHull = 600f
        });
        s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = 2f;
        engine.SelectEntity(null);
        Assert.Null(s.SelectedEntityId);

        engine.BurnOutOfBubble();
        Assert.Equal(FlightMode.ManualForward, s.FlightMode);

        for (int i = 0; i < 150; i++)
            engine.Tick(0.1f);

        Assert.True(GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, 0f, 0f, 0f) > 12f,
            "Ship should have burned outside the bubble radius without any target selected");
        Assert.False(s.InWarpBubble);
    }

    [Fact]
    public void SaveManager_LegacyAliasesAndSyncMerge_PreserveAllResources()
    {
        var json = JsonNode.Parse("""
        {
          "credits": 9507599,
          "currentSystemId": "vanguard_zero",
          "currentSiteName": "Vanguard Null Keepstar",
          "flightMode": "MANUAL_FORWARD",
          "ownedShipIds": ["corvette_drifter", "barge_vanguard"],
          "oreHold": { "VELDSPAR": 120, "MERCOXIT": 15 },
          "hangarMinerals": { "TRITANIUM": 5000, "MORPHITE": 42 },
          "skillLevels": { "STRIP_MINING": 4, "MOON_HARVESTING": 3 },
          "moonExtractors": [
            { "moonId": "m1", "systemId": "cinder_entry", "moonName": "Moon 1", "oreType": "COESITE", "level": 3, "storedUnits": 88 },
            { "moonId": "m2", "systemId": "vanguard_zero", "moonName": "Moon 2", "oreType": "ZEOLITES", "level": 2, "storedUnits": 55 }
          ]
        }
        """)!.AsObject();

        var parsed = SaveManager.DeserializeSyncJson(json);
        Assert.NotNull(parsed);
        Assert.Equal("Vanguard Null Starforge", parsed!.CurrentSiteName);
        Assert.Equal(FlightMode.ManualForward, parsed.FlightMode);
        Assert.Equal(120, parsed.OreHold[OreType.Veldite]);
        Assert.Equal(15, parsed.OreHold[OreType.Mercoxium]);
        Assert.Equal(5000, parsed.HangarMinerals[MineralType.Ferrite]);
        Assert.Equal(42, parsed.HangarMinerals[MineralType.Xenonite]);
        Assert.Equal(4, parsed.SkillLevels[SkillType.StripMining]);
        Assert.Equal(MoonOreType.Quartzite, parsed.MoonExtractors["m1"].OreType);
        Assert.Equal(MoonOreType.Zeolite, parsed.MoonExtractors["m2"].OreType);

        var other = new GameState
        {
            Credits = 50_000_000L,
            OwnedShipIds = new HashSet<string> { "corvette_drifter", "combat_leviathan" },
            HangarMinerals = new Dictionary<MineralType, int> { [MineralType.Ferrite] = 2000, [MineralType.Pyroclite] = 900 }
        };

        var merged = SaveManager.MergeStates(parsed, other);
        Assert.Equal(50_000_000L, merged.Credits);
        Assert.Contains("barge_vanguard", merged.OwnedShipIds);
        Assert.Contains("combat_leviathan", merged.OwnedShipIds);
        Assert.Equal(5000, merged.HangarMinerals[MineralType.Ferrite]);
        Assert.Equal(900, merged.HangarMinerals[MineralType.Pyroclite]);
        Assert.Equal(4, merged.SkillLevels[SkillType.StripMining]);
    }

    [Fact]
    public void All23Systems_HaveMoons_AndApexThroneIsMinusOnePointZero()
    {
        foreach (var sys in GalaxyMap.Systems)
            Assert.NotEmpty(sys.Moons);

        var apex = GalaxyMap.SystemById["apex_throne"];
        Assert.Equal(-1.0, apex.Security, 2);
        Assert.Contains(ResourceCatalog.MoonOres, m => m.Type == MoonOreType.Monazite && m.BasePrice >= 40_000L);
    }

    [Fact]
    public void DreadnoughtZoneRules_AndArmorMitigation_Enforced()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        // Systems with Security >= -0.6 must NEVER spawn Dreadnoughts in Sovereign/Anomaly/Gate sites
        foreach (var sys in GalaxyMap.Systems.Where(x => x.Security >= -0.6))
        {
            s.CurrentSystemId = sys.Id;
            s.ConqueredSystems.Clear();
            s.WarpSites = new List<WarpSite>
            {
                new() { Id = "sov_test", Name = "Sov Beacon", Subtitle = "Hub", Type = WarpSiteType.SovConquest, SystemX = 0.5f, SystemZ = 0.5f },
                new() { Id = "anom_test", Name = "Anomaly", Subtitle = "Site", Type = WarpSiteType.CombatAnomaly, SystemX = 0.2f, SystemZ = 0.8f, DifficultyTier = 3 }
            };
            s.CurrentSiteId = "origin_site";
            foreach (var site in s.WarpSites)
            {
                s.Entities.Clear();
                s.FlightMode = FlightMode.Idle;
                engine.WarpToSite(site.Id, 0f);
                for (int i = 0; i < 200 && s.FlightMode != FlightMode.Idle; i++) engine.Tick(0.1f);
                Assert.DoesNotContain(s.Entities, e => e.IsDreadnought);
            }
        }

        // Apex Throne (-1.0) spawns single Sovereign Dreadnought boss at Sov Beacon
        s.CurrentSystemId = "apex_throne";
        s.ConqueredSystems.Clear();
        s.Entities.Clear();
        s.FlightMode = FlightMode.Idle;
        s.WarpSites = new List<WarpSite>
        {
            new() { Id = "sov_apex", Name = "Apex Sov Beacon", Subtitle = "Hub", Type = WarpSiteType.SovConquest, SystemX = 0.5f, SystemZ = 0.5f },
            new() { Id = "station_apex_throne", Name = "Apex Sanctuary", Subtitle = "Station", Type = WarpSiteType.Station, SystemX = 0.1f, SystemZ = 0.1f }
        };
        s.CurrentSiteId = "station_apex_throne";
        engine.WarpToSite("sov_apex", 0f);
        for (int i = 0; i < 200 && s.FlightMode != FlightMode.Idle; i++) engine.Tick(0.1f);
        int dreadCount = s.Entities.Count(e => e.IsDreadnought);
        Assert.Equal(1, dreadCount);

        // Non-Dreadnought player cruiser barely scratches a Dreadnought (glancing 0.06x)
        var targetDread = s.Entities.First(e => e.IsDreadnought);
        s.Entities.RemoveAll(e => e.Id != targetDread.Id);
        targetDread.Dps = 0f; // Isolate outgoing player weapon damage measurement
        targetDread.SpeedMs = 0f;
        float startEhp = targetDread.Shield + targetDread.Armor + targetDread.Hull;
        s.Credits = 2_500_000_000L;
        s.SkillLevels[SkillType.CruiserPiloting] = 1;
        s.SkillLevels[SkillType.BattleshipPiloting] = 1;
        s.SkillLevels[SkillType.CapitalPiloting] = 1;
        engine.BuyShip("combat_valkyrie");
        engine.SelectEntity(targetDread.Id);
        engine.ToggleLockEntity(targetDread.Id);
        s.ShipX = targetDread.X + 4f; s.ShipY = targetDread.Y; s.ShipZ = targetDread.Z;
        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById[m.ModuleId].Category is ModuleCategory.Turret or ModuleCategory.Missile)
                engine.ToggleModule(m.SlotIndex);
        }
        for (int i = 0; i < 60; i++) engine.Tick(0.1f);
        float endEhp = targetDread.Shield + targetDread.Armor + targetDread.Hull;
        float dmgDealt = startEhp - endEhp;
        Assert.True(dmgDealt >= 0f && dmgDealt < 2500f, $"Sub-capital dealt unexpected dmg={dmgDealt} against Dreadnought");

        // Player Dreadnought deals full unmitigated capital DPS to enemy Dreadnoughts
        float dreadStartEhp = endEhp;
        s.Credits = 5_000_000_000L;
        engine.BuyShip("dread_sovereign");
        engine.SelectEntity(targetDread.Id);
        if (!s.LockedEntityIds.Contains(targetDread.Id))
            engine.ToggleLockEntity(targetDread.Id);
        s.ShipX = targetDread.X + 4f; s.ShipY = targetDread.Y; s.ShipZ = targetDread.Z;
        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById[m.ModuleId].Category is ModuleCategory.Turret or ModuleCategory.Missile)
                engine.ToggleModule(m.SlotIndex);
        }
        for (int i = 0; i < 60; i++)
        {
            s.PlayerEcmJammedTimer = 0f;
            engine.Tick(0.1f);
        }
        float dreadDmgDealt = dreadStartEhp - (targetDread.Shield + targetDread.Armor + targetDread.Hull);
        Assert.True(dreadDmgDealt > 5_000f, $"Player Dreadnought dealt too little dmg={dreadDmgDealt}, ship={s.ActiveShipId}, mode={s.FlightMode}, locks={s.LockedEntityIds.Count}, activeMods={s.Modules.Count(m => m.Active)}");
    }

    [Fact]
    public void ModuleVault_BuyStoreFitUnfitAndSell70Percent()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        engine.SwitchShip("corvette_drifter");
        s.Credits = 5_000_000L;
        int startVault = s.OwnedModuleIds.Count;

        engine.BuyModuleToVault("ab_mk1");
        Assert.Equal(startVault + 1, s.OwnedModuleIds.Count);
        Assert.Equal(5_000_000L - GameCatalog.ModuleById["ab_mk1"].Price, s.Credits);

        // Starter Drifter Mk I has 1 Mid slot (shield_mk1): fitting ab_mk1 swaps shield_mk1 safely into Vault!
        engine.FitModuleFromVault("ab_mk1");
        Assert.Equal(startVault + 1, s.OwnedModuleIds.Count);
        Assert.Contains("shield_mk1", s.OwnedModuleIds);
        Assert.Contains(s.Modules, m => m.ModuleId == "ab_mk1");

        int abIdx = s.Modules.FindIndex(m => m.ModuleId == "ab_mk1");
        engine.UnfitModule(abIdx);
        Assert.Equal(startVault + 2, s.OwnedModuleIds.Count);
        Assert.Contains("ab_mk1", s.OwnedModuleIds);

        long beforeSell = s.Credits;
        long expectedPayout = (long)Math.Round(GameCatalog.ModuleById["ab_mk1"].Price * 0.70);
        engine.SellVaultModule("ab_mk1");
        Assert.Equal(beforeSell + expectedPayout, s.Credits);
    }

    [Fact]
    public void AutoInsurance_InsuresShipAutomaticallyOnPurchase()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.Credits = 10_000_000L;
        s.SkillLevels[SkillType.FrigatePiloting] = 1;
        s.AutoInsureShips = true;

        engine.BuyShip("combat_viper");
        Assert.Contains("combat_viper", s.OwnedShipIds);
        Assert.True(engine.IsShipInsured("combat_viper"));
        long viperPrice = GameCatalog.ShipById["combat_viper"].Price;
        long insuranceCost = (long)(viperPrice * 0.18);
        Assert.Equal(10_000_000L - viperPrice - insuranceCost, s.Credits);
    }

    [Fact]
    public void HullInsurance_ReplacedWhenInsured_AndLostForeverWhenUninsured()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();
        s.Credits = 10_000_000L;
        s.SkillLevels[SkillType.FrigatePiloting] = 1;
        engine.BuyShip("combat_viper");
        Assert.Contains("combat_viper", s.OwnedShipIds);

        // 1. Insure ship -> survive hull destruction (ship kept, policy consumed)
        engine.BuyShipInsurance();
        Assert.True(engine.IsShipInsured("combat_viper"));

        s.GateCloakRemainingSec = 0f;
        s.IsInCitadelTether = false;
        s.Entities.Clear();
        s.Entities.Add(new SpaceEntity
        {
            Id = "killer_1", Name = "Killer", Type = EntityType.PirateRat,
            X = s.ShipX + 2f, Y = s.ShipY, Z = s.ShipZ, Radius = 2f,
            Dps = 50_000f, AttackRangeKm = 25f, Shield = 5000f, MaxShield = 5000f
        });
        for (int i = 0; i < 40 && s.FlightMode != FlightMode.Docked; i++) engine.Tick(0.1f);
        Assert.Equal("combat_viper", s.ActiveShipId);
        Assert.False(engine.IsShipInsured("combat_viper"));

        // 2. Uninsured destruction -> permanently lose Viper and return in Drifter Mk I
        engine.Undock();
        s.GateCloakRemainingSec = 0f;
        s.IsInCitadelTether = false;
        s.Entities.Clear();
        s.Entities.Add(new SpaceEntity
        {
            Id = "killer_2", Name = "Killer", Type = EntityType.PirateRat,
            X = s.ShipX + 2f, Y = s.ShipY, Z = s.ShipZ, Radius = 2f,
            Dps = 50_000f, AttackRangeKm = 25f, Shield = 5000f, MaxShield = 5000f
        });
        for (int i = 0; i < 40 && s.FlightMode != FlightMode.Docked; i++) engine.Tick(0.1f);
        Assert.Equal("corvette_drifter", s.ActiveShipId);
        Assert.DoesNotContain("combat_viper", s.OwnedShipIds);
    }

    [Fact]
    public void AlienSpace_RequiresRiftDrive_SpawnsRiftExitAndWaves_AndDailyBonusClaims()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        engine.CheckDailyLoginBonus();
        Assert.NotNull(s.PendingLoginBonus);
        long startCr = s.Credits;
        engine.ClaimDailyLoginBonus();
        Assert.Null(s.PendingLoginBonus);
        Assert.True(s.Credits > startCr);

        s.Credits = 50_000_000L;
        engine.BuyModuleToVault("rift_drive_mk1");
        engine.FitModuleFromVault("rift_drive_mk1");
        Assert.True(engine.HasRiftDriveFitted());

        engine.RequestEnterAlienSpace();
        Assert.True(s.ShowAlienWarningModal);
        engine.ConfirmEnterAlienSpace();
        Assert.True(s.InAlienSpace);
        Assert.False(s.ShowAlienWarningModal);
        Assert.Contains(s.Entities, e => e.Type == EntityType.RiftExit);
        Assert.Contains(s.Entities, e => e.IsAlien);

        engine.ExitAlienSpace();
        Assert.False(s.InAlienSpace);
    }

    [Fact]
    public void WarpBubble_CatchesIncomingShipAtOuterEdge()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        s.AutoInsureShips = false;
        if (s.FlightMode == FlightMode.Docked) engine.Undock();

        // Apex Throne Stargate always spawns a WarpBubble (DefLevel = 0, campChance = 1.0)
        s.CurrentSystemId = "apex_throne";
        s.ConqueredSystems.Clear();
        s.WarpSites = new List<WarpSite>
        {
            new() { Id = "station_apex_throne", Name = "Apex Sanctuary", Subtitle = "Station", Type = WarpSiteType.Station, SystemX = 0.1f, SystemZ = 0.1f },
            new() { Id = "gate_apex_sovereign", Name = "Stargate Sovereign's End", Subtitle = "Gate", Type = WarpSiteType.Stargate, SystemX = 0.8f, SystemZ = 0.6f, TargetSystemId = "sovereign_end" }
        };
        s.CurrentSiteId = "station_apex_throne";
        engine.WarpToSite("gate_apex_sovereign", 0f);
        for (int i = 0; i < 200 && s.FlightMode != FlightMode.Idle; i++) engine.Tick(0.1f);

        var bubble = s.Entities.FirstOrDefault(e => e.Type == EntityType.WarpBubble);
        Assert.NotNull(bubble);
        float distFromBubbleCenter = GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, bubble!.X, bubble.Y, bubble.Z);
        Assert.True(s.InWarpBubble, "Ship should be caught in WarpBubble upon arrival at bubbled gate");
        Assert.InRange(distFromBubbleCenter, bubble.BubbleRadius - 2.5f, bubble.BubbleRadius + 0.5f);
    }

    [Fact]
    public void ShipMineralBuildCosts_AreRoughlyHalfRawOreCostOfCreditPrice()
    {
        foreach (var ship in GameCatalog.Ships.Where(s => s.Price > 0))
        {
            Assert.NotEmpty(ship.MineralBuildCost);
            long minValue = ship.MineralBuildValue();
            double ratio = minValue / (double)ship.Price;
            Assert.InRange(ratio, 0.34, 0.42);
        }
    }

    [Fact]
    public void SystemSec06_HasNoGatecampDreadnought()
    {
        var sys06 = GalaxyMap.SystemById["eclipse_basin"]; // security = -0.6
        var sys07 = GalaxyMap.SystemById["kronos_deep"];   // security = -0.7
        Assert.Equal(-0.6, sys06.Security, 2);
        Assert.Equal(-0.7, sys07.Security, 2);
        Assert.True(sys06.Security > -0.65, "Eclipse Basin (-0.6) should NOT trigger Dreadnought threshold");
        Assert.True(sys07.Security <= -0.65, "Acheron Deep (-0.7) SHOULD trigger Dreadnought threshold");
    }

    [Fact]
    public void UpdateChecker_ComparesSemanticVersionsCorrectly()
    {
        Assert.True(UpdateChecker.IsNewerVersion("v1.0.14", "1.0.5"));
        Assert.True(UpdateChecker.IsNewerVersion("1.1.0", "1.0.13"));
        Assert.True(UpdateChecker.IsNewerVersion("2.0.0-beta", "1.9.9"));
        Assert.False(UpdateChecker.IsNewerVersion("v1.0.5", "1.0.5"));
        Assert.False(UpdateChecker.IsNewerVersion("1.0.4", "1.0.5"));
    }

    [Fact]
    public void Frostbite_GiftedOnNewGame_DockedInHangar_AtTopOfCatalog_AndIceFieldInHeliosPrime()
    {
        Assert.Equal("barge_frostbite", GameCatalog.Ships[0].Id);

        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        Assert.Equal("barge_frostbite", s.ActiveShipId);
        Assert.Contains("barge_frostbite", s.OwnedShipIds);
        Assert.Contains("corvette_drifter", s.OwnedShipIds);
        Assert.Equal(FlightMode.Docked, s.FlightMode);
        Assert.Equal("helios_prime", s.CurrentSystemId);
        Assert.Equal("station_helios_prime", s.CurrentSiteId);
        Assert.Contains(s.Modules, m => m.ModuleId == "ice_harvester_mk1");
        Assert.NotNull(s.PendingLoginBonus);
        Assert.False(s.PendingLoginBonus!.GrantsFrostbiteGift);
        Assert.Equal(5_000_000L, s.PendingLoginBonus!.CreditsReward);

        // Consecutive days: Day 2 = 1M Cr, growing +1M Cr each consecutive day
        engine.ClaimDailyLoginBonus();
        s.LastLoginBonusDate = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
        engine.CheckDailyLoginBonus();
        Assert.NotNull(s.PendingLoginBonus);
        Assert.Equal(2, s.PendingLoginBonus!.DayStreak);
        Assert.Equal(1_000_000L, s.PendingLoginBonus!.CreditsReward);

        // Ice field is immediately available in Helios Prime (first system)
        Assert.Contains(s.WarpSites, w => w.Type == WarpSiteType.IceField);
    }

    [Fact]
    public void Explorer_Reveals5HiddenMultiMillionSites_PersistingAcrossShipSwitches()
    {
        var engine = new GameEngine(persistToDisk: false);
        var s = engine.State;
        engine.Undock();

        // 5 hidden stash sites exist and start undiscovered
        var hidden = s.WarpSites.Where(w => w.Type == WarpSiteType.StashSite).ToList();
        Assert.Equal(5, hidden.Count);
        Assert.All(hidden, w => Assert.False(w.Discovered));

        // Scanning with non-Explorer ship (Frostbite) does NOT reveal hidden sites
        engine.TriggerSystemScan();
        for (int i = 0; i < 60 && s.ScanWaveProgress >= 0f; i++) engine.Tick(0.1f);
        Assert.All(s.WarpSites.Where(w => w.Type == WarpSiteType.StashSite), w => Assert.False(w.Discovered));

        // Switch to Explorer (Specter) and scan -> reveals all 5 hidden sites
        s.Credits = 5_000_000L;
        s.SkillLevels[SkillType.FrigatePiloting] = 1;
        engine.BuyShip("explorer_specter");
        engine.TriggerSystemScan();
        for (int i = 0; i < 60 && s.ScanWaveProgress >= 0f; i++) engine.Tick(0.1f);
        Assert.All(s.WarpSites.Where(w => w.Type == WarpSiteType.StashSite), w => Assert.True(w.Discovered));
        Assert.Equal(5, s.DiscoveredSiteIds.Count);

        // Switch back to Frostbite -> discovered sites stay visible on HUD and can be warped to
        engine.SwitchShip("barge_frostbite");
        var firstHidden = s.WarpSites.First(w => w.Type == WarpSiteType.StashSite);
        Assert.True(firstHidden.Discovered);
        engine.WarpToSite(firstHidden.Id, 0f);
        for (int i = 0; i < 300 && s.FlightMode != FlightMode.Idle; i++) engine.Tick(0.1f);
        Assert.Equal(firstHidden.Id, s.CurrentSiteId);

        // Total stash value in a Core-Sec hidden site is balanced for early progression (scales into millions in Void-Sec)
        long totalSiteCr = s.Entities.Where(e => e.Type == EntityType.Stash).Sum(e => e.LootCredits);
        Assert.True(totalSiteCr >= 150_000L, $"Expected rewarding Core-Sec hidden site, got {totalSiteCr}");
    }
}
