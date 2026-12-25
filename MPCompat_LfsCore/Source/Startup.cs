using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsCore
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Core";
        private const string Prefix = "UIRethemed";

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

            Log.Message($"[MPCompat_LfsCore] Registered {count} UIRethemed popup/window types as local.");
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
