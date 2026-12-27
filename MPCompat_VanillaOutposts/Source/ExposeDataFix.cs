using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace MPCompat_VanillaOutposts
{
    internal static class ExposeDataFix
    {
        [ThreadStatic]
        private static int exposeDataDepth;

        [ThreadStatic]
        private static HashSet<object> pendingRecache;

        private static MethodInfo recacheMethod;

        public static string Install(Harmony harmony, Type outpostType)
        {
            MethodInfo exposeDataMethod = AccessTools.DeclaredMethod(outpostType, "ExposeData", Type.EmptyTypes);
            recacheMethod = AccessTools.Method(outpostType, "RecachePawnTraits", Type.EmptyTypes);
            MethodInfo doAllPostLoadInitsMethod = AccessTools.Method(typeof(PostLoadIniter), nameof(PostLoadIniter.DoAllPostLoadInits), Type.EmptyTypes);

            if (exposeDataMethod == null || recacheMethod == null || doAllPostLoadInitsMethod == null)
            {
                Log.Warning("[MPCompat_VanillaOutposts] ExposeDataFix skipped: required methods not found.");
                return "exposeDataFix=skipped";
            }

            harmony.Patch(
                exposeDataMethod,
                prefix: new HarmonyMethod(typeof(ExposeDataFix), nameof(ExposeData_Prefix)),
                finalizer: new HarmonyMethod(typeof(ExposeDataFix), nameof(ExposeData_Finalizer)));

            var recachePrefix = new HarmonyMethod(typeof(ExposeDataFix), nameof(RecachePawnTraits_Prefix));
            int patchedRecache = 0;

            MethodInfo baseRecache = AccessTools.DeclaredMethod(outpostType, "RecachePawnTraits", Type.EmptyTypes);
            if (baseRecache != null && !baseRecache.IsAbstract)
            {
                harmony.Patch(baseRecache, prefix: recachePrefix);
                patchedRecache++;
            }

            foreach (Type subclass in GenTypes.AllSubclasses(outpostType))
            {
                if (subclass == null || subclass.IsAbstract || subclass.IsGenericTypeDefinition)
                    continue;

                MethodInfo overrideRecache = AccessTools.DeclaredMethod(subclass, "RecachePawnTraits", Type.EmptyTypes);
                if (overrideRecache != null && !overrideRecache.IsAbstract && overrideRecache != baseRecache)
                {
                    harmony.Patch(overrideRecache, prefix: recachePrefix);
                    patchedRecache++;
                }
            }

            harmony.Patch(
                doAllPostLoadInitsMethod,
                postfix: new HarmonyMethod(typeof(ExposeDataFix), nameof(DoAllPostLoadInits_Postfix)));

            return $"exposeDataFix=ok(recache={patchedRecache})";
        }

        private static void ExposeData_Prefix()
        {
            exposeDataDepth++;
        }

        private static void ExposeData_Finalizer(object __instance)
        {
            if (exposeDataDepth > 0)
                exposeDataDepth--;

            if (Scribe.mode == LoadSaveMode.PostLoadInit && __instance != null)
            {
                if (pendingRecache == null)
                    pendingRecache = new HashSet<object>(ReferenceEqualityComparer.Instance);
                pendingRecache.Add(__instance);
            }
        }

        private static bool RecachePawnTraits_Prefix()
        {
            return exposeDataDepth <= 0;
        }

        private static void DoAllPostLoadInits_Postfix()
        {
            if (pendingRecache == null || pendingRecache.Count == 0)
                return;

            // Detach the batch before invoking mod code that may trigger another load.
            var items = pendingRecache;
            pendingRecache = null;

            foreach (object outpost in items)
            {
                if (outpost == null)
                    continue;

                try
                {
                    recacheMethod.Invoke(outpost, null);
                }
                catch (Exception ex)
                {
                    Exception inner = ex.InnerException ?? ex;
                    Log.Warning($"[MPCompat_VanillaOutposts] Deferred RecachePawnTraits failed for {outpost}: {inner.Message}");
                }
            }
        }
    }
}
