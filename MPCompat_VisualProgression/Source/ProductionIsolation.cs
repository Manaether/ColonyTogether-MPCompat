using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VisualProgression
{
    // Upstream's prefix/finalizer pairs already preserve nested state. Replace only
    // the shared backing slots, not the original product/implant/style algorithms.
    // CT's map-worker faction scopes are thread-specific; VP's markers must be too.
    public static class ProductionIsolation
    {
        public const string HarmonyId = "mpcompat.visualprogression.production";
        [ThreadStatic] public static bool MakingProducts;
        [ThreadStatic] public static bool NotFromABody;
        [ThreadStatic] public static Faction SurgeryPatientFaction;
        [ThreadStatic] public static HashSet<ThingDef> ItemsBeingMade;
        [ThreadStatic] public static HashSet<ThingDef> Implants;

        private static Dictionary<FieldInfo, FieldInfo> replacements;
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        public static MethodInfo[] Bind(Assembly visual)
        {
            var made = visual.GetType("VisualProgression.MadeItemLookHook", true);
            var job = visual.GetType("VisualProgression.JobProductLookHook", true);
            var map = new Dictionary<FieldInfo, FieldInfo>();
            void Map(Type sourceType, string source, string destination)
            {
                var old = sourceType.GetField(source, Declared);
                var next = typeof(ProductionIsolation).GetField(destination, Declared);
                if (old == null || !old.IsStatic || old.IsInitOnly || old.FieldType != next.FieldType)
                    throw new InvalidOperationException("Changed VP field: " + source);
                map.Add(old, next);
            }
            Map(made, "makingProducts", nameof(MakingProducts));
            Map(made, "notFromABody", nameof(NotFromABody));
            Map(made, "surgeryPatientFaction", nameof(SurgeryPatientFaction));
            Map(made, "implants", nameof(Implants));
            Map(job, "itemsBeingMade", nameof(ItemsBeingMade));

            var names = new HashSet<string>(StringComparer.Ordinal)
            {
                "JobProductLookHook.IsMaking", "JobProductLookHook.MarkPrefix",
                "JobProductLookHook.MarkFinalizer", "MadeItemLookHook.Implants",
                "MadeItem.Postfix"
            };
            foreach (var typeName in new[] {"DuringSurgery","DuringGathering","DuringExpandedGathering",
                "DuringProcessing","DuringMining","DuringDeepDrilling"})
            {
                names.Add(typeName + ".Prefix");
                names.Add(typeName + ".Finalizer");
            }

            // Validate every method touching these private fields in the owning types
            // and their nested helpers, including generated nested functions.
            var found = new List<MethodInfo>();
            var seenFields = new HashSet<FieldInfo>();
            IEnumerable<Type> Descend(Type t)
            {
                yield return t;
                foreach (var n in t.GetNestedTypes(Declared))
                    foreach (var nested in Descend(n)) yield return nested;
            }
            foreach (var t in Descend(made).Concat(Descend(job)))
            {
                foreach (var m in t.GetMethods(Declared))
                {
                    if (m.ContainsGenericParameters || m.IsAbstract || m.GetMethodBody() == null) continue;
                    bool touches = false;
                    foreach (var i in PatchProcessor.GetOriginalInstructions(m))
                    {
                        if (i.operand is not FieldInfo field || !map.ContainsKey(field)) continue;
                        if (i.opcode != OpCodes.Ldsfld && i.opcode != OpCodes.Stsfld && i.opcode != OpCodes.Ldsflda)
                            throw new InvalidOperationException("Unexpected field instruction: " + m);
                        touches = true;
                        seenFields.Add(field);
                    }
                    if (!touches) continue;
                    if (!names.Remove(t.Name + "." + m.Name))
                        throw new InvalidOperationException("Unexpected VP marker consumer: " + t.FullName + "." + m.Name);
                    found.Add(m);
                }
            }
            if (names.Count != 0 || seenFields.Count != map.Count)
                throw new InvalidOperationException("VP marker signature incomplete: " + string.Join(", ", names));
            replacements = map;
            return found.ToArray();
        }

        public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code)
        {
            foreach (var i in code)
            {
                if (i.operand is FieldInfo field && replacements.TryGetValue(field, out var slot))
                    i.operand = slot;
                yield return i;
            }
        }

        // Existing Harmony-generated call sites may have inlined the original
        // patch method prior to our installation. Re-emitting those wrappers after
        // detouring the VP patch helpers ensures the native caller uses the new slots.
        public static IEnumerable<CodeInstruction> RefreshWrapper(IEnumerable<CodeInstruction> code) => code;

        public static int Install(Assembly visual)
        {
            var targets = Bind(visual);
            var harmony = new Harmony(HarmonyId);
            MethodBase[] wrappers = Array.Empty<MethodBase>();
            var targetsInstalled = new List<MethodInfo>();
            var wrappersInstalled = new List<MethodBase>();
            try
            {
                var targetSet = new HashSet<MethodInfo>(targets);
                wrappers = Harmony.GetAllPatchedMethods().Where(original =>
                {
                    var patches = Harmony.GetPatchInfo(original);
                    return patches != null && patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Finalizers)
                        .Any(p => targetSet.Contains(p.PatchMethod));
                }).ToArray();
                foreach (var m in targets)
                {
                    targetsInstalled.Add(m);
                    harmony.Patch(m, transpiler: new HarmonyMethod(typeof(ProductionIsolation), nameof(Transpile)));
                }
                foreach (var wrapper in wrappers)
                {
                    wrappersInstalled.Add(wrapper);
                    harmony.Patch(wrapper, transpiler: new HarmonyMethod(typeof(ProductionIsolation), nameof(RefreshWrapper)));
                }
                return targets.Length;
            }
            catch
            {
                // Restore helper implementations before regenerating wrapper IL.
                foreach (var m in targetsInstalled)
                    harmony.Unpatch(m, HarmonyPatchType.Transpiler, HarmonyId);
                foreach (var m in wrappersInstalled)
                    harmony.Unpatch(m, HarmonyPatchType.Transpiler, HarmonyId);
                throw;
            }
        }
    }
}