using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ColonyCleanup;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

internal static class CommandChecks
{
    private static bool allowed, root = true;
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
    private static bool Ongoing(ref bool __result) { __result = false; return false; }
    private static bool Destroy(WorldObject __instance)
    {
        if (!objects.Remove(__instance)) throw new Exception("object removed twice");
        AccessTools.Field(typeof(WorldObject), "destroyed").SetValue(__instance, true);
        removed++;
        return false;
    }
    private static bool Send(string __0, int __1, object[] __2)
    {
        if (__0 != "applied|probe" || __1 != 1) throw new Exception("wrong request");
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
        Stub(AccessTools.Method(api, "RegisterAction", new[] { typeof(Type), typeof(string), typeof(int), typeof(ActionPolicy) }), nameof(Accept));
        Stub(AccessTools.Method(api, "RequestAction"), nameof(Send));
        Property(api, "CurrentPlayer", nameof(Sender));
        Property(typeof(PlanetTile), "Layer", nameof(Layer));
        Property(typeof(PlanetLayer), "IsRootSurface", nameof(IsRoot));
        Property(typeof(Find), "WorldObjects", nameof(Objects));
        Property(typeof(Find), "Maps", nameof(Maps));
        Property(typeof(Find), "QuestManager", nameof(Manager));
        Property(typeof(QuestManager), "QuestsListForReading", nameof(Quests));
        Property(typeof(Quest), "Historical", nameof(Ongoing));
        Property(typeof(WorldObject), "Spawned", nameof(Spawned));
        Stub(AccessTools.Method(typeof(WorldObject), "Destroy"), nameof(Destroy));
        Stub(AccessTools.Method(typeof(AdminAccess), "Authorized"), nameof(Permit));
        Stub(AccessTools.Method(typeof(AdminAccess), "ShowButton"), nameof(Visible));
        Property(core.GetType("ColonyTogether.OwnershipContext", true), "Data", nameof(Rules));
        data = Activator.CreateInstance(core.GetType("ColonyTogether.SettlementData", true));
        AccessTools.Field(typeof(WorldObjectsHolder), "worldObjects").SetValue(holder, objects);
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
    }
}
