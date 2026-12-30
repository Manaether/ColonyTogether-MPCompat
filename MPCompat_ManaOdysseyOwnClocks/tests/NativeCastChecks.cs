using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

internal static partial class NativeCastChecks
{
    private static Map map;
    internal static bool host;
    internal static bool inSession = true;
    private static bool Session(ref bool __result) { __result = inSession; return false; }
    private static bool control = true;
    private static bool learned = true;
    private static bool castAvailable = true;
    private static bool aimAvailable = true;
    private static object context;
    private static object[] payload;
    private static int sends;
    private static int requestVersion;
    private static string requestId;
    private static int hostOrders;
    private static LocalTargetInfo hostTarget;

    internal static void Prepare()
    {
        var harmony = new Harmony("isolated.manaodyssey.transport");
        void Stub(MethodBase method, string prefix) =>
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(NativeCastChecks), prefix));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.IsHost)), nameof(IsHost));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer), nameof(Multiplayer.InSession)), nameof(Session));
        Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.CanControl)), nameof(Permission));
        Stub(AccessTools.Method(typeof(Multiplayer), nameof(Multiplayer.RequestAction)), nameof(Send));
        Stub(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Map)), nameof(MapOf));
        Stub(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Spawned)), nameof(Yes));
    }

    internal static void Run(Assembly mana, Assembly official, Action<bool, string> check)
    {
        var harmony = new Harmony("isolated.manaodyssey.bundled.cast");
        void Stub(MethodBase method, string prefix) =>
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(NativeCastChecks), prefix));

        Type Mana(string name) => mana.GetType("ManaOdyssey." + name, throwOnError: true);

        var orderType = Mana("ManaAim");
        var spellType = Mana("SpellDef");
        var contextType = Mana("SpellContext");
        var coreType = Mana("Core.CompManaCore");
        var castType = Mana("SpellCast");
        var utilityType = Mana("ManaCastUtility");
        var bridgeType = official.GetType("ManaOdysseyMultiplayer.SpellOrders", throwOnError: true);
        var order = AccessTools.DeclaredMethod(orderType, "Order");
        var knows = AccessTools.DeclaredMethod(bridgeType, "Knows");
        var castSpell = AccessTools.DeclaredMethod(bridgeType, "CastSpell");
        var actionId = Stubs.Actions.Single(s => s == "CastSpell:3");
        check(!string.IsNullOrEmpty(actionId), "the bundled module registered its native cast action");

        Stub(AccessTools.DeclaredMethod(coreType, "LevelOf", new[] { spellType }), nameof(Level));
        Stub(AccessTools.DeclaredMethod(Mana("Artefacts.Artefact"), "For"), nameof(Skip));
        Stub(AccessTools.DeclaredMethod(utilityType, "CanCast"), nameof(CanCast));
        Stub(AccessTools.DeclaredMethod(utilityType, "ContextFor"), nameof(ContextFor));
        Stub(AccessTools.DeclaredMethod(orderType, "CanAim"), nameof(CanAim));
        // The real native prefix and host handler still run. Stop just before the
        // game job/effect boundary so this fixture requires no loaded game.
        harmony.Patch(order, prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(ObserveOrder))
        {
            priority = Priority.Last
        });

        map = MakeMap();
        var otherMap = MakeMap();
        var caster = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        caster.thingIDNumber = 915;
        var other = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        other.thingIDNumber = 916;
        var core = (ThingComp)Activator.CreateInstance(coreType);
        core.parent = caster;
        AccessTools.Field(coreType, "rolled").SetValue(core, true);
        AccessTools.Field(coreType, "affinity").SetValue(core, "Mana");
        AccessTools.Field(coreType, "refined").SetValue(core, 0.125f);
        AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(caster,
            new List<ThingComp> { core });

        var casterField = AccessTools.Field(contextType, "caster");
        var spellField = AccessTools.Field(contextType, "spell");
        var castField = AccessTools.Field(spellType, "cast");
        var aimField = AccessTools.Field(castType, "aim");
        var addDef = AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(spellType), "Add", new[] { spellType });
        var self = new LocalTargetInfo(caster);
        var none = LocalTargetInfo.Invalid;
        var point = new LocalTargetInfo(new IntVec3(12, 0, 15));
        var outside = new LocalTargetInfo(new IntVec3(50, 0, 15));

        Def MakeSpell(string name, string aim)
        {
            var def = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
            def.defName = name;
            var cast = RuntimeHelpers.GetUninitializedObject(castType);
            aimField.SetValue(cast, Enum.Parse(aimField.FieldType, aim));
            castField.SetValue(def, cast);
            addDef.Invoke(null, new object[] { def });
            return def;
        }

        void GuestOrder(Def def, LocalTargetInfo target)
        {
            host = false;
            context = RuntimeHelpers.GetUninitializedObject(contextType);
            casterField.SetValue(context, caster);
            spellField.SetValue(context, def);
            order.Invoke(null, new[] { context, target, none });
        }

        bool Cast(Map onMap, Def spell, int sourceId, LocalTargetInfo target, LocalTargetInfo end) =>
            (bool)castSpell.Invoke(null, new object[] { caster, onMap, spell.defName, sourceId, target, end });

        var shield = MakeSpell("MO_Spell_Mana_ManaShield", "Self");
        check(knows.Invoke(null, new object[] { caster, shield }) is true, "held orders can resolve a learned spell");
        GuestOrder(shield, self);
        check(sends == 1 && requestVersion == 3 && requestId == actionId && hostOrders == 0,
            "guest native order uses the bundled cast protocol once and does not execute locally");
        check(payload is [Pawn sent, Map sentMap, "MO_Spell_Mana_ManaShield", 0, LocalTargetInfo target, LocalTargetInfo end] &&
            ReferenceEquals(sent, caster) && ReferenceEquals(sentMap, map) && target.Thing == caster && !end.IsValid,
            "Mana Shield payload preserves the caster and canonical self target");
        check(!Cast(map, shield, 0, self, none), "guest cannot run the bundled authoritative handler");

        host = true;
        check(!Cast(otherMap, shield, 0, self, none), "bundled handler refuses a stale caster map");
        control = false;
        check(!Cast(map, shield, 0, self, none), "bundled handler refuses an uncontrolled caster");
        control = true;
        learned = false;
        check(knows.Invoke(null, new object[] { caster, shield }) is false, "held orders lose access after unlearning");
        check(!Cast(map, shield, 0, self, none), "bundled handler refuses an unlearned spell without an artefact");
        learned = true;
        check(!Cast(map, shield, 98, self, none), "bundled handler refuses a false artefact source");
        check(!Cast(map, shield, 0, new LocalTargetInfo(other), none), "bundled handler refuses another pawn as a self target");
        castAvailable = false;
        check(!Cast(map, shield, 0, self, none) && hostOrders == 0, "native availability can refuse the host request");
        castAvailable = true;
        check((bool)castSpell.Invoke(null, payload) && hostOrders == 1 && hostTarget.Thing == caster && sends == 1,
            "host consumes the genuine guest payload and enters the native self order exactly once");

        var smog = MakeSpell("MO_Spell_Cloud_Shade", "Point");
        GuestOrder(smog, point);
        check(sends == 2 && payload is [Pawn, Map, "MO_Spell_Cloud_Shade", 0, LocalTargetInfo sentCell, LocalTargetInfo] &&
            sentCell.Cell == point.Cell && hostOrders == 1,
            "Pall of Smog sends its ground cell without executing on the guest");
        host = true;
        check(!Cast(map, smog, 0, outside, none) && hostOrders == 1, "bundled handler refuses an out-of-bounds point");
        check(!Cast(map, smog, 0, point, point) && hostOrders == 1, "bundled handler refuses an unexpected line endpoint");
        aimAvailable = false;
        check(!Cast(map, smog, 0, point, none) && hostOrders == 1, "native targeting rules can refuse an in-bounds point");
        aimAvailable = true;
        var level = AccessTools.Field(contextType, "level");
        if (ModuleChecks.Has("Rebalance")) level.SetValue(context, 5);
        check((bool)castSpell.Invoke(null, payload) && hostOrders == 2 && hostTarget.Cell == point.Cell && sends == 2,
            "host enters the native point order exactly once with the cell sent by the guest");
        if (ModuleChecks.Has("Rebalance"))
        {
            check((int)level.GetValue(context) == 2, "host caps the novice spell at rank two on a black core");
            var tier = AccessTools.Field(spellType, "tier");
            tier.SetValue(smog, Enum.ToObject(tier.FieldType, 6));
            check(!Cast(map, smog, 0, point, none) && hostOrders == 2, "host rejects guest spell above permanent core");
            AccessTools.Field(coreType, "refined").SetValue(core, 10000000f);
            level.SetValue(context, 5);
            check(Cast(map, smog, 0, point, none) && hostOrders == 3, "host permits same tier-6 request after permanent god stage");
            check((int)level.GetValue(context) == 5, "host retains all five ranks at god stage");
        }
    }

    private static Map MakeMap()
    {
        var fixture = (Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        fixture.info = new MapInfo { Size = new IntVec3(50, 1, 50) };
        return fixture;
    }

    private static bool IsHost(ref bool __result) { __result = host; return false; }
    private static bool Yes(ref bool __result) { __result = true; return false; }
    private static bool Permission(object __1, ref bool __result) { __result = control && !ReferenceEquals(__1, denied); return false; }
    private static bool Level(ref int __result) { __result = learned ? 1 : 0; return false; }
    private static bool CanCast(ref bool __result) { __result = castAvailable; return false; }
    private static bool CanAim(ref bool __result) { __result = aimAvailable; return false; }
    private static bool ContextFor(ref object __result) { __result = context; return false; }
    private static bool MapOf(ref Map __result) { __result = map; return false; }
    private static bool Skip() => false;

    private static Action<ActionStatus, object, string> reply;
    private static bool Send(string __0, int __1, object[] __2, Action<ActionStatus, object, string> __3)
    {
        reply = __3;
        requestId = __0;
        requestVersion = __1;
        payload = __2;
        sends++;
        return false;
    }

    private static bool ObserveOrder(LocalTargetInfo __1)
    {
        if (!host)
            throw new InvalidOperationException("The guest reached the effect boundary.");
        hostOrders++;
        hostTarget = __1;
        return false;
    }
}
