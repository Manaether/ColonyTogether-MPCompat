using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using RimWorld;
using Verse;
using Verse.AI;

internal static partial class NativeCastChecks
{
    private static object settlement;
    private static Job accepted;
    private static bool CaptureOrder(Job __0)
    {
        accepted = __0;
        return false;
    }

    private static bool NewJob(ref Job __result)
    {
        __result = new Job { loadID = 941 };
        return false;
    }
    private static bool Rules(ref object __result) { __result = settlement; return false; }

    internal static void Allied(Assembly mana, Assembly ct, string workshop, Action<bool, string> check)
    {
        Type MO(string name) => mana.GetType("ManaOdyssey." + name, true);
        Type CT(string name) => ct.GetType("ColonyTogether." + name, true);
        object Get(object obj, string name) => AccessTools.Field(obj.GetType(), name).GetValue(obj);
        void Set(object obj, string name, object value) => AccessTools.Field(obj.GetType(), name).SetValue(obj, value);
        var gate = AccessTools.DeclaredMethod(CT("OwnershipRule"), "AllowsFrameworkPsycastCare");
        check(Harmony.GetPatchInfo(gate)?.Postfixes.Count(p => p.PatchMethod.DeclaringType == typeof(AlliedCare)) == 1,
            "one patient-specific CT exception installed");

        // Use the installed XML values for the live fields checked by the policy.
        var defs = Path.Combine(workshop, "3846855664", "Defs");
        IEnumerable<XElement> Elements(string folder) =>
            Directory.EnumerateFiles(Path.Combine(defs, folder), "*.xml", SearchOption.AllDirectories)
                .SelectMany(file => XDocument.Load(file).Root.Elements());
        var buffs = Elements("ManaCast").Where(e => e.Name == "HediffDef" && e.Element("defName") != null)
            .ToDictionary(e => (string)e.Element("defName"), e => (bool?)e.Element("isBad") ?? true);
        var spellType = MO("SpellDef");
        var addDef = AccessTools.Method(typeof(DefDatabase<>).MakeGenericType(spellType), "Add", new[] { spellType });
        var supported = new Dictionary<string, Def>();
        foreach (var node in Elements("Spells").Where(e => (string)e.Element("cast")?.Element("who") == "Allies"))
        {
            var def = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
            def.defName = (string)node.Element("defName");
            var spec = Activator.CreateInstance(MO("SpellCast"));
            Set(def, "cast", spec);
            var effects = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(MO("SpellEffect")));
            Set(spec, "effects", effects);
            var cast = node.Element("cast");
            void Read(object dest, XElement element)
            {
                foreach (var value in element.Elements())
                {
                    var field = AccessTools.Field(dest.GetType(), value.Name.LocalName);
                    var type = field?.FieldType;
                    if (type == typeof(float)) field.SetValue(dest, (float)value);
                    if (type == typeof(bool)) field.SetValue(dest, (bool)value);
                    if (type?.IsEnum == true) field.SetValue(dest, Enum.Parse(type, value.Value));
                    if (type == typeof(HediffDef))
                        field.SetValue(dest, new HediffDef { defName = value.Value, isBad = buffs.GetValueOrDefault(value.Value, true) });
                    if (value.Name == "cure" && type == typeof(List<HediffDef>))
                        field.SetValue(dest, value.Elements().Select(c => new HediffDef { defName = c.Value }).ToList());
                }
            }
            Read(spec, cast);
            foreach (var entry in cast.Element("effects").Elements())
            {
                var effect = Activator.CreateInstance(mana.GetType((string)entry.Attribute("Class"), true));
                Read(effect, entry);
                effects.Add(effect);
            }
            if (!AlliedCare.IsSupport(def)) continue;
            Console.WriteLine("SUPPORT " + def.defName);
            supported.Add(def.defName, def);
            addDef.Invoke(null, new object[] { def });
        }
        check(supported.Count == 24 && supported.ContainsKey("MO_Spell_Light_Mend") &&
              supported.ContainsKey("MO_Spell_Wood_HealingSap") && supported.ContainsKey("MO_Spell_Metal_Aegis") &&
              !supported.ContainsKey("MO_Spell_Death_Exchange") && !supported.ContainsKey("MO_Spell_Fire_Cauterize"),
            "reviewed support spells match the installed effect profiles, dangerous AI-ally spells excluded");

