using System.Linq;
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
    public void Catalog_Has13Ships_21Modules_12Ores_14Skills()
    {
        Assert.Equal(13, GameCatalog.Ships.Count);
        Assert.Equal(21, GameCatalog.Modules.Count);
        Assert.Equal(12, ResourceCatalog.Ores.Count);
        Assert.Equal(8, ResourceCatalog.Minerals.Count);
        Assert.Equal(14, ResourceCatalog.Skills.Count);
        Assert.Equal(8, ResourceCatalog.Recipes.Count);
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
        var engine = new GameEngine();
        var s = engine.State;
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
}
