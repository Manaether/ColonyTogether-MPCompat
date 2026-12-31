using MPCompat_VehicleInteriorFramework;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

internal static class RetrofitChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(Retrofit.Parked(true, false, false, false, 0), "parked empty Mule");
        check(!Retrofit.Parked(false, false, false, false, 0), "missing pather");
        check(!Retrofit.Parked(true, true, false, false, 0), "drafted");
        check(!Retrofit.Parked(true, false, true, false, 0), "moving");
        check(!Retrofit.Parked(true, false, false, true, 0), "forming caravan");
        check(!Retrofit.Parked(true, false, false, false, 1), "occupied cab");
        check(!Retrofit.Parked(true, false, false, false, -1), "missing seat data");
        check(Bridge.Allowed(true, 3, 3, 3, 3), "matched owner and colony");
        check(!Bridge.Allowed(true, 3, 3, 3, 4), "foreign vehicle");
        check(!Bridge.Allowed(true, 3, 3, 4, 3), "wrong membership");
        check(!Bridge.Allowed(true, 3, 4, 3, 3), "wrong faction");
        check(!Bridge.Allowed(true, 0, 0, 0, -1), "unassigned");
        check(Bridge.Allowed(false, 0, 0, 0, -1), "shared game");
        check(!Bridge.Allowed(false, 0, 0, 0, 1), "stale separate ownership");
        var typeSite = Bridge.Ct("SettlementRecord");
        object Site(int id, bool pending = false, bool retired = false, bool founded = true)
        {
            object site = RuntimeHelpers.GetUninitializedObject(typeSite);
            foreach (var (name, value) in new Dictionary<string,object> {
                ["Id"] = id, ["FactionId"] = 36, ["Pending"] = pending, ["Retired"] = retired, ["Founded"] = founded })
                AccessTools.Field(typeSite, name).SetValue(site, value);
            return site;
        }
        check(Bridge.Resolve(new[] { Site(7) }, 36) == 7, "resolve actual CT settlement record");
        check(Bridge.Resolve(new[] { Site(7), Site(8) }, 36) == 0, "ambiguous faction");
        check(Bridge.Resolve(new[] { Site(7, pending: true) }, 36) == 0, "pending faction");
        check(Bridge.Resolve(new[] { Site(7, retired: true) }, 36) == 0, "retired faction");
        check(Bridge.Resolve(new[] { Site(7, founded: false) }, 36) == 0, "unfounded faction");
        var type = Bridge.Vif("RVwithPD.CompRVwithPD");
        var component = (ThingComp)RuntimeHelpers.GetUninitializedObject(type);
        var mule = (Pawn)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
        AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(mule, new List<ThingComp> { component });
        check(Bridge.Interior(mule) == null, "pre-existing vehicle without a map");
        var map = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        AccessTools.Field(type, "interiorSpaceMap").SetValue(component, map);
        var ownerType = Bridge.Vif("RVwithPD.InteriorSpaceMapComponent");
        var owner = (MapComponent)RuntimeHelpers.GetUninitializedObject(ownerType);
        AccessTools.Field(ownerType, "ownerThing").SetValue(owner, mule);
        map.components = new List<MapComponent> { owner };
        check(Bridge.Interior(mule) == map && Bridge.Vehicle(map) == mule, "round trip real VIF component references");
        check(!Retrofit.Unlinked(mule, Array.Empty<Map>()), "duplicate retrofit refused");
        AccessTools.Field(type, "interiorSpaceMap").SetValue(component, null);
        check(!Retrofit.Unlinked(mule, new[] { map }), "detached map still belongs to vehicle");
        check(Retrofit.Unlinked(mule, Array.Empty<Map>()), "no dangling owner");
    }
}