        var harmony = new Harmony("isolated.manaodyssey.care");
        var ownership = CT("OwnershipContext");
        harmony.Patch(AccessTools.PropertyGetter(CT("ColonyProgression"), "Active"),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(No)));
        // This fixture has no world quest manager or shared quest patients.
        foreach (var method in new[] { "JobDenied", "Job", "JobTarget" })
            harmony.Patch(AccessTools.DeclaredMethod(CT("SharedQuestObjectives"), method),
                prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(No)));
        settlement = Activator.CreateInstance(CT("SettlementData"));
        ((IList)Get(settlement, "Sites")).Add(Activator.CreateInstance(CT("SettlementRecord")));
        harmony.Patch(AccessTools.PropertyGetter(ownership, "Rules"), prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Rules)));
        harmony.Patch(AccessTools.PropertyGetter(ownership, "Data"), prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(Rules)));
        var pact = Activator.CreateInstance(CT("ColonyPactRecord"));
        Set(pact, "A", 2);
        Set(pact, "B", 3);
        ((IList)Get(settlement, "Pacts")).Add(pact);
        var grants = AccessTools.DeclaredMethod(settlement.GetType(), "SetGrants");
        void Offer(int a, int b, string flags = "Care") =>
            grants.Invoke(settlement, new[] { (object)a, b, Enum.Parse(CT("ColonyGrant"), flags) });
        Pawn Actor(int id, int owner)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            pawn.thingIDNumber = id;
            pawn.def = new ThingDef { race = new RaceProperties { intelligence = Intelligence.Humanlike } };
            var faction = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
            faction.def = new FactionDef { isPlayer = true };
            faction.loadID = owner;
            Set(pawn, "factionInt", faction);
            ((IDictionary)Get(settlement, "Owners"))[pawn] = owner;
            return pawn;
        }
        var mage = Actor(932, 2);
        var patient = Actor(933, 3);
        var outsider = Actor(934, 4);
        var comp = (ThingComp)Activator.CreateInstance(MO("CompManaCast"));
        comp.parent = mage;
        Set(mage, "comps", new List<ThingComp> { comp });
        var jobDef = new JobDef { defName = "MO_ManaCast", driverClass = MO("JobDriver_ManaCast") };
        var job = new Job { def = jobDef, loadID = 840, targetA = patient, targetB = LocalTargetInfo.Invalid, targetC = mage };
        var castContext = Activator.CreateInstance(MO("SpellContext"));
        Set(castContext, "caster", mage);
        var mend = supported["MO_Spell_Light_Mend"];
        Set(castContext, "spell", mend);
        var requests = (IDictionary)Get(comp, "requests");
        requests[job.loadID] = castContext;
        bool Allowed() => (bool)gate.Invoke(null, new[] { settlement, mage, patient, job });
        host = true;
        Offer(2, 3);
        Offer(3, 2);
        check(!Allowed(), "neutral colonies cannot cast through stale grants");
        Set(pact, "Allied", true);
        check(Allowed(), "allied mage can Mend with mutual Care");
        var jobAllowed = AccessTools.DeclaredMethod(ownership, "JobAllowed");
        bool Order() => (bool)jobAllowed.Invoke(null, new object[] { mage, job });
        check(Order(), "real CT job validator admits the selected allied patient");
        Offer(3, 2, "Food");
        check(!Order(), "patient colony can withdraw consent before the job starts");
        Offer(3, 2);
        Offer(2, 3, "None");
        check(!Allowed(), "caster must also offer medical care");
        if (Native64.Api != null)
        {
            var asking = AccessTools.Field(CT("OwnershipReasons"), "asking");
            asking.SetValue(null, true);
            try { check(!Allowed(), "permission explanation mode cannot substitute for explicit Care"); }
            finally { asking.SetValue(null, false); }
        }
        Offer(2, 3);
        var war = Activator.CreateInstance(CT("ColonyWarRecord"));
        Set(war, "A", 2);
        Set(war, "B", 3);
        var wars = (IList)Get(settlement, "Wars");
        wars.Add(war);
        check(!Allowed(), "war takes precedence over stale allied permissions");
        wars.Clear();
        host = false;
        check(!Allowed(), "clients cannot authorize allied orders");
        host = true;
        job.targetA = outsider;
        check(!Allowed() && !Order(), "third-colony patient cannot use the pair's grants");
        job.targetA = patient;
        job.targetB = outsider;
        check(!Allowed(), "reject unexpected second targets");
        job.targetB = LocalTargetInfo.Invalid;
        job.targetQueueA = new List<LocalTargetInfo> { outsider };
        check(!Allowed(), "queued targets cannot inherit the patient exception");
        job.targetQueueA = null;
        job.loadID++;
        check(!Allowed(), "stale job does not reuse an earlier cast");
        job.loadID--;
        Set(castContext, "caster", outsider);
        check(!Allowed(), "context must belong to this caster");
        Set(castContext, "caster", mage);
        foreach (var spell in supported.Values)
        {
            Set(castContext, "spell", spell);
            check(Order(), spell.defName + " passes the host job gate");
        }
        Set(castContext, "spell", mend);
        var effectsList = (IList)Get(Get(mend, "cast"), "effects");
        effectsList.Add(Activator.CreateInstance(MO("SpellEffect_Teleport")));
        check(!Order(), "reject mixed healing and hostile or displacement effects");
        effectsList.RemoveAt(1);
        Set(effectsList[0], "radius", 3f);
        check(!Order(), "do not extend a single-pawn grant to an area");
        Set(effectsList[0], "radius", 0f);
        var fake = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
        fake.defName = mend.defName;
        Set(fake, "cast", Get(mend, "cast"));
        Set(castContext, "spell", fake);
        check(!Order(), "reject a noncanonical definition even under a known name");
        fake.defName = "MO_Forged_Light_Mend";
        check(!AlliedCare.IsSupport(fake), "forged copies cannot opt into support");
        var offensive = (Def)RuntimeHelpers.GetUninitializedObject(spellType);
        offensive.defName = "MO_Spell_Fire_Fireball";
        Set(offensive, "cast", Get(mend, "cast"));
        addDef.Invoke(null, new object[] { offensive });
        Set(castContext, "spell", offensive);
        check(!Order(), "an offensive spell does not gain access even with copied healing data");
        Set(castContext, "spell", mend);
        check(Order(), "a denied order leaves native support available");

        var water = supported["MO_Spell_Water_MendingWater"];
        var run = Activator.CreateInstance(MO("SpellRun"));
        Set(run, "spell", water);
        Set(run, "caster", mage);
        Set(run, "target", new LocalTargetInfo(patient));
        var zone = AccessTools.DeclaredMethod(MO("SpellEffect_Zone"), "Apply");
        check(Harmony.GetPatchInfo(zone).Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(AlliedCare)),
            "Mending Water wet-zone guard installed");
        var wet = ((IList)Get(Get(water, "cast"), "effects"))[1];
        // Real Apply would need a live map to place the zone. Confirm the prefix
        // suppresses it, leaving the independent Heal effect in the native list.
        zone.Invoke(wet, new object[] { run, null });
        check(!AlliedCare.KeepZone(run), "skip the allied Mending Water cold vulnerability");
        Set(run, "source", mage);
        check(!AlliedCare.KeepZone(run), "Mending Water echoes also omit the wet zone");
        wars.Add(war);
        check(AlliedCare.KeepZone(run), "wartime targeting keeps native spell effects");
        wars.Clear();
        Set(pact, "Allied", false);
        check(AlliedCare.KeepZone(run), "the zone guard does not change neutral casts");
        Set(pact, "Allied", true);
        Set(run, "target", new LocalTargetInfo(mage));
        check(AlliedCare.KeepZone(run), "self-cast Mending Water keeps its zone");
        Set(run, "target", new LocalTargetInfo(patient));
        Set(run, "spell", mend);
        check(AlliedCare.KeepZone(run), "other spells keep their original zones");
        Set(wet, "damage", 4f);
        check(!AlliedCare.IsSupport(water), "reject a weaponized version of Mending Water");

        // Exercise the real network handler through ManaAim.Order and Request.
        // Supply a test job ID and stop at the job tracker, before game toils.
        var order = AccessTools.DeclaredMethod(MO("ManaAim"), "Order");
        harmony.Unpatch(order, AccessTools.DeclaredMethod(typeof(NativeCastChecks), nameof(ObserveOrder)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(JobMaker), "MakeJob", Type.EmptyTypes),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(NewJob)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), "TryTakeOrderedJob"),
            prefix: new HarmonyMethod(typeof(NativeCastChecks), nameof(CaptureOrder)));
        AccessTools.Field(MO("ManaDefOf"), "MO_ManaCast").SetValue(null, jobDef);
        mage.jobs = new Pawn_JobTracker(mage);
        var core = (ThingComp)Activator.CreateInstance(MO("Core.CompManaCore"));
        core.parent = mage;
        Set(core, "rolled", true);
        Set(core, "affinity", "Light");
        Set(core, "refined", 10000000f);
        mage.AllComps.Add(core);
        context = castContext;
        int before = sends;
        host = false;
        order.Invoke(null, new object[] { context, new LocalTargetInfo(patient), LocalTargetInfo.Invalid });
        check(sends == before + 1 && accepted == null && payload[0] == mage && requestVersion == 3,
            "guest sends a single native v3 allied cast without a local job");
        host = true;
        var official = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ManaOdysseyMultiplayer");
        var castSpell = AccessTools.DeclaredMethod(official.GetType("ManaOdysseyMultiplayer.SpellOrders"), "CastSpell");
        denied = mage;
        check(castSpell.Invoke(null, payload) is false && accepted == null, "unauthorized mage cannot order a heal");
        denied = null;
        check(castSpell.Invoke(null, payload) is true && accepted?.def == jobDef &&
            accepted.targetA.Thing == patient && accepted.targetC.Thing == mage &&
            requests[accepted.loadID] == castContext, "host queues the original Mend context for this patient");
        job = accepted;
        check(Order(), "real CT job check accepts the native guest-to-host healing order");
        Set(pact, "Allied", false);
        check(!Order(), "losing the alliance invalidates the same pending order");
        ModuleChecks.Candidates(settlement, castContext, mage, patient, map, check);
    }
}
