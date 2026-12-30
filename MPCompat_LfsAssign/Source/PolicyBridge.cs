using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsAssign
{
    internal static class PolicyBridge
    {
        private const string CtAssemblyName = "ColonyTogether.Prototype";

        private static Func<bool> enabledGetter;
        private static Func<string, int, int, bool> visibleFunc;
        private static Func<int> actingGetter;
        private static Func<Pawn, int> ownerFunc;
        private static Func<string, Policy> currentDefaultFunc;

        internal static int Acting => actingGetter();

        public static bool HasBridge => enabledGetter != null && visibleFunc != null && actingGetter != null;

        public static bool IsFilteringActive => HasBridge && Multiplayer.InSession && enabledGetter();

        public static void Init()
        {
            enabledGetter = null;
            visibleFunc = null;
            actingGetter = null;
            ownerFunc = null;
            currentDefaultFunc = null;

            Assembly ctAssembly = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (string.Equals(asm.GetName().Name, CtAssemblyName, StringComparison.Ordinal))
                    {
                        ctAssembly = asm;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (ctAssembly == null)
                return;

            MPCompat.Shared.LfsPolicyLists.Bind(ctAssembly);
            Type visibilityType = ctAssembly.GetType("ColonyTogether.ColonyPolicyVisibility", throwOnError: false);
            Type policiesType = ctAssembly.GetType("ColonyTogether.ColonyPolicies", throwOnError: false);
            if (visibilityType == null || policiesType == null)
                return;

            MethodInfo enabledMethod = visibilityType.GetProperty("Enabled", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetGetMethod(true);
            if (enabledMethod != null && enabledMethod.ReturnType == typeof(bool))
            {
                enabledGetter = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), enabledMethod);
            }

            MethodInfo visibleMethod = visibilityType.GetMethod(
                "Visible",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(int), typeof(int) },
                null);
            if (visibleMethod != null && visibleMethod.ReturnType == typeof(bool))
            {
                visibleFunc = (Func<string, int, int, bool>)Delegate.CreateDelegate(typeof(Func<string, int, int, bool>), visibleMethod);
            }

            MethodInfo actingMethod = policiesType.GetProperty("Acting", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetGetMethod(true);
            if (actingMethod != null && actingMethod.ReturnType == typeof(int))
            {
                actingGetter = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), actingMethod);
            }

            MethodInfo ownerMethod = policiesType.GetMethod(
                "Owner",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Pawn) },
                null);
            if (ownerMethod != null && ownerMethod.ReturnType == typeof(int))
            {
                ownerFunc = (Func<Pawn, int>)Delegate.CreateDelegate(typeof(Func<Pawn, int>), ownerMethod);
            }

            MethodInfo defaultMethod = policiesType.GetMethod(
                "CurrentDefault",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string) },
                null);
            if (defaultMethod != null && typeof(Policy).IsAssignableFrom(defaultMethod.ReturnType))
            {
                currentDefaultFunc = (Func<string, Policy>)Delegate.CreateDelegate(typeof(Func<string, Policy>), defaultMethod);
            }
        }

        public static List<T> FilterPolicies<T>(IEnumerable<T> source, string kind, Pawn pawn = null, Policy keepCurrent = null) where T : Policy
        {
            if (source == null)
                return new List<T>();

            if (!IsFilteringActive || string.IsNullOrEmpty(kind))
                return source is List<T> list ? list : source.ToList();

            int colony = actingGetter();
            if (pawn != null && ownerFunc != null && ownerFunc(pawn) != colony) keepCurrent = null;
            return MPCompat.Shared.LfsPolicyLists.Filter(source, kind, colony, visibleFunc,
                currentDefaultFunc?.Invoke(kind), keepCurrent);
        }
    }
}
