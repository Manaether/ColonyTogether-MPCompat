using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

internal static partial class NativeCastChecks
{
    private sealed class TestFood : Need_Food
    {
        private TestFood(Pawn pawn) : base(pawn) { }
        public override float MaxLevel => 1f;
    }

    private static Pawn denied;
    private static readonly List<(string effect, object run)> effects = new();
    private static bool No(ref bool __result) { __result = false; return false; }
    private static bool CastTime(ref float __result) { __result = 1f; return false; }
    private static bool ObserveEffect(object __instance, object __0)
    {
        effects.Add((__instance.GetType().Name, __0));
        return __instance.GetType().Name == "SpellEffect_Feed";
    }

    // Run the real guest prefix, host handler, CastAt and scheduled spell release.
    // Use a texture-free Healing Sap fixture and a real food need. Stop at healing.
    internal static void Summon(Assembly mana, Assembly official, Action<bool, string> check)
    {
        var harmony = new Harmony("isolated.manaodyssey.summons");
        void Stub(MethodBase method, string prefix) =>
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(NativeCastChecks), prefix));
        Type Mana(string name) => mana.GetType("ManaOdyssey." + name, true);
        object New(string name) => Activator.CreateInstance(Mana(name));
        void Set(object o, string key, object value) => AccessTools.Field(o.GetType(), key).SetValue(o, value);
        object Get(object o, string key) => AccessTools.Field(o.GetType(), key).GetValue(o);
        IList ListOf(string name) => (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Mana(name)));
        var bridge = official.GetType("ManaOdysseyMultiplayer.SummonSpells", true);
        var cast = AccessTools.DeclaredMethod(bridge, "Cast");
        var toggle = AccessTools.DeclaredMethod(bridge, "SetAuto");
        var castAt = AccessTools.DeclaredMethod(Mana("HediffComp_Summoned"), "CastAt");
        var spell = (Def)RuntimeHelpers.GetUninitializedObject(Mana("SpellDef"));
        spell.defName = "MO_Spell_Wood_HealingSap";
        Set(spell, "range", 14f);
        var spec = New("SpellCast");
        Set(spell, "cast", spec);
        Set(spec, "aim", Enum.Parse(Get(spec, "aim").GetType(), "Thing"));
        Set(spec, "castTime", 1f);
        var steps = ListOf("SpellStep");
        var circle = New("SpellStep");
        Set(circle, "id", "cast");
        steps.Add(circle);
        var drop = New("SpellStep");
        Set(drop, "id", "drop");
        Set(drop, "after", "cast");
        steps.Add(drop);
        Set(spell, "steps", steps);
        var actions = ListOf("SpellEffect");
        foreach (var name in new[] { "SpellEffect_Feed", "SpellEffect_Heal" })
        {
            var effect = New(name);
            Set(effect, "on", "drop");
            actions.Add(effect);
            if (name == "SpellEffect_Feed") Set(effect, "nutrition", .9f);
            // Old Nutrition versions remove the Feed effect before this prefix.
            harmony.Patch(AccessTools.DeclaredMethod(Mana(name), "Apply"),
                prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(ObserveEffect)) { priority = Priority.Last });
        }
        Set(spec, "effects", actions);
        Stub(AccessTools.DeclaredMethod(Mana("ManaCastUtility"), "CastTime",
            new[] { typeof(Pawn), Mana("SpellDef") }), nameof(CastTime));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "DrawPos"), nameof(Skip));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "Dead"), nameof(No));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "Downed"), nameof(No));
        Stub(AccessTools.PropertyGetter(typeof(Thing), "Destroyed"), nameof(No));
        Stub(AccessTools.Method(typeof(GenSight), "LineOfSight", new[] { typeof(IntVec3), typeof(IntVec3),
            typeof(Map), typeof(bool), typeof(Func<IntVec3, bool>), typeof(int), typeof(int) }), nameof(Yes));
        Stub(AccessTools.Method(typeof(GenHostility), "HostileTo", new[] { typeof(Thing), typeof(Thing) }), nameof(No));

        var faction = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        Pawn Actor(int id, int x)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            pawn.thingIDNumber = id;
            Set(pawn, "factionInt", faction);
            Set(pawn, "positionInt", new IntVec3(x, 0, 10));
            return pawn;
        }
        var master = Actor(921, 8);
        var sprout = Actor(922, 10);
        var ally = Actor(923, 12);
        ally.needs = new Pawn_NeedsTracker { food = (Need_Food)RuntimeHelpers.GetUninitializedObject(typeof(TestFood)) };
        ally.needs.food.CurLevelPercentage = .05f;
        var clock = (MapComponent)Activator.CreateInstance(Mana("MapComponent_ManaCast"), map);
        map.components = new() { clock };
        var summoned = (HediffComp)New("HediffComp_Summoned");
        var hediff = new HediffWithComps { pawn = sprout, comps = new() { summoned } };
        summoned.parent = hediff;
        sprout.health = (Pawn_HealthTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_HealthTracker));
        sprout.health.hediffSet = new HediffSet(sprout);
        sprout.health.hediffSet.hediffs.Add(hediff);
        Set(summoned, "master", master);
        Set(summoned, "level", 3);
        Set(summoned, "potency", 2f);
        Set(summoned, "detect", 15f);
        var entry = New("SummonSpell");
        Set(entry, "spell", spell);
        Set(entry, "allies", true);
        Set(entry, "interval", 480);
        ((IList)Get(summoned, "spells")).Add(entry);
        var timed = (IList)Get(clock, "timed");

        if (Environment.GetCommandLineArgs().Contains("--clusters"))
            ClusterClicks(mana, sprout, summoned, entry, spell, toggle, check);

        host = false;
        int before = sends;
        castAt.Invoke(summoned, new object[] { sprout, entry, new LocalTargetInfo(ally) });
        check(sends == before + 1 && requestId == "Cast:2" && requestVersion == 2 &&
            payload is [Pawn sent, Map onMap, "MO_Spell_Wood_HealingSap", LocalTargetInfo target] &&
            sent == sprout && onMap == map && target.Thing == ally, "Sproutling sends Healing Sap and the selected ally once");
        check(timed.Count == 0 && (int)Get(entry, "nextShot") == 0 && effects.Count == 0,
            "guest starts no local cast or cooldown");
        bool HostCast() => (bool)cast.Invoke(null, payload);
        check(!HostCast(), "a guest cannot run the server summon action");
        host = true;
        denied = master;
        check(!HostCast(), "caster must control the summoner");
        denied = sprout;
        check(!HostCast(), "caster must control the summon");
        denied = null;
        check(toggle.Invoke(null, new object[] { sprout, spell.defName, false }) is true && !(bool)Get(entry, "auto"),
            "host can disable automatic casting for this spell");
        check(cast.Invoke(null, new object[] { sprout, map, spell.defName, new LocalTargetInfo(new IntVec3(12, 0, 10)) }) is false,
            "Healing Sap refuses a bare cell");
        check(cast.Invoke(null, new object[] { sprout, map, spell.defName, new LocalTargetInfo(Actor(924, 45)) }) is false,
            "summon refuses an out-of-range ally");
        check(cast.Invoke(null, new object[] { sprout, MakeMap(), spell.defName, new LocalTargetInfo(ally) }) is false,
            "summon refuses a stale map");
        check(HostCast() && timed.Count == 1 && effects.Count == 0 && sends == before + 1,
            "host schedules one manual release without resending or applying early");
        check(!HostCast() && timed.Count == 1, "duplicate while casting is refused");
        var release = (Action)Get(timed[0], "action");
        timed.Clear();
        release();
        bool nutrition = ModuleChecks.Has("Nutrition");
        bool scaled = nutrition && AccessTools.Property(ModuleChecks.T("Nutrition", "Options"), "ScaleFood") != null;
        bool removeFood = nutrition && !scaled;
        var expected = removeFood ? new[] { "SpellEffect_Heal" } : new[] { "SpellEffect_Feed", "SpellEffect_Heal" };
        check(effects.Select(e => e.effect).SequenceEqual(expected) &&
            effects.All(e => Get(e.run, "source") == sprout && Get(e.run, "caster") == master &&
                Get(e.run, "targetThing") == ally && (bool)Get(e.run, "released")),
            removeFood ? "rebalance blocks feeding, permits one healing step on the chosen guest order"
                       : "native release reaches feed and heal once each with the right summon, mage and ally");
        float want = scaled ? .33f : removeFood ? .05f : .95f;
        check(Math.Abs(ally.needs.food.CurLevelPercentage - want) < .0001f,
            $"guest-ordered Sproutling restores the expected food bar once ({want:P0} total)");
        check(!HostCast() && timed.Count == 0, "summon cooldown prevents replay after release");
    }
}
