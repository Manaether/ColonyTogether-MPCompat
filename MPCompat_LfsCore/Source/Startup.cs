using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsCore
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.core";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Core";
        private const string Prefix = "UIRethemed";

        private static readonly FieldInfo skillPawnField = AccessTools.Field(typeof(SkillRecord), "pawn");
        private static readonly FieldInfo needPawnField = AccessTools.Field(typeof(Need), "pawn");
        private static readonly FieldInfo healthPawnField = AccessTools.Field(typeof(Pawn_HealthTracker), "pawn");

        static Startup()
        {
            if (!Multiplayer.Available)
                return;

            if (AccessTools.TypeByName("UIRethemed.Core.ThemedPopup") == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            var registered = new HashSet<Type>();
            int count = 0;

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try
                {
                    name = assembly.GetName().Name;
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrEmpty(name) || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (Type type in GetTypesSafely(assembly))
                {
                    if (type == null || type.IsAbstract || type.IsGenericTypeDefinition)
                        continue;

                    if (!typeof(Window).IsAssignableFrom(type) || typeof(MainTabWindow).IsAssignableFrom(type))
                        continue;

                    if (!registered.Add(type))
                        continue;

                    string result = Multiplayer.RegisterWindowRule(type, "local");
                    if (!string.IsNullOrEmpty(result) && result.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warning($"[MPCompat_LfsCore] Failed to register local window rule for {type.FullName}: {result}");
                    }
                    else
                    {
                        count++;
                    }
                }
            }

            bool hoverPatched = PatchHoverCardRequest();
            Log.Message($"[MPCompat_LfsCore] Registered {count} UIRethemed popup/window types as local. HoverCard key stabilizer: {(hoverPatched ? "installed" : "not found")}.");
        }

        private static bool PatchHoverCardRequest()
        {
            Type hoverCardType = AccessTools.TypeByName("UIRethemed.Core.HoverCard");
            if (hoverCardType == null)
                return false;

            MethodInfo requestMethod = AccessTools.GetDeclaredMethods(hoverCardType)
                .FirstOrDefault(m => m.Name == "Request" && m.GetParameters().Length == 2);
            if (requestMethod == null)
                return false;

            var harmony = new Harmony(HarmonyId);
            harmony.Patch(requestMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(HoverCard_Request_Prefix)));
            return true;
        }

        private static void HoverCard_Request_Prefix(ref object key)
        {
            if (key == null || !Multiplayer.InSession || Multiplayer.IsHost)
                return;

            key = StabilizeHoverKey(key);
        }

        private static object StabilizeHoverKey(object key)
        {
            if (key == null)
                return null;

            switch (key)
            {
                case SkillRecord skill:
                    return ("mp_skill", (skillPawnField?.GetValue(skill) as Pawn)?.thingIDNumber ?? 0, skill.def);
                case Trait trait:
                    return ("mp_trait", trait.pawn?.thingIDNumber ?? 0, trait.def, trait.Degree);
                case Ability ability:
                    return ("mp_ability", ability.pawn?.thingIDNumber ?? 0, ability.Id, ability.def);
                case Hediff hediff:
                    return ("mp_hediff", hediff.pawn?.thingIDNumber ?? 0, hediff.loadID, hediff.def, hediff.Part?.Index ?? -1);
                case Pawn_HealthTracker health:
                    return ("mp_health", (healthPawnField?.GetValue(health) as Pawn)?.thingIDNumber ?? 0);
                case Need need:
                    return ("mp_need", (needPawnField?.GetValue(need) as Pawn)?.thingIDNumber ?? 0, need.def);
                case Thought thought:
                    return ("mp_thought", thought.pawn?.thingIDNumber ?? 0, thought.def, thought.sourcePrecept?.Id ?? -1, (thought as Thought_Memory)?.otherPawn?.thingIDNumber ?? 0);
                case Bill bill:
                    return ("mp_bill", bill.GetUniqueLoadID(), bill.recipe);
                case LogEntry log:
                    return ("mp_log", log.GetUniqueLoadID());
                case ITuple tuple:
                    return StabilizeTuple(tuple);
                default:
                    return key;
            }
        }

        private static object StabilizeTuple(ITuple tuple)
        {
            switch (tuple.Length)
            {
                case 2:
                {
                    object a = tuple[0];
                    object b = tuple[1];
                    object sa = StabilizeHoverKey(a);
                    object sb = StabilizeHoverKey(b);
                    return ReferenceEquals(a, sa) && ReferenceEquals(b, sb) ? tuple : (sa, sb);
                }
                case 3:
                {
                    object a = tuple[0];
                    object b = tuple[1];
                    object c = tuple[2];
                    object sa = StabilizeHoverKey(a);
                    object sb = StabilizeHoverKey(b);
                    object sc = StabilizeHoverKey(c);
                    return ReferenceEquals(a, sa) && ReferenceEquals(b, sb) && ReferenceEquals(c, sc) ? tuple : (sa, sb, sc);
                }
                case 4:
                {
                    object a = tuple[0];
                    object b = tuple[1];
                    object c = tuple[2];
                    object d = tuple[3];
                    object sa = StabilizeHoverKey(a);
                    object sb = StabilizeHoverKey(b);
                    object sc = StabilizeHoverKey(c);
                    object sd = StabilizeHoverKey(d);
                    return ReferenceEquals(a, sa) && ReferenceEquals(b, sb) && ReferenceEquals(c, sc) && ReferenceEquals(d, sd) ? tuple : (sa, sb, sc, sd);
                }
                default:
                    return tuple;
            }
        }

        private static IEnumerable<Type> GetTypesSafely(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(t => t != null);
            }
            catch
            {
                return Array.Empty<Type>();
            }
        }
    }
}
