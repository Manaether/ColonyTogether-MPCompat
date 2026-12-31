using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ColonyCleanup;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

internal static class CommandChecks
{
    private static bool allowed, root = true, loading, pending;
    private static bool Registered(string __1, ref string __result) { __result = "applied|" + __1; return false; }
    private static bool Loading(ref bool __result) { __result = loading; return false; }
    private static bool Pending(ref bool __result) { __result = pending; return false; }
    private static int removed, requests;
    private static object[] payload;
    private static object data;
    private static readonly List<WorldObject> objects = new();
    private static readonly List<Quest> quests = new();
    private static readonly List<Map> maps = new();
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static readonly WorldObjectsHolder holder = Empty<WorldObjectsHolder>();
    private static readonly PlanetLayer surface = Empty<SurfaceLayer>();
    private static readonly QuestManager manager = Empty<QuestManager>();
    private static bool Accept(ref string __result) { __result = "applied|probe"; return false; }
    private static bool Sender(ref int __result) { __result = 7; return false; }
    private static bool Permit(int __0, ref bool __result) { __result = allowed && __0 == 7; return false; }
    private static bool Visible(ref bool __result) { __result = allowed; return false; }
    private static bool Rules(ref object __result) { __result = data; return false; }
    private static bool Layer(ref PlanetLayer __result) { __result = surface; return false; }
    private static bool IsRoot(ref bool __result) { __result = root; return false; }
    private static bool Objects(ref WorldObjectsHolder __result) { __result = holder; return false; }
    private static bool Spawned(WorldObject __instance, ref bool __result) { __result = objects.Contains(__instance); return false; }
    private static bool Maps(ref List<Map> __result) { __result = maps; return false; }
    private static bool Manager(ref QuestManager __result) { __result = manager; return false; }
    private static bool Quests(ref List<Quest> __result) { __result = quests; return false; }
    private static bool Historical(Quest __instance, ref bool __result)
    {
        __result = (bool)AccessTools.Field(typeof(Quest), "ended").GetValue(__instance);
        return false;
    }
    private static bool HasMap(MapParent __instance, ref bool __result)
    {
        __result = maps.Any(map => map.Parent == __instance);
        return false;
    }
    private static int detached;
    private static bool Detach(WorldObject __0)
    {
        if (__0 is not Settlement || !objects.Remove(__0)) throw new Exception("unexpected detachment");
        detached++;
        return false;
    }
    private static bool Destroy(WorldObject __instance)
    {
        if (!objects.Remove(__instance)) throw new Exception("object removed twice");
        AccessTools.Field(typeof(WorldObject), "destroyed").SetValue(__instance, true);
        removed++;
        return false;
    }
    private static bool Send(string __0, int __1, object[] __2)
    {
        string expected = requests switch { 0 => "Remove", 1 => "RemoveRetired", _ => "RemoveCamp" };
        if (__0 != "applied|" + expected || __1 != 1) throw new Exception("wrong request");
        requests++; payload = __2;
        return false;
    }
    private sealed class Target : QuestPart
    {
        internal WorldObject Marker;
        public override IEnumerable<GlobalTargetInfo> QuestLookTargets { get { yield return Marker; } }
    }

