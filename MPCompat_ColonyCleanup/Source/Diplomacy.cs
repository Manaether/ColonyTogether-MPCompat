using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ColonyCleanup;

internal static class Diplomacy
{
    private static FieldInfo sitesField;
    private static FieldInfo retiredField;
    private static FieldInfo siteIdField;
    private static FieldInfo factionIdField;
    private static MethodInfo rulesGetter;
    private static MethodInfo commandTargetGetter;
    private static MethodInfo changedError;

    internal static void Install(Harmony harmony, Assembly core)
    {
        Type Ct(string name) => core.GetType("ColonyTogether." + name, throwOnError: true);

        sitesField = AccessTools.Field(Ct("SettlementData"), "Sites");
        var record = sitesField.FieldType.GetGenericArguments()[0];
        retiredField = AccessTools.Field(record, "Retired");
        siteIdField = AccessTools.Field(record, "Id");
        factionIdField = AccessTools.Field(record, "FactionId");
        rulesGetter = AccessTools.PropertyGetter(Ct("OwnershipContext"), "Rules");
        commandTargetGetter = AccessTools.PropertyGetter(Ct("Command"), "X");
        var war = Ct("ColonyWar");
        changedError = AccessTools.Method(war, "Changed", Type.EmptyTypes);
        if (retiredField?.FieldType != typeof(bool) || siteIdField?.FieldType != typeof(int)
            || factionIdField?.FieldType != typeof(int) || rulesGetter?.ReturnType != sitesField.DeclaringType
            || commandTargetGetter?.ReturnType != typeof(int) || changedError == null
            || !typeof(Exception).IsAssignableFrom(changedError.ReturnType))
            throw new MissingMemberException("Unexpected diplomacy bindings");

        Patch(harmony, Ct("DiplomacyWindow"), "Draw", transpiler: nameof(FilterDiplomacyRows));
        Patch(harmony, Ct("DiplomacyWindow"), "Open", prefix: nameof(OpenPrefix), arguments: new[] { typeof(int) });
        Patch(harmony, war, "Steps", prefix: nameof(StepsPrefix));
        Patch(harmony, war, "Take", prefix: nameof(OpenPrefix));
        Patch(harmony, war, "Order", prefix: nameof(OrderPrefix));
        Patch(harmony, typeof(FactionUIUtility), "DoWindowContents", transpiler: nameof(FilterFactionRows));
        Patch(harmony, typeof(FactionUIUtility), "DrawFactionRow", transpiler: nameof(FilterFactionRows));

        var lfs = AccessTools.TypeByName("UIRethemed.Factions.FactionData");
        if (lfs != null)
            Patch(harmony, lfs, "Listed", prefix: nameof(ListedPrefix), arguments: new[] { typeof(Faction) });
    }

    private static void Patch(Harmony harmony, Type type, string name, string prefix = null,
        string transpiler = null, Type[] arguments = null)
    {
        HarmonyMethod Hook(string method) => method == null ? null : new HarmonyMethod(typeof(Diplomacy), method);

        try
        {
            var target = AccessTools.DeclaredMethod(type, name, arguments)
                ?? throw new MissingMethodException(type.FullName, name);
            harmony.Patch(target, prefix: Hook(prefix), transpiler: Hook(transpiler));
        }
        catch (Exception error) when (type.Assembly != sitesField.DeclaringType.Assembly)
        {
            Log.Warning($"[MPCompat_ColonyCleanup] Could not patch {type.FullName}.{name}: {error}");
        }
    }

    private static bool IsRetiredById(object data, int id)
    {
        if (data == null || id <= 0 || sitesField.GetValue(data) is not IEnumerable sites)
            return false;

        foreach (var site in sites)
        {
            if (site != null && (int)siteIdField.GetValue(site) == id)
                return (bool)retiredField.GetValue(site);
        }
        return false;
    }

