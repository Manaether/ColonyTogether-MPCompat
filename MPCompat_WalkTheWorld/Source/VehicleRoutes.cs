using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace MPCompat_WalkTheWorld;

// Vehicle Framework can share a region updater across several vehicle definitions on one map.
// Keep the cooldown on that updater. A new game or a replaced map gets its own state.
internal static class VehicleRoutes
{
    internal sealed class RefreshWindow
    {
        private long next;
        internal bool Cooling(long now) => now < next;
        internal bool Claim(long now)
        {
            if (now < next) return false;
            next = now + 30000;
            return true;
        }
    }

    private static readonly ConditionalWeakTable<object,RefreshWindow> windows = new();
    private static readonly ConditionalWeakTable<object,RefreshWindow> failedMoves = new();
    private static readonly Func<IntVec3,bool> noRoute = _ => false;
    private static readonly Type system = AccessTools.TypeByName("Vehicles.VehiclePathingSystem");

    private static object Read(object obj, string name) =>
        AccessTools.Property(obj.GetType(), name).GetValue(obj);

    private static object Invoke(object obj, string name) =>
        AccessTools.Method(obj.GetType(), name, Type.EmptyTypes).Invoke(obj, null);

    // CoreLib Suspend drains the queue and acknowledges suspension. Never resume somebody
    // else's suspension, or write regions during startup, shutdown or a pending grid capture.
    internal static bool Exclusive(object worker, Func<bool> run)
    {
        if (worker == null) return run();
        string State() => Read(worker,"State").ToString();
        var state = State();
        if (state == "Suspended") return run();
        if (state != "Running") return false;
        try
        {
            Invoke(worker,"Suspend");
            return State() == "Suspended" && run();
        }
        finally
        {
            if (State() == "Suspended") Invoke(worker,"Unsuspend");
        }
    }

    // The failed-order path asks only for a refresh. It must not retry the menu on cooldown.
    internal static bool Prepare(Pawn vehicle, Map map, bool arrival, out Func<IntVec3,bool> connected,
        Action<string> skipped = null)
    {
        connected = null;
        bool Skip(string reason) { skipped?.Invoke(reason); return false; }
        if (map == null || map.Disposed || !UnityData.IsInMainThread) return Skip("map unavailable");
        var mapping = map.components.FirstOrDefault(c => system.IsInstanceOfType(c));
        if (mapping == null) return Skip("no pathing component");
        if (Read(mapping,"PathGridDebouncer") != null) return Skip("grid capture");
        object Data(object def) => AccessTools.Property(system, "Item").GetValue(mapping, new[] { def });
        var data = Data(vehicle.def);
        var updater = Read(data,"VehicleRegionAndRoomUpdater");
        var window = (arrival ? windows : failedMoves).GetOrCreateValue(updater);
        long now = Environment.TickCount64;
        if (!arrival && window.Cooling(now)) return Skip("refresh cooldown");
        Func<IntVec3,bool> result = null;
        var worker = AccessTools.Field(system,"dedicatedThread").GetValue(mapping);
        bool entered = false;
        bool success = Exclusive(worker, () =>
        {
            entered = true;
            if (Read(updater,"UpdatingRegion") is true) return Skip("region update in progress");
            if (Read(mapping,"PathGridDebouncer") != null) return Skip("grid capture");
            bool enabled = Read(updater,"Enabled") is true;
            if (!arrival && !window.Claim(now)) return Skip("refresh cooldown");
            VehicleTravel.Initialize(vehicle.def,map);
            // The updater and reachability table are aliases of the current grid owner's
            // data. VF's urgent initializer skips enabled grids, including stale ones.
            var owner = (ThingDef)Read(updater,"CreatedFor");
            if (owner != vehicle.def) VehicleTravel.Initialize(owner,map);
            if (Read(updater,"Enabled") is not true) return Skip("regions disabled after initialization");
            if (Read(updater,"UpdatingRegion") is true) return Skip("region update after initialization");
            var reachability = Read(data,"VehicleReachability");
            void RefreshCosts()
            {
                // The region owner and this vehicle can use separate cost grids.
                const string recalculate = "RecalculateAllPerceivedPathCosts";
                if (owner != vehicle.def) Invoke(Read(Data(owner),"VehiclePathGrid"),recalculate);
                Invoke(Read(data,"VehiclePathGrid"),recalculate);
            }
            bool canRebuild = !arrival || window.Claim(now);
            // After a return a cached grid may still have a live Home room but
            // stale travel costs between that room and the edge. Rebuilding
            // regions alone just reproduces that disconnect.
            bool refreshed = canRebuild && (enabled || !arrival);
            if (canRebuild)
            {
                if (refreshed) RefreshCosts();
                Invoke(reachability,"ClearCache");
                if (refreshed) Invoke(updater,"RebuildAllVehicleRegions");
            }
            else Invoke(updater,"TryRebuildVehicleRegions");
            if (!arrival) return true;
            var manager = Read(data,"VehicleRegionGridManager");
            var item = AccessTools.Property(manager.GetType(),"Item");
            var normal = Enum.Parse(item.GetIndexParameters()[0].ParameterType,"Normal");
            var home = map.areaManager?.Home;
            Func<IntVec3,bool> Snapshot()
            {
                var grid = item.GetValue(manager, new[]{normal});
                var cells = (object[])Read(grid,"DirectGrid");
                return Connected(map.Size,cells, region =>
                    AccessTools.Field(region.GetType(),"valid").GetValue(region) is true ? Read(region,"Room") : null,
                    home == null ? null : c => home[c]);
            }
            result = Snapshot();
            // A just-generated or stale grid may have no live inland room. Refresh
            // once within the existing suspension and cooldown, before any exit.
            if (result == noRoute && canRebuild && !refreshed)
            {
                RefreshCosts();
                Invoke(reachability,"ClearCache");
                Invoke(updater,"RebuildAllVehicleRegions");
                result = Snapshot();
            }
            return result != noRoute;
        });
        if (!entered) return Skip("worker " + Read(worker,"State"));
        connected = success ? result : null;
        return success;
    }