    internal static void Run(Assembly core, Action<bool, string> check)
    {
        var h = new Harmony("isolated.colonycleanup.commands");
        void Stub(MethodBase method, string handler) => h.Patch(method, prefix: new HarmonyMethod(typeof(CommandChecks), handler));
        void Property(Type type, string name, string handler) => Stub(AccessTools.PropertyGetter(type, name), handler);
        var api = typeof(Multiplayer);
        Stub(AccessTools.Method(api, "RegisterLocalMethod", new[] { typeof(Type), typeof(string) }), nameof(Accept));
        Stub(AccessTools.Method(api, "RegisterWindowRule"), nameof(Accept));
        Stub(AccessTools.Method(api, "RegisterAction", new[] { typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy) }), nameof(Registered));
        Stub(AccessTools.Method(api, "RequestAction"), nameof(Send));
        Property(api, "CurrentPlayer", nameof(Sender));
        Property(typeof(PlanetTile), "Layer", nameof(Layer));
        Property(typeof(PlanetLayer), "IsRootSurface", nameof(IsRoot));
        Property(typeof(Find), "WorldObjects", nameof(Objects));
        Property(typeof(Find), "Maps", nameof(Maps));
        Property(typeof(Find), "QuestManager", nameof(Manager));
        Property(typeof(QuestManager), "QuestsListForReading", nameof(Quests));
        Property(typeof(Quest), "Historical", nameof(Historical));
        Property(typeof(WorldObject), "Spawned", nameof(Spawned));
        Stub(AccessTools.Method(typeof(WorldObject), "Destroy"), nameof(Destroy));
        Stub(AccessTools.Method(typeof(WorldObjectsHolder), "Remove", new[] { typeof(WorldObject) }), nameof(Detach));
        Property(typeof(MapParent), "HasMap", nameof(HasMap));
        Property(core.GetType("ColonyTogether.OwnershipContext", true), "Rules", nameof(Rules));
        Stub(AccessTools.Method(typeof(AdminAccess), "Authorized"), nameof(Permit));
        Stub(AccessTools.Method(typeof(AdminAccess), "ShowButton"), nameof(Visible));
        Stub(AccessTools.Method(typeof(AdminAccess), "CanClearCamp"), nameof(Permit));
        Stub(AccessTools.Method(typeof(AdminAccess), "ShowCamp"), nameof(Visible));
        Property(core.GetType("ColonyTogether.OwnershipContext", true), "Data", nameof(Rules));
        data = Activator.CreateInstance(core.GetType("ColonyTogether.SettlementData", true));
        AccessTools.Field(typeof(WorldObjectsHolder), "worldObjects").SetValue(holder, objects);
        var loads = core.GetType("ColonyTogether.MmoMapLoads", true);
        Stub(AccessTools.Method(loads, "Loading", new[] { typeof(int) }), nameof(Loading));
        Stub(AccessTools.Method(loads, "OwnsPendingParent"), nameof(Pending));
        MarkerCommand.Install(h, core);
        check(Harmony.GetPatchInfo(AccessTools.Method(typeof(WorldObject), "GetGizmos")).Owners.Contains(h.Id),
            "abandoned settlement inherits patched world gizmos");
        var marker = Empty<AbandonedSettlement>();
        marker.ID = 100;
        marker.creationGameTicks = 400;
        WorldObjectDefOf.AbandonedSettlement = marker.def = new WorldObjectDef { defName = "AbandonedSettlement" };
        var faction = Empty<Faction>();
        faction.def = new FactionDef { isPlayer = true };
        faction.loadID = 23;
        void Set(string field, object value) => AccessTools.Field(typeof(WorldObject), field).SetValue(marker, value);
        Set("tile", new PlanetTile(1200)); Set("factionInt", faction); Set("comps", new List<WorldObjectComp>());
        objects.Add(marker);
        var keep = Empty<Settlement>();
        keep.ID = 1;
        AccessTools.Field(typeof(WorldObject), "tile").SetValue(keep, new PlanetTile(1));
        objects.Add(keep);
        int Remove() => MarkerCommand.Remove(100, 1200, 23, 400);
        check(Remove() == 0 && removed == 0, "host rejects unauthorized sender");
        allowed = true;
        root = false;
        check(Remove() == 2 && removed == 0, "non-surface tile rejected");
        root = true;
        marker.AllComps.Add(null);
        check(Remove() == 2 && removed == 0, "unexpected components block cleanup");
        marker.AllComps.Clear();
        var map = Empty<Map>();
        var parent = Empty<Settlement>();
        AccessTools.Field(typeof(WorldObject), "tile").SetValue(parent, marker.Tile);
        AccessTools.Field(typeof(Map), "info").SetValue(map, Empty<MapInfo>());
        map.info.parent = parent;
        maps.Add(map);
        check(Remove() == 2 && removed == 0, "loaded map blocks removal");
        maps.Clear();
        var quest = Empty<Quest>();
        AccessTools.Field(typeof(Quest), "parts").SetValue(quest, new List<QuestPart> { new Target { Marker = marker } });
        quests.Add(quest);
        check(Remove() == 2 && removed == 0, "active quest target without quest tags protected");
        quests.Clear();
        quests.Add(null);
        check(Remove() == 2 && removed == 0, "unreadable quest data fails closed");
        quests.Clear();
        ProbeSession.Active = false;
        check(Remove() == 0 && removed == 0, "inactive session cannot remove markers");
        ProbeSession.Active = true;
        var command = Activator.CreateInstance(typeof(MarkerCommand), AccessTools.all, null, new object[] { marker }, null);
        void Submit() => AccessTools.Method(typeof(MarkerCommand), "Submit").Invoke(command, null);
        allowed = false; Submit();
        check(requests == 0, "revocation at confirmation prevents request");
        allowed = true; Submit(); Submit();
        check(requests == 1 && payload is [100, 1200, 23, 400] && removed == 0, "one request, no client mutation or supplied player ID");
        allowed = false;
        check(Remove() == 0 && removed == 0, "revocation before host execution prevents removal");
        allowed = true;
        check(Remove() == 1 && removed == 1 && objects.SequenceEqual(new[] { keep }), "only the confirmed marker is destroyed");
        check(Remove() == 2 && removed == 1, "replayed host removal rejected");
        RetiredChecks(core, faction, check);
        CampChecks(faction, check);
    }

    private static void CampChecks(Faction owner, Action<bool, string> check)
    {
        var camp = Empty<WorldObject>();
        camp.ID = 300;
        camp.creationGameTicks = 600;
        WorldObjectDefOf.AbandonedCamp = camp.def = new WorldObjectDef { defName = "AbandonedCamp" };
        void Set(string name, object value) => AccessTools.Field(typeof(WorldObject), name).SetValue(camp, value);
        Set("tile", new PlanetTile(801));
        Set("factionInt", owner);
        var timer = new TimeoutComp { parent = camp };
        Set("comps", new List<WorldObjectComp> { timer });
        AccessTools.Field(typeof(TimeoutComp), "timeoutEndTick").SetValue(timer, 99000);
        objects.Add(camp);
        quests.Clear();
        bool Offered()
        {
            var original = Array.Empty<Gizmo>();
            var args = new object[] { camp, original };
            AccessTools.Method(typeof(MarkerCommand), "Append").Invoke(null, args);
            return !ReferenceEquals(args[1], original);
        }
        check(Offered(), "timed vanilla camp marker offers cleanup");
        var command = Activator.CreateInstance(typeof(MarkerCommand), AccessTools.all, null, new object[] { camp }, null);
        AccessTools.Method(typeof(MarkerCommand), "Submit").Invoke(command, null);
        check(requests == 3 && payload is [300, 801, 23, 600] && !camp.Destroyed, "camp submits its own host action");
        int Clear() => MarkerCommand.RemoveCamp(300, 801, 23, 600);
        allowed = false;
        check(!Offered() && Clear() == 0 && !camp.Destroyed, "permission lost after camp click");
        allowed = true;
        void Denied(string label) => check(Clear() == 2 && !camp.Destroyed && objects.Contains(camp), label);
        check(MarkerCommand.Remove(300, 801, 23, 600) == 2, "abandoned settlement action refuses camps");
        check(MarkerCommand.RemoveCamp(300, 801, 23, 599) == 2, "stale camp confirmation");
        check(MarkerCommand.RemoveCamp(300, 801, 24, 600) == 2, "claimed faction must match the actual marker");
        var quest = Empty<Quest>();
        AccessTools.Field(typeof(Quest), "parts").SetValue(quest, new List<QuestPart> { new Target { Marker = camp } });
        quests.Add(quest); Denied("active quest indirectly targeting camp"); quests.Clear();
        var map = Empty<Map>();
        var parent = Empty<Camp>();
        AccessTools.Field(typeof(WorldObject), "tile").SetValue(parent, camp.Tile);
        AccessTools.Field(typeof(Map), "info").SetValue(map, Empty<MapInfo>());
        map.info.parent = parent;
        maps.Add(map); Denied("loaded camp map"); maps.Clear();
        camp.def = new WorldObjectDef { defName = "Camp" };
        check(!Offered(), "no action on active camps");
        Denied("active camp protected");
        camp.def = new WorldObjectDef { defName = "AbandonedLandmark" };
        Denied("landmark protected");
        camp.def = WorldObjectDefOf.AbandonedCamp;
        owner.def.isPlayer = false; Denied("NPC camp protected"); owner.def.isPlayer = true;
        timer.StopTimeout(); Denied("untimed marker protected");
        AccessTools.Field(typeof(TimeoutComp), "timeoutEndTick").SetValue(timer, 99000);
        camp.AllComps.Add(null); Denied("modded components protected"); camp.AllComps.RemoveAt(1);
        camp.questTags = new() { "Quest5.map" }; Denied("quest camp protected"); camp.questTags.Clear();
        loading = true; Denied("camp map load in progress"); loading = false;
        pending = true; Denied("camp pending map parent"); pending = false;
        var caravan = Empty<Caravan>();
        AccessTools.Field(typeof(WorldObject), "tile").SetValue(caravan, camp.Tile);
        objects.Add(caravan); Denied("caravan arrived after confirmation"); objects.Remove(caravan);
        check(Clear() == 1 && removed == 2 && !objects.Contains(camp), "exact camp removed once");
        check(Clear() == 2 && removed == 2, "expired or replayed camp action rejected");
    }

    private static void RetiredChecks(Assembly core, Faction owner, Action<bool, string> check)
    {
        var site = Empty<Settlement>();
        site.ID = 205;
        site.Name = "Old colony";
        site.namedByPlayer = true;
        site.previouslyGeneratedInhabitants = new();
        site.trader = new Settlement_TraderTracker(site);
        WorldObjectDefOf.Settlement = site.def = new WorldObjectDef { defName = "Settlement", worldObjectClass = typeof(Settlement) };
        void Set(WorldObject obj, string name, object value) => AccessTools.Field(typeof(WorldObject), name).SetValue(obj, value);
        Set(site, "tile", new PlanetTile(980));
        Set(site, "factionInt", owner);
        Set(site, "comps", new List<WorldObjectComp> { Empty<AbandonComp>(), Empty<FormCaravanComp>(),
            Empty<TimedDetectionRaids>(), Empty<EnterCooldownComp>(), Empty<TradeRequestComp>() });
        objects.Add(site);
        var type = core.GetType("ColonyTogether.SettlementRecord", true);
        var sites = (System.Collections.IList)AccessTools.Field(data.GetType(), "Sites").GetValue(data);
        object Record(int id, bool retired)
        {
            var entry = Activator.CreateInstance(type);
            foreach (var (field, value) in new (string, object)[] { ("Id", id), ("MapId", -1), ("FactionId", owner.loadID),
                ("Name", site.Name), ("Founded", true), ("Retired", retired), ("Tile", -1) })
                AccessTools.Field(type, field).SetValue(entry, value);
            sites.Add(entry);
            return entry;
        }

        int Clear() => MarkerCommand.RemoveRetired(205, 980, owner.loadID, 0);
        bool Offered()
        {
            var original = Array.Empty<Gizmo>();
            var args = new object[] { site, original };
            AccessTools.Method(typeof(MarkerCommand), "Append").Invoke(null, args);
            return !ReferenceEquals(args[1], original);
        }
        void Denied(string label) => check(Clear() == 2 && detached == 0 && removed == 1 && objects.Contains(site), label);
        check(MarkerCommand.Remove(205, 980, owner.loadID, 0) == 2, "abandoned action cannot remove a settlement");
        Denied("unknown player faction blocked");
        var record = Record(7, false);
        void Change(string field, object value) => AccessTools.Field(type, field).SetValue(record, value);
        Denied("disconnected active colony blocked");
        check(!Offered(), "no cleanup button on an active settlement");
        Change("Retired", true);
        check(Offered(), "admin sees retired settlement command using guest-visible registry");
        allowed = false; check(!Offered(), "ordinary player has no retired command"); allowed = true;
        var cmd = Activator.CreateInstance(typeof(MarkerCommand), AccessTools.all, null, new object[] { site }, null);
        var submit = AccessTools.Method(typeof(MarkerCommand), "Submit");
        submit.Invoke(cmd, null); submit.Invoke(cmd, null);
        check(requests == 2 && payload is [205, 980, 23, 0] && detached == 0, "one retired request and no client mutation");
        Change("Retired", false); Denied("revived colony protected after confirmation"); Change("Retired", true);
        Change("Tile", 984); Denied("stale site location"); Change("Tile", -1);
        Change("Layer", 3); Denied("different recorded planet layer"); Change("Layer", -1);
        loading = true; Denied("CT map load in progress"); loading = false;
        pending = true; Denied("CT pending map parent protected"); pending = false;
        var ambiguous = Record(8, true);
        Denied("two retired colonies sharing the same faction are ambiguous");
        sites.Remove(ambiguous);
        var active = Record(8, false);
        Denied("another active colony of same faction blocks cleanup");
        AccessTools.Field(type, "FactionId").SetValue(active, owner.loadID + 10);
        AccessTools.Field(type, "Tile").SetValue(active, 980);
        Denied("different colony reserves same tile");
        sites.Remove(active);
        Change("Pending", true); Denied("pending settlement blocked"); Change("Pending", false);
        Change("MapId", 42); Denied("map still registered"); Change("MapId", -1);
        Change("FactionId", 999); Denied("wrong retired faction"); Change("FactionId", owner.loadID);
        Change("Name", "Other"); Denied("other settlement of retired faction"); Change("Name", site.Name);
        owner.def.isPlayer = false; Denied("NPC settlement blocked"); owner.def.isPlayer = true;
        var sibling = Empty<Settlement>();
        sibling.ID = 300;
        Set(sibling, "tile", new PlanetTile(999));
        Set(sibling, "factionInt", owner);
        objects.Add(sibling); Denied("another settlement of the same faction is protected"); objects.Remove(sibling);
        root = false; Denied("non-surface settlement blocked"); root = true;
        var pawns = (List<Pawn>)AccessTools.Field(typeof(Settlement_TraderTracker), "tmpSavedPawns").GetValue(site.trader);
        pawns.Add(Empty<Pawn>()); Denied("trader pawn protected"); pawns.Clear();
        site.creationGameTicks = 1; Denied("stale confirmation blocked"); site.creationGameTicks = 0;
        var caravan = Empty<Caravan>(); Set(caravan, "tile", site.Tile); objects.Add(caravan);
        Denied("occupied tile blocked"); objects.Remove(caravan);
        var map = Empty<Map>();
        AccessTools.Field(typeof(Map), "info").SetValue(map, Empty<MapInfo>());
        map.info.parent = site; maps.Add(map); Denied("loaded settlement blocked"); maps.Clear();
        site.AllComps.Add(null); Denied("unrecognized components blocked"); site.AllComps.RemoveAt(site.AllComps.Count - 1);
        site.previouslyGeneratedInhabitants.Add(Empty<Pawn>()); Denied("residents protected"); site.previouslyGeneratedInhabitants.Clear();
        var quest = Empty<Quest>();
        quest.id = 19;
        AccessTools.Field(typeof(Quest), "parts").SetValue(quest, new List<QuestPart> { new Target { Marker = site } });
        quests.Add(quest);
        Denied("live quest targets protected");
        AccessTools.Field(typeof(Quest), "parts").SetValue(quest, new List<QuestPart>());
        site.questTags = new() { "Quest19.map" };
        Denied("active map tag protected");
        AccessTools.Field(typeof(Quest), "ended").SetValue(quest, true);
        Denied("quest awaiting cleanup blocked");
        AccessTools.Field(typeof(Quest), "cleanedUp").SetValue(quest, true);
        site.questTags.Add("Quest20.map"); Denied("unresolved quest blocked");
        site.questTags[1] = "Quest19.site"; Denied("non-map signal blocked");
        site.questTags.RemoveAt(1);
        var sw = Path.Combine(Environment.GetEnvironmentVariable("RW_WS"), "2676828755/1.6/Assemblies/SimpleWarrants.dll");
        if (File.Exists(sw))
        {
            var comp = Assembly.LoadFrom(sw).GetType("SimpleWarrants.WarrantRequestComp", true);
            check(comp.GetProperty("ActiveRequest")?.PropertyType == typeof(bool) &&
                comp.IsSubclassOf(typeof(WorldObjectComp)), "installed Simple Warrants component contract");
        }
        // Unity initializes the 1.6 component's texture at startup. Model its public property
        // without invoking that static constructor in an offline process.
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SimpleWarrants"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("probe");
        var builder = module.DefineType("SimpleWarrants.WarrantRequestComp", TypeAttributes.Public, typeof(WorldObjectComp));
        var activeField = builder.DefineField("active", typeof(bool), FieldAttributes.Public);
        var getter = builder.DefineMethod("get_ActiveRequest", MethodAttributes.Public | MethodAttributes.SpecialName,
            typeof(bool), Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, activeField);
        il.Emit(OpCodes.Ret);
        builder.DefineProperty("ActiveRequest", PropertyAttributes.None, typeof(bool), null).SetGetMethod(getter);
        var warrantType = builder.CreateType();
        var request = (WorldObjectComp)RuntimeHelpers.GetUninitializedObject(warrantType);
        site.AllComps.Add(request);
        warrantType.GetField("active").SetValue(request, true);
        Denied("active Simple Warrants request protected");
        warrantType.GetField("active").SetValue(request, false);
        allowed = false; check(Clear() == 0 && detached == 0, "admin rights rechecked for settlements");
        allowed = true;
        check(Clear() == 1 && detached == 1 && !site.Destroyed && !objects.Contains(site) && objects.Count == 1 &&
            removed == 1 && sites.Contains(record), "retired settlement with completed map tag detached without destroying faction");
        check(Clear() == 2 && detached == 1, "retired cleanup replay refused");
    }
}
