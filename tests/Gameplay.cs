using System.Reflection;
using Verse;
using RimWorld;
using RimWorld.Planet;
using HarmonyLib;

internal static partial class Behavior
{
    public static void Gameplay()
    {
        var ws = Environment.GetEnvironmentVariable("RW_WS");
        Assembly Up(string id, string name) => Assembly.LoadFrom(Path.Combine(ws, id, "1.7/Assemblies", name + ".dll"));
        var wh = Mod("WH40k", "AircraftMissionSync");
        var pod = Mod("WH40k", "AssaultPodAndAircraftSync");
        var mim = Up("3092884094", "MIM40kFactions1.6");
        var dms = Up("3819799478", "DMS");
        var api = Up("3352894993", "0MultiplayerAPI");
        var ex = Up("3352894993", "Exosuit");
        var fort = Up("3498575851", "Fortified");
        var outposts = Up("2023507013", "Outposts");
        var mode = mim.GetType("MIM40kFactions.VehiclePawn.VehicleSortieMode", true);
        var install = AccessTools.Method(wh, "Install");
        var harmony = new Harmony("isolated-mission-signature");
        install.Invoke(null, new object[] { harmony });
        foreach (var key in new[] { "flightDef", "startSortie", "startRam", "beginSortie", "beginRam", "aircraftOf", "sortieOf", "ramOf", "sortieBlock", "ramBlock", "inFlightBlock", "lineBlock", "impactBlock" }) Check(AccessTools.Field(wh, key).GetValue(null) != null, key);
        foreach (var (type, method, prefix) in new[] { ("AircraftSortieUtility", "TryStartSortie", "SortiePrefix"), ("AircraftRamUtility", "TryStartRam", "RamPrefix"), ("AircraftSortieCommands", "OrderFlight", "FlightSortiePrefix"), ("AircraftRamCommands", "OrderFlight", "FlightRamPrefix") })
        {
            var target = AccessTools.Method(mim.GetType("MIM40kFactions.VehiclePawn." + type, true), method);
            harmony.Patch(target, prefix: new HarmonyMethod(wh, prefix));
            Check(Harmony.GetPatchInfo(target).Owners.Contains(harmony.Id), "patch " + type + "." + method);
        }
        Check(AccessTools.Method(wh, "GroundAttack").GetParameters().Length == 5 && AccessTools.Method(wh, "ChangeFlight").GetParameters().Length == 5, "mission contracts");
        var gamePlay = Mod("DeadManSwitch", "DmsGameplaySync");
        AccessTools.Method(gamePlay, "InstallOccultechRenounceSync").Invoke(null, new object[] { harmony });
        foreach (var key in new[] { "renounceAllMethod", "heldProjectsMethod", "fleet", "sanctionComponent", "permanentHostile", "harboredDeviant", "diaOptionTextField" }) Check(AccessTools.Field(gamePlay, key).GetValue(null) != null, key);
        foreach (var type in new[] { dms.GetType("DMS.RoyalTitlePermitWorker_RewardLifter", true), dms.GetType("DMS.RoyalTitlePermitWorker_RewardShuttle", true), fort.GetType("Fortified.RoyalTitlePermitWorker_CallShuttle_Custom", true) }) Check(AccessTools.Method(type, "ValidateTarget", new[] { typeof(LocalTargetInfo), typeof(bool) }).DeclaringType == type, "native validator " + type);
        var b = Mod("DeadManSwitch", "SyncMethodBridge");
        int supported = 0, skipped = 0;
        foreach (var asm in new[] { ex, fort })
        {
            var types = (Type[])AccessTools.Method(b, "GetLoadableTypes").Invoke(null, new object[] { asm });
            foreach (var t in types.Where(t => t != null && !t.ContainsGenericParameters))
            {
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (!(bool)AccessTools.Method(b, "HasRwmtSyncAttribute").Invoke(null, new object[] { m })) continue;
                    if ((bool)AccessTools.Method(b, "CanBridgeMethod").Invoke(null, new object[] { m })) { supported++; continue; }
                    skipped++;
                }
            }
        }

        var camp = Mod("VanillaOutposts", "CreateCampSync");
        var ctor = AccessTools.Constructor(outposts.GetType("Outposts.Dialog_CreateCamp", true), new[] { typeof(Caravan) });
        harmony.Patch(ctor, postfix: new HarmonyMethod(camp, "DialogCreated_Postfix"));
        Check(Harmony.GetPatchInfo(ctor).Owners.Contains(harmony.Id), "outposts dialog constructor patch");
        Check(AccessTools.Field(outposts.GetType("Outposts.OutpostExtension", true), "CostToMake").FieldType == typeof(List<ThingDefCountClass>), "cost list type");
        Check(AccessTools.Method(camp, "CreateOutpostAction").GetParameters().Length == 4, "outpost action");
        var meta = pod.GetNestedType("PendingMeta", BindingFlags.NonPublic);
        var consume = AccessTools.Method(meta, "TryConsume");
        var field = AccessTools.Field(meta, "Ticket");
        object NewDrop(string ticket)
        {
            object drop = Dummy(meta);
            field.SetValue(drop, ticket);
            return drop;
        }
        bool Consume(object entry, string key, float now, bool auto = true) => (bool)consume.Invoke(entry, new object[] { key, now, auto });
        var first = NewDrop("first"); var second = NewDrop("second");
        Check(!Consume(first, "first", 90f), "WH fallback expiry");
        Check(!Consume(second, "first", 1f), "WH stale reply cannot target next drop");
        Check(Consume(second, "second", 2f) && !Consume(second, "second", 3f), "WH ticket single-use");
        Check(Consume(first, "first", 100f, false), "WH no expiry when host targets locally");
        Check(supported == 67 && skipped == 12, "RWMT bridge classification");


    }
}
