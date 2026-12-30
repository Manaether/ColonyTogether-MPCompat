using System.Reflection;
using Verse;
using RimWorld;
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
        var mode = mim.GetType("MIM40kFactions.VehiclePawn.VehicleSortieMode", true);
        var install = AccessTools.Method(wh, "Install");
        var harmony = new Harmony("isolated-mission-signature");
        var paintSync = Mod("DeadManSwitch", "FortifiedAndExosuitSync");
        var paintType = fort.GetType("Fortified.CompPaintable", true);
        foreach (string kind in new[] { "Mech", "Building" })
        {
            var scanner = fort.GetType("Fortified.WorkGiver_Paint" + kind, true);
            var closure = scanner.GetNestedType("<>c", BindingFlags.NonPublic);
            var filter = AccessTools.GetDeclaredMethods(closure).Single(m =>
                m.Name.StartsWith("<PotentialWorkThingsGlobal>b__") && m.ReturnType == typeof(bool)
                && m.GetParameters() is [{ ParameterType: var t }] && t == typeof(Thing));
            var receiver = Dummy(closure);
            ThingWithComps Candidate(bool? player, bool? request)
            {
                var thing = (ThingWithComps)Dummy(kind == "Mech" ? typeof(Pawn) : typeof(Building));
                thing.def = (ThingDef)Dummy(typeof(ThingDef));
                if (player.HasValue)
                {
                    var faction = (Faction)Dummy(typeof(Faction));
                    faction.def = (FactionDef)Dummy(typeof(FactionDef));
                    faction.def.isPlayer = player.Value;
                    AccessTools.Field(typeof(Thing), "factionInt").SetValue(thing, faction);
                }
                if (request.HasValue)
                {
                    var paint = (ThingComp)Dummy(paintType);
                    AccessTools.Field(paintType, "activePaintRequest").SetValue(paint, request.Value);
                    AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(thing, new List<ThingComp> { paint });
                }
                return thing;
            }

            var unowned = Candidate(null, true);
            Check((bool)AccessTools.Method(paintSync, "InstallPaintFilter").Invoke(null, [harmony, kind]),
                kind + " Fortified paint filter installed");
            var accepts = filter.CreateDelegate<Func<Thing, bool>>(receiver);
            var valid = Candidate(true, true);
            Check(!accepts(null) && !accepts(unowned), kind + " skips missing paint targets and factions");
            Check(!accepts(Candidate(false, true)) && !accepts(Candidate(true, null))
                && !accepts(Candidate(true, false)), kind + " keeps native paint restrictions");
            Check(new Thing[] { unowned, valid }.Where(accepts).Contains(valid),
                kind + " right-click scan reaches later active player paint request");
        }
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
        // The December Exosuit/Fortified pair exposes one extra bridgeable sync method.
        var current = ex.ManifestModule.ModuleVersionId == new Guid("b107cfe2-cbaa-4fcc-99f0-49759f186149") &&
            fort.ManifestModule.ModuleVersionId == new Guid("15d1f3fe-1c2f-4bea-a4fd-ff61fc5a32b3");
        Check(supported == (current ? 68 : 67) && skipped == 12,
            $"RWMT bridge classification ({supported} supported, {skipped} skipped)");


    }
}
