using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

// Real CT serializers, receivers and Mana renderer collections with synthetic
// effects. No Steam connection, loaded save, graphics context or texture IO.
internal static class VisualChecks
{
    private static readonly List<(string channel, string data)> packets = new();
    private static readonly Game game = Blank<Game>();
    private static readonly TickManager ticks = Blank<TickManager>();
    private static readonly Map map = Blank<Map>();
    private static int tick;
    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static object Read(object o, string key) => AccessTools.Field(o.GetType(), key).GetValue(o);
    private static void Set(object o, string key, object value) => AccessTools.Field(o.GetType(), key).SetValue(o, value);
    private static bool Capture(string __0, string __1) { packets.Add((__0, __1)); return false; }
    private static bool GameOf(ref Game __result) { __result = game; return false; }
    private static bool Maps(ref List<Map> __result) { __result = new() { map }; return false; }
    private static bool Clock(ref TickManager __result) { __result = ticks; return false; }
    private static bool Now(ref int __result) { __result = tick; return false; }
    private static bool SkipTextures() => false;

    internal static void Prepare(Assembly mana)
    {
        var h = new Harmony("isolated.manaodyssey.graphics");
        void Stub(MethodInfo method, string prefix) =>
            h.Patch(method, prefix: new HarmonyMethod(typeof(VisualChecks), prefix));
        Stub(AccessTools.Method(typeof(Multiplayer), "SendToAll", new[] {typeof(string),typeof(string)}), nameof(Capture));
        Stub(AccessTools.PropertyGetter(typeof(Current), "Game"), nameof(GameOf));
        Stub(AccessTools.PropertyGetter(typeof(Find), "Maps"), nameof(Maps));
        Stub(AccessTools.PropertyGetter(typeof(Find), "TickManager"), nameof(Clock));
        Stub(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"), nameof(Now));
        Stub(AccessTools.Method(mana.GetType("ManaOdyssey.Vfx.VfxTextures", true), "Warm"), nameof(SkipTextures));
    }

    internal static void Run(Assembly mana, Assembly official, Action<bool,string> check)
    {
        Type Vfx(string name) => mana.GetType("ManaOdyssey.Vfx." + name, true);
        var visuals = official.GetType("ManaOdysseyMultiplayer.SpellVisuals", true);
        var component = Vfx("MapComponent_Vfx");
        map.uniqueID = 43;
        map.info = new MapInfo { Size = new IntVec3(50,1,50) };
        map.mapPawns = Blank<MapPawns>();
        Set(map.mapPawns, "pawnsSpawned", new List<Pawn>());
        var host = (MapComponent)Activator.CreateInstance(component, map);
        var guest = (MapComponent)Activator.CreateInstance(component, map);
        map.components = new List<MapComponent> { host };
        var def = (Def)RuntimeHelpers.GetUninitializedObject(Vfx("VfxDef"));
        def.defName = "MO_Cloud_Shade";
        Set(def, "built", true);
        Set(def, "comp", RuntimeHelpers.GetUninitializedObject(AccessTools.Field(def.GetType(), "comp").FieldType));
        AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(def.GetType()), "Add", new[] { def.GetType() })
            .Invoke(null, new object[] { def });
        object Add(MapComponent c, uint seed) => AccessTools.Method(component, "Add").Invoke(c, new object[] {
            def, new Vector3(12, 0, 15), 0f, 1f, Vector3.zero, 0f, seed, 1, Vector3.zero });
        IList Instances(MapComponent c) => (IList)Read(c, "instances");

        NativeCastChecks.host = true;
        tick = 150;
        object first = Add(host, 937);
        var publish = AccessTools.Method(visuals, "PublishBorn");
        publish.Invoke(null, new object[] { host });
        publish.Invoke(null, new object[] { host });
        check(packets.Count == 1 && packets[0].channel == "mana-odyssey.transient-v1", "one host effect produces one CT packet");
        NativeCastChecks.host = false;
        map.components[0] = guest;
        tick = 149;
        Stubs.Handlers[packets[0].channel](packets[0].data);
        check(Instances(guest).Count == 0, "guest waits for the host visual tick");
        tick = 150;
        AccessTools.Method(visuals, "FlushPending").Invoke(null, new object[] { guest });
        check(Instances(guest).Count == 1, "CT inserts one effect into the actual guest renderer");
        var instance = Instances(guest)[0];
        var pos = (Vector3)Read(instance, "pos");
        check(Read(instance, "def") == def && pos.x == 12 && pos.z == 15 &&
            (uint)Read(Read(instance, "state"), "seed") == 937 && (int)Read(instance, "startTick") == 150,
            "guest effect retains the host definition, position, random seed and start tick");

        var auras = official.GetType("ManaOdysseyMultiplayer.HediffAuras", true);
        var auraType = mana.GetType("ManaOdyssey.HediffComp_SpellFx", true);
        var pawn = Blank<Pawn>();
        pawn.thingIDNumber = 31;
        var hediff = Blank<HediffWithComps>();
        hediff.loadID = 17;
        hediff.pawn = pawn;
        var aura = (HediffComp)RuntimeHelpers.GetUninitializedObject(auraType);
        aura.parent = hediff;
        Set(aura, "handle", first);
        NativeCastChecks.host = true;
        AccessTools.Method(auras, "Played").Invoke(null, null);
        AccessTools.Method(auras, "AfterEnsure").Invoke(null, new object[] { aura });
        check(packets.Count == 2 && packets[1].channel == "mana-odyssey.aura-v1", "host publishes attached aura separately");
        NativeCastChecks.host = false;
        tick = 153;
        var attached = Add(guest, 1024);
        Set(aura, "handle", attached);
        Stubs.Handlers[packets[1].channel](packets[1].data);
        AccessTools.Method(auras, "Match").Invoke(null, new object[] { (31,17), aura });
        var effect = Read(attached, "instance");
        check((uint)Read(Read(effect, "state"), "seed") == 937 && (int)Read(effect, "startTick") == 150,
            "guest aura matches the same pawn and hediff, restoring the host timing and seed");

        var heldMap = official.GetType("ManaOdysseyMultiplayer.HeldSpellMap", true);
        var heldCast = official.GetType("ManaOdysseyMultiplayer.HeldSpellPresentation+HeldCast", true);
        var heldHost = (MapComponent)Activator.CreateInstance(heldMap, map);
        var heldGuest = (MapComponent)Activator.CreateInstance(heldMap, map);
        map.components.Add(heldGuest);
        var active = Activator.CreateInstance(heldCast, 31, 41, "ProbeHeld", 400, null);
        var sendHeld = AccessTools.DeclaredMethod(heldMap, "Publish", new[] { heldCast, typeof(bool) });
        var remove = AccessTools.DeclaredMethod(heldMap, "Remove");
        var spellFor = AccessTools.DeclaredMethod(heldMap, "SpellFor");
        NativeCastChecks.host = true;
        sendHeld.Invoke(heldHost, new[] { active, true });
        remove.Invoke(heldHost, new[] { active });
        check(packets.Count == 4 && packets.Skip(2).All(p => p.channel == "mana-odyssey.held-effects"),
            "host publishes held spell start and end");
        NativeCastChecks.host = false;
        var receive = Stubs.Handlers["mana-odyssey.held-effects"];
        receive(packets[2].data);
        check((string)spellFor.Invoke(heldGuest, new object[] { 31, 41 }) == "ProbeHeld", "guest sees the held spell on the right job");
        receive(packets[3].data);
        receive(packets[2].data);
        check(spellFor.Invoke(heldGuest, new object[] { 31, 41 }) == null, "late packets cannot restart a finished held effect");
    }
}
