using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_ManaOdysseyOwnClocks;

// CT's normal order and start checks already exempt approved medical jobs for
// one patient. Extend just that decision, never the general job/target verdict.
internal static class AlliedCare
{
    private const string Owner = "mpcompat.manaodyssey.ownclocks.care";
    private static bool installed;
    private static Type driver, component, spellType;
    private const string Water = "MO_Spell_Water_MendingWater";
    private static MethodInfo peek, colony, explicitCare, allied, between, hostData;
    private static FieldInfo runSpell;
    private static object care;

    internal static void Install(Assembly mana)
    {
        if (installed || !Multiplayer.Available || mana.ManifestModule.ModuleVersionId != ReviewedBuilds.Mana) return;
        var harmony = new Harmony(Owner);
        try
        {
            var ct = ReviewedBuilds.Core();
            var orders = AccessTools.TypeByName("ManaOdysseyMultiplayer.SpellOrders");
            if (ct == null || orders == null ||
                !ReviewedBuilds.Matches(ct.ManifestModule.ModuleVersionId, orders.Assembly.ManifestModule.ModuleVersionId))
                throw new InvalidOperationException("Unsupported ColonyTogether or native spell build.");

            // The official initializer may run before or after this mod. Only
            // extend patient permissions once the reviewed sender is in place.
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(orders.TypeHandle);
            if (ct.ManifestModule.ModuleVersionId == ReviewedBuilds.Core64)
            {
                var action = AccessTools.DeclaredField(orders, "ActionId")?.GetValue(null) as string;
                if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Native Mana cast action unavailable.");
            }
            var order = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "Order");
            var sender = AccessTools.DeclaredMethod(orders, "SendPlayerOrder");
            if (Harmony.GetPatchInfo(order)?.Prefixes.Count(p => p.PatchMethod == sender) != 1)
                throw new InvalidOperationException("Expected one native Mana order sender.");
            Type CT(string type) => ct.GetType("ColonyTogether." + type, true);
            Type MO(string type) => mana.GetType("ManaOdyssey." + type, true);
            MethodInfo Method(Type type, string name, params Type[] args) =>
                AccessTools.DeclaredMethod(type, name, args) ?? throw new MissingMethodException(type.FullName, name);

            var data = CT("SettlementData");
            var rules = CT("OwnershipRule");
            var grant = CT("ColonyGrant");
            care = Enum.Parse(grant, "Care");
            colony = Method(data, "Owner", typeof(Thing));
            // In 0.64 Offered can return true while CT is computing a refusal
            // explanation. Require the actual Care tick in both directions.
            string permission = ct.ManifestModule.ModuleVersionId == ReviewedBuilds.Core64 ? "Ticked" : "Granted";
            explicitCare = Method(data, permission, typeof(int), typeof(int), grant);
            between = Method(CT("ColonyWar"), "Between", data, typeof(int), typeof(int));
            allied = Method(CT("ColonyWar"), "Allied", data, typeof(int), typeof(int));
            driver = MO("JobDriver_ManaCast");
            spellType = MO("SpellDef");
            component = MO("CompManaCast");
            peek = Method(component, "Peek", typeof(Job));

            // Mending Water's second effect is a wet zone that increases cold
            // vulnerability. Install its guard before admitting the heal.
            hostData = AccessTools.PropertyGetter(CT("OwnershipContext"), "Data")
                ?? throw new MissingMemberException("OwnershipContext.Data");
            var run = MO("SpellRun");
            runSpell = AccessTools.Field(run, "spell") ?? throw new MissingFieldException("SpellRun.spell");
            var zone = Method(MO("SpellEffect_Zone"), "Apply", run, MO("SpellMoment"));
            harmony.Patch(zone, prefix: new HarmonyMethod(typeof(AlliedCare), nameof(KeepZone)));

            var target = Method(rules, "AllowsFrameworkPsycastCare", data, typeof(Pawn), typeof(Pawn), typeof(Job));
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(AlliedCare), nameof(AllowSupport)));
            installed = true;
            Log.Message("[MPCompat_ManaOdysseyOwnClocks] Allied spell care enabled with mutual medical permissions.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(Owner);
            Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Allied spell care unavailable: " + ex.GetBaseException().Message);
        }
    }

    // Never edit the shared spell definition. Echoes have the caster as source,
    // whereas summons use their own pawn and the native summon targeting rules.
    internal static bool KeepZone(object __0)
    {
        if (runSpell.GetValue(__0) is not Def { defName: Water } ||
            !Multiplayer.InSession || !Multiplayer.IsHost) return true;
        if (Field(__0, "caster") is not Pawn caster ||
            Field(__0, "source") is Thing source && source != caster ||
            Field(__0, "target") is not LocalTargetInfo { Thing: Pawn patient } ||
            patient == caster || caster.Faction?.IsPlayer != true || patient.Faction?.IsPlayer != true ||
            caster.HostileTo(patient) || patient.HostileTo(caster)) return true;

        var data = hostData.Invoke(null, null);
        if (data == null) return true;
        int from = ColonyOf(data, caster), to = ColonyOf(data, patient);
        return from <= 0 || to <= 0 || from == to ||
            between.Invoke(null, new object[] { data, from, to }) != null ||
            allied.Invoke(null, new object[] { data, from, to }) is not true;
    }

    private static int ColonyOf(object data, Pawn pawn) => (int)colony.Invoke(data, new object[] { pawn });

    private static bool warned;

    private static void AllowSupport(object __0, Pawn __1, Pawn __2, Job __3, ref bool __result)
    {
        if (__result || __3?.def?.driverClass != driver || __3.def.defName != "MO_ManaCast") return;
        try
        {
            __result = CanAssist(__0, __1, __2, __3);
        }
        catch (Exception ex)
        {
            // Absent or incompatible runtime members never broaden access.
            if (warned) return;
            warned = true;
            Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Denied unverified allied cast: " + ex.GetBaseException().Message);
        }
    }

    private static bool CanAssist(object data, Pawn caster, Pawn patient, Job job)
    {
        if (!Multiplayer.InSession || !Multiplayer.IsHost || data == null ||
            caster == null || patient == null || caster == patient || caster.Dead || patient.Dead ||
            !caster.Spawned || !patient.Spawned || caster.Map == null || caster.Map != patient.Map ||
            caster.Faction?.IsPlayer != true || patient.Faction?.IsPlayer != true ||
            caster.HostileTo(patient) || patient.HostileTo(caster)) return false;

        // ManaAim.Order puts the patient in A and the caster in C. No other
        // target, queued target or ability may inherit the patient's exception.
        if (job.targetA.Thing != patient || job.targetC.Thing != caster || job.targetB.IsValid ||
            job.targetQueueA?.Count > 0 || job.targetQueueB?.Count > 0 || job.ability != null || job.verbToUse != null)
            return false;

        int from = ColonyOf(data, caster), to = ColonyOf(data, patient);
        // A live alliance and explicit reciprocal Care grants are all required.
        if (from <= 0 || to <= 0 || from == to ||
            between.Invoke(null, new object[] { data, from, to }) != null ||
            allied.Invoke(null, new object[] { data, from, to }) is not true ||
            explicitCare.Invoke(data, new[] { from, to, care }) is not true ||
            explicitCare.Invoke(data, new[] { to, from, care }) is not true) return false;

        // Peek resolves this exact job.loadID, not a previous/current cast or
        // the client's choice. CT still validates control, source, mana and aim.
        var comp = caster.AllComps.FirstOrDefault(c => c.GetType() == component);
        if (comp == null || comp.parent != caster) return false;
        var context = peek.Invoke(comp, new object[] { job });
        return context != null && Field(context, "caster") == caster &&
            Field(context, "spell") is Def spell && spell.GetType() == spellType &&
            GenDefDatabase.GetDefSilentFail(spellType, spell.defName) == spell && IsSupport(spell);
    }

    // 'who = Allies' is an AI hint. Even a teleport or a damaging cauterization
    // can have it. Match reviewed definitions AND the entire live effect list.
    private static readonly Dictionary<string, string[]> Profiles = new(StringComparer.Ordinal)
    {
        ["MO_Spell_Light_Mend"] = ["Heal"],
        [Water] = ["Heal", "Zone"],
        ["MO_Spell_Blood_Purge"] = ["Heal"],
        ["MO_Spell_Blood_Stanch"] = ["Heal", "MO_Blood_Sealed"],
        ["MO_Spell_Time_Undo"] = ["Heal"],
        ["MO_Spell_Wood_Regrowth"] = ["Heal", "MO_Wood_Regrowing"],
        ["MO_Spell_Wood_HealingSap"] = ["Feed", "Heal"],
        ["MO_Spell_Metal_FieldWeld"] = ["Heal"],
        ["MO_Spell_Metal_Jumpstart"] = ["MechPower"],
        ["MO_Spell_Mana_ManaTransfer"] = ["ManaFlow"],
        ["MO_Spell_Sound_MusesGift"] = ["Inspire"],
        ["MO_Spell_Blood_Vitalize"] = ["MO_Blood_Vigour"],
        ["MO_Spell_Light_Blessing"] = ["MO_Light_Blessed"],
        ["MO_Spell_Mana_ManaArmor"] = ["MO_Mana_Armored"],
        ["MO_Spell_Mana_Empower"] = ["MO_Mana_Empowered"],
        ["MO_Spell_Time_Quicken"] = ["MO_Time_Quickened"],
        ["MO_Spell_Wind_Tailwind"] = ["MO_Wind_Tailwind"],
        ["MO_Spell_Dark_Nightcloak"] = ["MO_Dark_Nightcloaked"],
        ["MO_Spell_Ice_IceMirror"] = ["MO_Ice_IceMirror"],
        ["MO_Spell_Metal_Aegis"] = ["MO_Metal_Aegis"],
        ["MO_Spell_Metal_IronShell"] = ["MO_Mech_Shelled"],
        ["MO_Spell_Love_NeverAlone"] = ["MO_Love_NeverAlone"],
        ["MO_Spell_Time_SecondChance"] = ["MO_Time_SecondChance"],
        ["MO_Spell_Water_AquaVeil"] = ["MO_Water_AquaVeil"],
    };

    private static object Field(object obj, string name) =>
        AccessTools.Field(obj.GetType(), name).GetValue(obj);

    internal static bool IsSupport(Def spell)
    {
        if (!Profiles.TryGetValue(spell.defName, out var profile)) return false;
        var cast = Field(spell, "cast");
        if (cast == null || Field(cast, "aim").ToString() != "Thing" || Field(cast, "who").ToString() != "Allies" ||
            Field(cast, "melee") is not false || Field(cast, "landing") is not false ||
            Field(cast, "channel") is not 0f || Field(cast, "detect") is not 0f ||
            Field(cast, "effects") is not IList effects || effects.Count != profile.Length) return false;
        for (int i = 0; i < profile.Length; i++)
            if (!Matches(effects[i], profile[i], spell.GetType().Assembly)) return false;
        return true;
    }

    private static bool Matches(object effect, string expected, Assembly mana)
    {
        string kind = expected.StartsWith("MO_", StringComparison.Ordinal) ? "Hediff" : expected;
        if (effect == null || effect.GetType() != mana.GetType("ManaOdyssey.SpellEffect_" + kind) ||
            Field(effect, "at").ToString() != "Target") return false;
        switch (kind)
        {
            case "Heal":
                if (Field(effect, "radius") is not 0f || Field(effect, "casterCost") is not 0f ||
                    Field(effect, "enemies") is not false || Field(effect, "amount") is not > 0f ||
                    Field(effect, "bloodLoss") is not >= 0f) return false;
                if (Field(effect, "cure") is IList cures)
                    foreach (HediffDef cure in cures)
                        if (cure?.defName is not ("FoodPoisoning" or "ToxicBuildup" or "ToxGasExposure" or "Scaria")) return false;
                return true;
            case "Zone":
                return Field(effect, "hediff") is HediffDef { defName: "MO_Water_Soaked" } &&
                    Field(effect, "bound") is false && Field(effect, "damage") is 0f &&
                    Field(effect, "damageDef") == null && Field(effect, "extinguish") is true;
            case "Hediff":
                return Field(effect, "radius") is 0f && Field(effect, "duration") is > 0f &&
                    Field(effect, "hediff") is HediffDef h && h.defName == expected && !h.isBad;
            case "ManaFlow": return Field(effect, "drain") is false && Field(effect, "amount") is > 0f;
            case "MechPower": return Field(effect, "energy") is > 0f;
            case "Feed": return Field(effect, "radius") is 0f && Field(effect, "nutrition") is > 0f;
            case "Inspire": return true;
            default: return false;
        }
    }
}