    private static object Rules() => rulesGetter.Invoke(null, null);

    private static bool OpenPrefix(int __0) =>
        !Multiplayer.InSession || !IsRetiredById(Rules(), __0);

    private static bool StepsPrefix(object __0, int __1, int __2,
        ref IEnumerable<(string Label, int Step, string Greyed)> __result)
    {
        if (!Multiplayer.InSession || (!IsRetiredById(__0, __1) && !IsRetiredById(__0, __2)))
            return true;

        __result = Array.Empty<(string, int, string)>();
        return false;
    }

    private static void OrderPrefix(object __0, int __1, object __2)
    {
        if (Multiplayer.InSession && __2 != null &&
            (IsRetiredById(__0, __1) || IsRetiredById(__0, (int)commandTargetGetter.Invoke(__2, null))))
        {
            throw (Exception)changedError.Invoke(null, null);
        }
    }

    private static List<T> ActiveSites<T>(List<T> sites)
    {
        return !Multiplayer.InSession || sites == null
            ? sites
            : sites.Where(site => site != null && !(bool)retiredField.GetValue(site)).ToList();
    }

    private static IEnumerable<CodeInstruction> FilterDiplomacyRows(IEnumerable<CodeInstruction> instructions)
    {
        var record = sitesField.FieldType.GetGenericArguments()[0];
        var filter = AccessTools.Method(typeof(Diplomacy), nameof(ActiveSites)).MakeGenericMethod(record);
        return FilterAfter(instructions, sitesField, filter);
    }

    private static IEnumerable<CodeInstruction> FilterFactionRows(IEnumerable<CodeInstruction> instructions)
    {
        var getter = AccessTools.PropertyGetter(typeof(FactionManager), nameof(FactionManager.AllFactionsInViewOrder));
        var filter = AccessTools.Method(typeof(Diplomacy), nameof(ActiveFactions));
        return FilterAfter(instructions, getter, filter);
    }

    private static IEnumerable<CodeInstruction> FilterAfter(IEnumerable<CodeInstruction> instructions,
        MemberInfo source, MethodInfo filter)
    {
        var matched = false;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (Equals(instruction.operand, source))
            {
                yield return new CodeInstruction(OpCodes.Call, filter);
                matched = true;
            }
        }

        if (!matched)
            throw new InvalidOperationException($"Could not find the diplomacy list source {source}.");
    }

    private static HashSet<int> RetiredFactions()
    {
        var retired = new HashSet<int>();
        var data = Rules();
        if (data == null || sitesField.GetValue(data) is not IEnumerable sites)
            return retired;

        var active = new HashSet<int>();
        foreach (var site in sites)
        {
            if (site == null)
                continue;
            var id = (int)factionIdField.GetValue(site);
            if (id < 0)
                continue;
            if ((bool)retiredField.GetValue(site))
                retired.Add(id);
            else
                active.Add(id);
        }

        retired.ExceptWith(active);
        return retired;
    }

    private static IEnumerable<Faction> ActiveFactions(IEnumerable<Faction> factions)
    {
        if (!Multiplayer.InSession)
            return factions;

        var retired = RetiredFactions();
        return retired.Count == 0 ? factions : factions.Where(faction => !retired.Contains(faction.loadID));
    }

    private static bool ListedPrefix(Faction __0, ref bool __result)
    {
        if (!Multiplayer.InSession || __0 == null || !IsRetiredFaction(__0.loadID))
            return true;

        __result = false;
        return false;
    }

    private static bool IsRetiredFaction(int id)
    {
        var data = Rules();
        if (id < 0 || data == null || sitesField.GetValue(data) is not IEnumerable sites)
            return false;

        var retired = false;
        foreach (var site in sites)
        {
            if (site == null || (int)factionIdField.GetValue(site) != id)
                continue;
            if (!(bool)retiredField.GetValue(site))
                return false;
            retired = true;
        }

        return retired;
    }
}
