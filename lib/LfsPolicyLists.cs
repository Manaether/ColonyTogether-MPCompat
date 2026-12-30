using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat.Shared;

// Compiled into each independent LFS add-on. Never edit CT's settings, policy
// book, or RimWorld's policy databases. IDs are local to a policy kind.
internal static class LfsPolicyLists
{
    private static Func<object> current;
    private static FieldInfo book, templates;

    internal static void Bind(Assembly ct)
    {
        var game = ct.GetType("ColonyTogether.ColonyPolicyGame");
        if (game == null) return;
        current = AccessTools.PropertyGetter(game, "Current")?.CreateDelegate<Func<object>>();
        book = AccessTools.Field(game, "Book");
        templates = book == null ? null : AccessTools.Field(book.FieldType, "Templates");
    }

    private static Dictionary<(int Colony, string Kind, int Source), int> Templates()
    {
        var game = current?.Invoke();
        var value = game == null ? null : book?.GetValue(game);
        return value == null ? null : templates?.GetValue(value) as Dictionary<(int, string, int), int>;
    }

    internal static List<T> Filter<T>(IEnumerable<T> source, string kind, int colony,
        Func<string, int, int, bool> visible, Policy currentDefault, Policy keep) where T : Policy
    {
        var result = new List<T>();
        var links = Templates();
        if (links == null || links.Count == 0 || colony <= 0)
        {
            foreach (T policy in source)
                if (policy != null && visible(kind, policy.id, colony)) result.Add(policy);
            return result;
        }

        // CT deliberately allows ownerless records. Some are originals, some are
        // old template copies whose colony no longer has a settings entry.
        var otherCopies = new HashSet<int>();
        foreach (var pair in links)
            if (pair.Key.Colony != colony && pair.Key.Kind == kind) otherCopies.Add(pair.Value);

        var available = new HashSet<int>();
        foreach (T policy in source)
        {
            if (policy == null || !visible(kind, policy.id, colony)) continue;
            // Group zero sees only unowned policies. An explicit current owner
            // takes precedence over a historical template association.
            if (otherCopies.Contains(policy.id) && visible(kind, policy.id, 0)) continue;
            available.Add(policy.id);
            result.Add(policy);
        }

        // Keep shared/custom entries, including a template with no usable local
        // replacement. Never use a matching label or an ID range as ownership.
        result.RemoveAll(p => !ReferenceEquals(p, keep) && !ReferenceEquals(p, currentDefault) &&
            links.TryGetValue((colony, kind, p.id), out int copy) && available.Contains(copy) &&
            visible(kind, p.id, 0));
        return result;
    }

    internal static bool IsFoodSource(object operand, MethodInfo vanilla) =>
        Equals(operand, vanilla) || (operand is MethodInfo m && m.IsStatic &&
            m.DeclaringType?.FullName == "ColonyTogether.ColonyModPolicyLists" &&
            m.Name == "Food" && m.ReturnType == typeof(List<FoodPolicy>) &&
            m.GetParameters() is [{ ParameterType: var type }] && type == typeof(FoodRestrictionDatabase));
}
