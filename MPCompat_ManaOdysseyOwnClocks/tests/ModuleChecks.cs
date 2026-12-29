using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using Verse;

// Optional integration probe. Each run is a new process. No game profile, save,
// Workshop DLL or player setting is written by these tests.
internal static class ModuleChecks
{
    static readonly string[] Names = { "Rebalance", "Combat", "Resources", "Nutrition", "ColonyAutocast" };
    static readonly Dictionary<string, Assembly> Modules = new();
    static bool isolation;
    internal static int Failures { get; private set; }
    internal static bool Has(string suffix) => Modules.ContainsKey(suffix);
    internal static Type T(string suffix, string name) => Modules[suffix].GetTypes().Single(t => t.Name == name);

    static void Expect(bool ok, string description)
    {
        if (!ok) Failures++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + description);
    }

    internal static void Load(string[] args, Assembly ct, Assembly mana, Action<bool, string> check)
    {
        isolation = args.Contains("--isolation");
        if (isolation && (args.Contains("--refuse-visuals") || args.Contains("--refuse-summons")))
            throw new ArgumentException("Run the isolation probe separately from registration-failure scenarios.");
        if (!args.Contains("--aetherion") && !isolation) return;
        var root = Environment.GetEnvironmentVariable("AETHERION_MODS")
            ?? throw new Exception("Set AETHERION_MODS to the directory containing the chosen ManaOdyssey folders.");
        var filter = Environment.GetEnvironmentVariable("AETHERION_SELECT");
        var selected = string.IsNullOrWhiteSpace(filter) ? Names
            : filter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (selected.Length == 0 || selected.Distinct().Count() != selected.Length || selected.Except(Names).Any())
            throw new Exception("Expected a unique selection from " + string.Join(", ", Names));
        var shared = AccessTools.Method(ct.GetType("ColonyTogether.ModSettingsInventory", true), "Shared", new[] { typeof(string) });
        foreach (var suffix in selected)
        {
            var name = "ManaOdyssey" + suffix;
            var path = Path.Combine(root, name, "Assemblies", "Aetherion." + name + ".dll");
            var a = Assembly.LoadFrom(Path.GetFullPath(path));
            Modules.Add(suffix, a);
            var settings = Activator.CreateInstance(T(suffix, "ModuleSettings"));
            AccessTools.Method(settings.GetType(), "Activate").Invoke(settings, null);
            var id = (string)AccessTools.Field(T(suffix, "Options"), "Id").GetRawConstantValue();
            check((bool)shared.Invoke(null, new object[] { id }), name + " included in CT settings comparison");
            var h = new Harmony(id);
            h.PatchAll(a);
            var patched = h.GetPatchedMethods().ToArray();
            check(patched.Length > 0, name + " patches active (" + patched.Length + " methods)");
            if (suffix == "Combat") CheckDamage(mana, settings, check);
        }
    }

    static void CheckDamage(Assembly mana, object settings, Action<bool, string> check)
    {
        // Model a field replacement in the settings object. This is not a network profile transfer.
        var type = mana.GetType("ManaOdyssey.SpellContext", true);
        var context = Activator.CreateInstance(type);
        var spell = (Def)Activator.CreateInstance(mana.GetType("ManaOdyssey.SpellDef", true));
        spell.defName = "MO_Spell_Mana_ManaBolt";
        AccessTools.Field(type, "spell").SetValue(context, spell);
        AccessTools.Field(type, "level").SetValue(context, 1);
        var damage = AccessTools.Method(type, "Damage");
        float Hit() => (float)damage.Invoke(context, new object[] { 100f });
        var fields = (IEnumerable)AccessTools.Field(settings.GetType(), "fields").GetValue(settings);
        var rule = fields.Cast<object>().Single(r => (string)AccessTools.Field(r.GetType(), "key").GetValue(r) == "Novice");
        var value = AccessTools.Field(rule.GetType(), "value");
        var activate = AccessTools.Method(settings.GetType(), "Activate");
        check(Math.Abs(Hit() - 100) < 0.001f, "original hit under default Combat settings");
        value.SetValue(rule, 73);
        check(Math.Abs(Hit() - 100) < 0.001f, "editing stored settings alone leaves the running damage rule unchanged");
        activate.Invoke(settings, null);
        check(Math.Abs(Hit() - 73) < 0.001f, "startup activation applies the new damage rule exactly once");
        value.SetValue(rule, 100);
        activate.Invoke(settings, null);
    }

    internal static void StartClocks(Assembly mana, Action<bool, string> check)
    {
        if (Modules.Count == 0) return;
        RuntimeHelpers.RunClassConstructor(typeof(Startup).TypeHandle);
        var comp = mana.GetType("ManaOdyssey.CompManaCast", true);
        foreach (string method in new[] { "CooldownLeft", "StartCooldown", "Hasten" })
        {
            var info = Harmony.GetPatchInfo(AccessTools.Method(comp, method));
            check(info.Transpilers.Any(p => p.owner == "mpcompat.manaodyssey.ownclocks"), "OwnClocks transpiler installed on " + method);
            if (Has("Resources") && method != "Hasten")
                check(info.Prefixes.Any(p => p.PatchMethod.DeclaringType.Assembly == Modules["Resources"]), "Resources prefix present alongside OwnClocks on " + method);
        }
        var bridge = typeof(Startup).Assembly.GetType("MPCompat_ManaOdysseyOwnClocks.ClockBridge");
        check((bool)AccessTools.PropertyGetter(bridge, "HasClocksBridge").Invoke(null, null), "OwnClocks resolved CT map clocks");
    }

    // This exercises the candidate gate only. It does not claim that a guest ticks
    // the AI, submits a job, or that ColonyTogether accepts a resulting job.
    // Rebuild any already-patched 0.2.0 evaluator after the pawn stubs are in place.
    // Otherwise an inlined pre-fixture getter can bypass one of the synthetic pawn states.
    static void AfterFixtureReady() { }
    static bool EmptyColonists(ref List<Pawn> __result) { __result = new(); return false; }
    static bool Yes(ref bool __result) { __result = true; return false; }
    static bool No(ref bool __result) { __result = false; return false; }

    internal static void Candidates(object data, object context, Pawn caster, Pawn other, Map map, Action<bool, string> check)
    {
        if (!Has("ColonyAutocast")) return;
        var h = new Harmony("isolated.aetherion.colony");
        void Stub(MethodInfo method, string prefix) => h.Patch(method, prefix: new HarmonyMethod(typeof(ModuleChecks), prefix));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "IsFreeColonist"), nameof(Yes));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "InMentalState"), nameof(No));
        Stub(AccessTools.PropertyGetter(typeof(Pawn), "Drafted"), nameof(No));
        Stub(AccessTools.PropertyGetter(typeof(Hediff), "Bleeding"), nameof(No));
        Stub(AccessTools.Method(typeof(HediffUtility), "IsPermanent"), nameof(No));
        Stub(AccessTools.PropertyGetter(typeof(MapPawns), "FreeColonistsSpawned"), nameof(EmptyColonists));
        map.mapPawns = (MapPawns)RuntimeHelpers.GetUninitializedObject(typeof(MapPawns));
        other.health = (Pawn_HealthTracker)RuntimeHelpers.GetUninitializedObject(typeof(Pawn_HealthTracker));
        other.health.hediffSet = new HediffSet(other);
        var wound = new Hediff_Injury { pawn = other };
        AccessTools.Field(typeof(Hediff), "severityInt").SetValue(wound, 10f);
        other.health.hediffSet.hediffs.Add(wound);
        var mend = AccessTools.Property(T("ColonyAutocast", "Options"), "Mend");
        check(!(bool)mend.GetValue(null), "colony Mend automation defaults off");
        mend.SetValue(null, true);
        var evaluate = AccessTools.Method(T("ColonyAutocast", "ColonyCasting"), "Evaluate");
        if (Harmony.GetPatchInfo(evaluate) != null)
            h.Patch(evaluate, postfix: new HarmonyMethod(typeof(ModuleChecks), nameof(AfterFixtureReady)));
        var aid = Enum.Parse(T("ColonyAutocast", "Aid"), "Mend");
        int Rank()
        {
            var rank = evaluate.Invoke(null, new object[] { context, aid, other, null, 22000 });
            return (int)AccessTools.PropertyGetter(rank.GetType(), "Urgency").Invoke(rank, null);
        }
        var owner = AccessTools.Method(data.GetType(), "Owner", new[] { typeof(Thing) });
        int Owner(Pawn p) => (int)owner.Invoke(data, new object[] { p });
        var owners = (System.Collections.IDictionary)AccessTools.Field(data.GetType(), "Owners").GetValue(data);
        NativeCastChecks.host = true;
        check(Owner(caster) != Owner(other) && Rank() == 0, "colony Mend rejects another faction's wounded colonist");
        var originalFaction = other.Faction;
        var originalOwner = owners[other];
        try
        {
            AccessTools.Field(typeof(Thing), "factionInt").SetValue(other, caster.Faction);
            int casterOwner = Owner(caster);
            check(casterOwner == 2 && Owner(other) == 3, "CT distinguishes the two owner records under one faction");
            check(Rank() == 0, "automatic Mend rejects a shared-faction patient with a different colony owner");
            owners[other] = casterOwner;
            check(Owner(caster) == Owner(other) && Rank() > 0, "host ranks a wounded colonist it owns");
            NativeCastChecks.host = false;
            check(Rank() == 0, "client cannot select an automatic patient even with matching ownership");
            NativeCastChecks.inSession = false;
            check(Rank() > 0, "single-player still has automatic care without the host role");
            NativeCastChecks.inSession = true;
            NativeCastChecks.host = true;
            owners[other] = 0;
            check(Rank() == 0, "unknown owner fails closed");
            owners[other] = originalOwner;
            check(Rank() == 0, "reassigned patient is rejected on re-evaluation");
        }
        finally
        {
            owners[other] = originalOwner;
            AccessTools.Field(typeof(Thing), "factionInt").SetValue(other, originalFaction);
            NativeCastChecks.host = NativeCastChecks.inSession = true;
            mend.SetValue(null, false);
            h.UnpatchAll(h.Id);
        }
    }

    // Drive the same tick source as the visual fixture. A map step and world
    // step can have different TicksGame. Advancing one does not advance the other.
    internal static void Clocks(Assembly mana, Action<bool, string> check)
    {
        if (!Has("Resources") && !Has("Nutrition")) return;
        void Tick(int value) => AccessTools.Field(typeof(VisualChecks), "tick").SetValue(null, value);
        object New(Type type) => RuntimeHelpers.GetUninitializedObject(type);
        var pawn = (Pawn)New(typeof(Pawn));
        pawn.thingIDNumber = 33001;
        if (Has("Resources"))
        {
            var cd = T("Resources", "TimberCooldowns");
            var timer = (GameComponent)Activator.CreateInstance(cd, new object[] { Current.Game });
            AccessTools.Field(typeof(Game), "components").SetValue(Current.Game, new List<GameComponent> { timer });
            var run = New(mana.GetType("ManaOdyssey.SpellRun", true));
            AccessTools.Field(run.GetType(), "caster").SetValue(run, pawn);
            AccessTools.Field(run.GetType(), "startTick").SetValue(run, 12000);
            var spellType = mana.GetType("ManaOdyssey.SpellDef", true);
            var spell = (Def)Activator.CreateInstance(spellType);
            spell.defName = "MO_Spell_Wood_TimberHarvest";
            AccessTools.Field(run.GetType(), "spell").SetValue(run, spell);
            var comp = (ThingComp)Activator.CreateInstance(mana.GetType("ManaOdyssey.CompManaCast", true));
            comp.parent = pawn;
            var cooldown = AccessTools.Method(comp.GetType(), "CooldownLeft");
            int Left(int tick)
            {
                Tick(tick);
                return (int)cooldown.Invoke(comp, new object[] { spell });
            }
            Tick(12000);
            AccessTools.Method(comp.GetType(), "StartCooldown").Invoke(comp, new object[] { spell });
            check(Left(12000) == 0, "no Timber timer before placement with OwnClocks installed");
            check((bool)AccessTools.Method(cd, "TryHarvest").Invoke(timer, new object[] { run, 12000, (Func<bool>)(() => true) }),
                "synthetic Timber placement accepted on slow map");
            spell.defName = "MO_Spell_Blossom_TimberHarvest";
            check(Left(12000) == 20000, "eight hours shared with Blossom after placement");
            NativeCastChecks.host = false;
            check(Left(12000) == 20000, "guest-side HUD agrees when given the same state and tick");
            NativeCastChecks.host = true;
            if (isolation)
            {
                var fast = Left(55000);
                var slow = Left(2000);
                Expect(fast == 20000 && slow == 20000, $"Timber reads across clock offsets without rebasing, expected 20000/20000, got {fast}/{slow}");
                Tick(60000);
                timer.GameComponentTick();
                var remaining = Left(12001);
                Expect(remaining == 19999, $"world cleanup leaves a paused map's Timber lock intact, expected 19999, got {remaining}");
            }
        }
        if (Has("Nutrition"))
        {
            var cap = AccessTools.Property(T("Nutrition", "Options"), "LimitSummons");
            check(!(bool)cap.GetValue(null), "Sproutling patient limit defaults off");
            cap.SetValue(null, true);
            var use = AccessTools.Method(T("Nutrition", "SapPatientRecovery"), "TryUse");
            bool CanHeal(int now) { Tick(now); return (bool)use.Invoke(null, new object[] { pawn }); }
            check(CanHeal(55000) && !CanHeal(56199) && CanHeal(56200), "optional patient gate honors 1200 ticks on one clock");
            if (isolation)
            {
                // Raw timestamp tests model the current absence of any transfer-time rebase.
                Expect(CanHeal(3200), "patient ready 1200 ticks after changing clock from 56200 to 2000");
                Expect(!CanHeal(80000), "no immediate second treatment on switching to an advanced clock");
            }
            cap.SetValue(null, false);
        }
    }
}
