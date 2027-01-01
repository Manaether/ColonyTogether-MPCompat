using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using MPCompat_VehicleInteriorFramework;
using Verse;
using Verse.AI;

internal static class UpgradeChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(LegacyLayouts.All.Length == 43, "32 shaped plans, ten divided plans and the center Goliath");
        foreach (var (model, plan) in LegacyLayouts.All)
        {
            var size = new IntVec3(plan.Width + 2, 1, plan.Height + 2);
            var interior = plan.Walls.ToHashSet();
            Layout Match() => LegacyLayouts.Match(model, size, plan.Door, plan.Cab, interior);
            check(Match() == plan, model + " identifies the original " + plan.Width + "x" + plan.Height + " cabin");
            check(LegacyLayouts.Match("Other", size, plan.Door, plan.Cab, interior) == null &&
                LegacyLayouts.Match(model, size, plan.Box, plan.Cab, interior) == null &&
                LegacyLayouts.Match(model, size, plan.Door, plan.Box, interior) == null,
                model + " rejects other models and modified fixtures");
            check(!interior.Contains(plan.Box) && !interior.Contains(plan.Door) && !interior.Contains(plan.Cab) &&
                interior.All(c => c.x > 0 && c.x < size.x - 1 && c.z > 0 && c.z < size.z - 1),
                model + " only factory walls inside the rim can be removed");
            if (interior.Count == 0)
            {
                check(model == "VVE_Goliath" && plan.Width == 9 && plan.Height == 9 &&
                    plan.Cab == new IntVec3(5,0,5) && LegacyLayouts.Match(model, size, plan.Door,
                        new IntVec3(9,0,5), interior) == null, "updated Goliath cannot move its cab twice");
                continue;
            }
            interior.Add(plan.Box);
            check(Match() == null, model + " rejects additional hull walls");
            interior.Remove(plan.Box);
            interior.Remove(plan.Walls[0]);
            check(Match() == null, model + " rejects partial partitions");
            interior.Clear();
            check(Match() == null, model + " already-open cabin cannot be upgraded twice");
        }

        int[] preview = { 7, 9, 23, 24, 25 };
        check(InteriorUpgrade.SamePreview(preview, preview.ToArray()) &&
            !InteriorUpgrade.SamePreview(preview, new[] { 7, 9, 23, 24, 26 }) &&
            !InteriorUpgrade.SamePreview(preview, new[] { 8, 9, 23, 24, 25 }) &&
            !InteriorUpgrade.SamePreview(preview, null), "stale cab, gate or wall requests rejected");
        var cab = (Building)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building"));
        var gate = (Building)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("SimplePortalLib.SimplePortal_Building"));
        var at = new IntVec3(10, 0, 5);
        var mount = Bridge.Vif("SimplePortalLib.IInteriorWallFixture");
        check(InteriorUpgrade.MountedAt(cab, IntVec3.Invalid), "native freestanding cab is recognized");
        foreach (var fixture in new[] { gate, cab })
        {
            AccessTools.Property(mount, "WallMounted").SetValue(fixture, true);
            AccessTools.Property(mount, "MountedWallCell").SetValue(fixture, at);
            check(InteriorUpgrade.MountedAt(fixture, at) && !InteriorUpgrade.MountedAt(fixture, at + IntVec3.North)
                && !InteriorUpgrade.MountedAt(fixture, IntVec3.Invalid), "native VIF door location is checked");
        }
        PartitionChecks(check);
    }

    private static List<Map> maps;
    private static bool TestMaps(ref List<Map> __result) { __result = maps; return false; }

    private sealed class TestWall : Building
    {
        internal bool fail;
        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            Position.GetThingList(Map).Remove(this);
            AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(this, (sbyte)-1);
            if (fail) throw new InvalidOperationException("test interruption");
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(this, (sbyte)0);
            Position.GetThingList(map).Add(this);
        }
    }

    private static void PartitionChecks(Action<bool,string> check)
    {
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.info = (MapInfo)RuntimeHelpers.GetUninitializedObject(typeof(MapInfo));
        AccessTools.Field(typeof(MapInfo), "sizeInt").SetValue(map.info, new IntVec3(8, 1, 6));
        map.cellIndices = new CellIndices(map);
        map.thingGrid = new ThingGrid(map);
        map.reservationManager = new ReservationManager(map);
        map.physicalInteractionReservationManager = new PhysicalInteractionReservationManager();
        maps = new List<Map> { map };
        var h = new Harmony("probe.interior.partition");
        var getter = AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps));
        h.Patch(getter, prefix: new HarmonyMethod(typeof(UpgradeChecks), nameof(TestMaps)));
        try
        {
            var mule = LegacyLayouts.All.Single(p => p.Model == "VVE_Mule" && p.Plan.Width == 6).Plan;
            var covered = new CellRect(1, 1, mule.Width, mule.Height).Where(c => !mule.Walls.Contains(c)).ToArray();
            check(InteriorUpgrade.OriginalArea(mule, covered) && !InteriorUpgrade.OriginalArea(mule, covered.Skip(1))
                && !InteriorUpgrade.OriginalArea(mule, covered.Skip(1).Append(mule.Walls[0])) &&
                !InteriorUpgrade.OriginalArea(mule, covered.Skip(1).Append(IntVec3.Zero)),
                "expand only the unchanged VIF area covering the old floor");
            static ThingDef Def(BuildingProperties properties = null)
            {
                var def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
                def.category = properties == null ? ThingCategory.Item : ThingCategory.Building;
                def.building = properties;
                return def;
            }
            var walls = mule.Walls.Select(c =>
            {
                var wall = new TestWall { Position = c, def = Def(new BuildingProperties { supportsWallAttachments = true }) };
                wall.SpawnSetup(map, false);
                return wall;
            }).ToArray();
            var cargo = new ThingWithComps { stackCount = 37, def = Def() };
            var furniture = new Building { def = Def(new BuildingProperties()) };
            var next = mule.Cab;
            var wallCell = walls[0].Position;
            check(InteriorUpgrade.Clear(map, next, null) && InteriorUpgrade.Clear(map, wallCell, walls[0]),
                "clear cab target and original partition accepted");
            foreach (var obstacle in new Thing[] { furniture, cargo,
                (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn)),
                (Blueprint_Build)RuntimeHelpers.GetUninitializedObject(typeof(Blueprint_Build)) })
            {
                next.GetThingList(map).Add(obstacle);
                check(!InteriorUpgrade.Clear(map, next, null), "cab upgrade refuses " + obstacle.GetType().Name);
                next.GetThingList(map).RemoveAt(0);
            }
            var lamp = new Building { def = Def(new BuildingProperties { isAttachment = true }), Rotation = Rot4.West };
            var lampCell = wallCell + IntVec3.East;
            lampCell.GetThingList(map).Add(lamp);
            check(!InteriorUpgrade.Clear(map, wallCell, walls[0]), "attached wall furniture blocks the operation");
            lampCell.GetThingList(map).Remove(lamp);
            mule.Box.GetThingList(map).Add(cargo);
            lampCell.GetThingList(map).Add(furniture);
            walls[1].fail = true;
            try { InteriorUpgrade.RemovePartitions(map, walls); }
            catch (InvalidOperationException ex) when (ex.Message == "test interruption") { }
            check(walls.All(w => w.Spawned && w.Position.GetThingList(map).Single() == w),
                "partial failure restores the exact factory walls on the original map");
            walls[1].fail = false;
            InteriorUpgrade.RemovePartitions(map, walls);
            check(walls.All(w => !w.Spawned && !w.Destroyed) && mule.Box.GetThingList(map).Single() == cargo &&
                cargo.stackCount == 37 && lampCell.GetThingList(map).Single() == furniture,
                "opening a Mule leaves adjacent furniture and the original cargo stack in place");
            CabChecks(h, check);
        }
        finally
        {
            h.Unpatch(getter, HarmonyPatchType.Prefix, h.Id);
            maps = null;
        }
    }

    // Let VIF decide the mount with simulated walkability and registration.
    private static bool failCab;
    private static bool Walkable(ref bool __result) { __result = true; return false; }

    private static bool Detach(Building __instance)
    {
        __instance.Position.GetThingList(__instance.Map).Remove(__instance);
        AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(__instance, (sbyte)-1);
        return false;
    }

    private static bool Attach(Building __instance, Map __0)
    {
        if (failCab && __instance.Position != __0.Center)
        {
            failCab = false;
            throw new InvalidOperationException("test cab interruption");
        }
        AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(__instance, (sbyte)0);
        __instance.Position.GetThingList(__0).Add(__instance);
        return false;
    }

    private static void CabChecks(Harmony h, Action<bool,string> check)
    {
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        map.info = (MapInfo)RuntimeHelpers.GetUninitializedObject(typeof(MapInfo));
        AccessTools.Field(typeof(MapInfo), "sizeInt").SetValue(map.info, new IntVec3(11, 1, 11));
        map.cellIndices = new CellIndices(map);
        map.thingGrid = new ThingGrid(map);
        map.edificeGrid = new EdificeGrid(map);
        map.terrainGrid = new TerrainGrid(map);
        var floor = (TerrainDef)RuntimeHelpers.GetUninitializedObject(typeof(TerrainDef));
        Array.Fill((TerrainDef[])AccessTools.Field(typeof(TerrainGrid), "topGrid").GetValue(map.terrainGrid), floor);
        var pocket = Bridge.Vif("RVwithPD.InteriorSpaceMapComponent");
        var component = (MapComponent)RuntimeHelpers.GetUninitializedObject(pocket);
        AccessTools.Field(pocket, "ownerThing").SetValue(component,
            RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn")));
        map.components = new List<MapComponent> { component };
        maps[0] = map;
        var edge = new IntVec3(10, 0, 5);
        var hullDef = AccessTools.Field(Bridge.Vif("RVwithPD.InteriorSpaceDefOf"), "Furia_InteriorSpaceWall");
        var before = hullDef.GetValue(null);
        var seatType = Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building");
        var spawn = AccessTools.DeclaredMethod(seatType, "SpawnSetup");
        var despawn = AccessTools.DeclaredMethod(seatType, "DeSpawn");
        var walkable = AccessTools.Method(typeof(GenGrid), "Walkable", new[] { typeof(IntVec3), typeof(Map) });
        h.Patch(walkable, prefix: new HarmonyMethod(typeof(UpgradeChecks), nameof(Walkable)));
        h.Patch(spawn, prefix: new HarmonyMethod(typeof(UpgradeChecks), nameof(Attach)));
        h.Patch(despawn, prefix: new HarmonyMethod(typeof(UpgradeChecks), nameof(Detach)));
        try
        {
            var wall = new TestWall { Position = edge, def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef)) };
            hullDef.SetValue(null, wall.def);
            wall.SpawnSetup(map, false);
            map.edificeGrid.InnerArray[map.cellIndices.CellToIndex(edge)] = wall;
            var seat = (Building)RuntimeHelpers.GetUninitializedObject(seatType);
            seat.def = (ThingDef)RuntimeHelpers.GetUninitializedObject(typeof(ThingDef));
            AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(seat, (sbyte)-1);
            seat.Position = map.Center;
            seat.SpawnSetup(map, false);
            failCab = true;
            try { InteriorUpgrade.MoveCabToWall(map, seat, wall); }
            catch (InvalidOperationException ex) when (ex.Message == "test cab interruption") { }
            check(!failCab && seat.Spawned && seat.Position == map.Center && wall.Spawned &&
                edge.GetThingList(map).Single() == wall && InteriorUpgrade.MountedAt(seat, IntVec3.Invalid),
                "failed cab registration restores the original center fixture and rim wall");
            InteriorUpgrade.MoveCabToWall(map, seat, wall);
            check(!wall.Spawned && seat.Spawned && seat.Map == map && seat.Position == edge + IntVec3.West &&
                seat.Position.GetThingList(map).Single() == seat && InteriorUpgrade.MountedAt(seat, edge) &&
                map.Center.GetThingList(map).Count == 0, "native VIF mount reuses the same Goliath cab on the right wall");
        }
        finally
        {
            hullDef.SetValue(null, before);
            h.Unpatch(walkable, HarmonyPatchType.Prefix, h.Id);
            h.Unpatch(spawn, HarmonyPatchType.Prefix, h.Id);
            h.Unpatch(despawn, HarmonyPatchType.Prefix, h.Id);
        }
    }
}