    // Count cells still pointing at a live room. Prefer rooms reaching the Home area
    // inland. Without a drivable Home area, use the largest connected interior.
    internal static Func<IntVec3,bool> Connected(IntVec3 size, object[] cells, Func<object,object> roomOf,
        Func<IntVec3,bool> home = null)
    {
        if (cells == null || cells.Length != size.x * size.z || size.x <= 0 || size.z <= 0) return noRoute;
        var regions = new Dictionary<object,object>(ReferenceEqualityComparer.Instance);
        var counts = new Dictionary<object,int>(ReferenceEqualityComparer.Instance);
        var homeRooms = new HashSet<object>(ReferenceEqualityComparer.Instance);
        object largest = null;
        int best = 0, inset = Math.Min(10, Math.Min(size.x,size.z)/4);
        for (int i=0; i<cells.Length; i++)
        {
            var region = cells[i];
            if (region == null) continue;
            if (!regions.TryGetValue(region,out var room)) regions.Add(region,room=roomOf(region));
            int x = i%size.x, z = i/size.x;
            if (room == null || x<inset || z<inset || x>=size.x-inset || z>=size.z-inset) continue;
            if (home != null && !homeRooms.Contains(room) && home(new IntVec3(x,0,z))) homeRooms.Add(room);
            counts.TryGetValue(room,out int count);
            counts[room] = ++count;
            if (count > best) { best = count; largest = room; }
        }
        // Never consult pooled VF regions again after releasing the worker.
        if (largest == null) return noRoute;
        var allowed = new bool[cells.Length];
        for (int i=0;i<cells.Length;i++)
            allowed[i] = cells[i] != null && (homeRooms.Count == 0 ?
                ReferenceEquals(regions[cells[i]],largest) : homeRooms.Contains(regions[cells[i]]));
        return c => (uint)c.x<(uint)size.x && (uint)c.z<(uint)size.z && allowed[c.z*size.x+c.x];
    }
}
