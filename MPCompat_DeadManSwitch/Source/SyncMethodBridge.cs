using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace MPCompat_DeadManSwitch
{
    internal static class SyncMethodBridge
    {
        private const string RwmtSyncAttrName = "Multiplayer.API.SyncMethodAttribute";

        private static string droneConfigActionId;
        private static string fortifiedPaintActionId;

        private static MethodInfo applyConfigMethod;
        private static MethodInfo requestPaintMethod;

        [ThreadStatic]
        private static bool applyingDroneConfig;

        [ThreadStatic]
        private static bool applyingPaint;

        public static string Install(Harmony harmony, Assembly exosuitAsm, Assembly fortifiedAsm)
        {
            int bridged = 0;
            int skipped = 0;

            BridgeAssembly(exosuitAsm, ref bridged, ref skipped);
            BridgeAssembly(fortifiedAsm, ref bridged, ref skipped);

            bool droneOk = InstallDroneConfigRelay(harmony);
            bool paintOk = InstallFortifiedPaintRelay(harmony);

            return $"bridgedSync={bridged}, skippedSync={skipped}, droneConfig={droneOk}, fortifiedPaint={paintOk}";
        }

        private static void BridgeAssembly(Assembly assembly, ref int bridged, ref int skipped)
        {
            if (assembly == null)
                return;

            Type[] types = GetLoadableTypes(assembly);
            foreach (Type type in types)
            {
                if (type == null || type.ContainsGenericParameters)
                    continue;

                MethodInfo[] methods;
                try
                {
                    methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                catch
                {
                    continue;
                }

                foreach (MethodInfo method in methods)
                {
                    if (!HasRwmtSyncAttribute(method))
                        continue;

                    if (!CanBridgeMethod(method))
                    {
                        skipped++;
                        continue;
                    }

                    string result = Multiplayer.RegisterSyncMethod(method, ActionPolicy.None);
                    if (Startup.IsRefused(result))
                    {
                        skipped++;
                    }
                    else
                    {
                        bridged++;
                    }
                }
            }
        }

        private static Type[] GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types ?? Array.Empty<Type>();
            }
            catch
            {
                return Array.Empty<Type>();
            }
        }

        private static bool HasRwmtSyncAttribute(MethodInfo method)
        {
            try
            {
                foreach (CustomAttributeData attr in method.CustomAttributes)
                {
                    if (attr.AttributeType.FullName == RwmtSyncAttrName)
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private static bool CanBridgeMethod(MethodInfo method)
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null)
                return false;

            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length > 16)
                return false;

            if (method.ReturnType != typeof(void) && !IsSupportedWireType(method.ReturnType, isResult: true))
                return false;

            if (!method.IsStatic && !IsWireInstanceOwner(method.DeclaringType))
                return false;

            for (int i = 0; i < parameters.Length; i++)
            {
                if (!IsSupportedWireType(parameters[i].ParameterType, isResult: false))
                    return false;
            }

            return true;
        }

        private static bool IsWireInstanceOwner(Type type)
        {
            return type != null
                && (typeof(Thing).IsAssignableFrom(type)
                    || typeof(ThingComp).IsAssignableFrom(type)
                    || typeof(MapComponent).IsAssignableFrom(type)
                    || typeof(GameComponent).IsAssignableFrom(type)
                    || typeof(WorldComponent).IsAssignableFrom(type)
                    || typeof(WorldObject).IsAssignableFrom(type)
                    || typeof(Hediff).IsAssignableFrom(type)
                    || typeof(Ability).IsAssignableFrom(type));
        }

        private static bool IsSupportedWireType(Type type, bool isResult, int depth = 0)
        {
            if (type == null || type.ContainsGenericParameters || type.IsByRef || depth > 4)
                return false;

            if ((type.IsPrimitive && typeof(IConvertible).IsAssignableFrom(type))
                || type.IsEnum
                || type == typeof(string)
                || type == typeof(IntVec3)
                || type == typeof(PlanetTile)
                || typeof(Def).IsAssignableFrom(type))
            {
                return true;
            }

            if (type.IsSZArray || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)))
            {
                if (depth >= 4)
                    return false;

                Type elementType = type.IsSZArray ? type.GetElementType() : type.GetGenericArguments()[0];
                return IsSupportedWireType(elementType, isResult, depth + 1);
            }

            if (isResult)
                return false;

            return typeof(Thing).IsAssignableFrom(type)
                || typeof(ThingComp).IsAssignableFrom(type)
                || type == typeof(Map)
                || typeof(Faction).IsAssignableFrom(type)
                || typeof(Lord).IsAssignableFrom(type)
                || typeof(Area).IsAssignableFrom(type)
                || typeof(Zone).IsAssignableFrom(type)
                || typeof(GameComponent).IsAssignableFrom(type)
                || typeof(WorldComponent).IsAssignableFrom(type)
                || typeof(MapComponent).IsAssignableFrom(type)
                || type == typeof(LocalTargetInfo)
                || type == typeof(GlobalTargetInfo)
                || typeof(WorldObject).IsAssignableFrom(type)
                || typeof(Hediff).IsAssignableFrom(type)
                || typeof(Gene).IsAssignableFrom(type)
                || typeof(Ability).IsAssignableFrom(type)
                || type == typeof(Quest)
                || type == typeof(Ideo);
        }

        private static bool InstallDroneConfigRelay(Harmony harmony)
        {
            Type droneType = AccessTools.TypeByName("Exosuit.CompExosuitDrone");
            if (droneType == null)
                return false;

            applyConfigMethod = AccessTools.Method(
                droneType,
                "ApplyConfig",
                new[] { typeof(float?), typeof(float?), typeof(bool?), typeof(float?) });
            if (applyConfigMethod == null)
                return false;

            droneConfigActionId = Multiplayer.RegisterAction(
                typeof(SyncMethodBridge),
                nameof(ExosuitDroneApplyConfigAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(droneConfigActionId))
                return false;

            harmony.Patch(applyConfigMethod,
                prefix: new HarmonyMethod(typeof(SyncMethodBridge), nameof(ApplyConfig_Prefix)));
            return true;
        }

        private static bool ApplyConfig_Prefix(ThingComp __instance, float? structure, float? fuel, bool? ammo, float? radius)
        {
            if (applyingDroneConfig || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            Multiplayer.RequestAction(
                droneConfigActionId,
                1,
                new object[]
                {
                    __instance,
                    structure.HasValue, structure ?? 0f,
                    fuel.HasValue, fuel ?? 0f,
                    ammo.HasValue, ammo ?? false,
                    radius.HasValue, radius ?? 0f
                },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Drone config rejected: " + reason);
                });
            return false;
        }

        private static bool ExosuitDroneApplyConfigAction(
            ThingComp comp,
            bool hasStruct, float structure,
            bool hasFuel, float fuel,
            bool hasAmmo, bool ammo,
            bool hasRadius, float radius)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(comp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                applyingDroneConfig = true;
                try
                {
                    applyConfigMethod.Invoke(comp, new object[]
                    {
                        hasStruct ? (float?)structure : null,
                        hasFuel ? (float?)fuel : null,
                        hasAmmo ? (bool?)ammo : null,
                        hasRadius ? (float?)radius : null
                    });
                }
                finally
                {
                    applyingDroneConfig = false;
                }
            }

            return true;
        }

        private static bool InstallFortifiedPaintRelay(Harmony harmony)
        {
            Type paintType = AccessTools.TypeByName("Fortified.CompPaintable");
            if (paintType == null)
                return false;

            requestPaintMethod = FindRequestPaintMethod(paintType);
            if (requestPaintMethod == null)
                return false;

            fortifiedPaintActionId = Multiplayer.RegisterAction(
                typeof(SyncMethodBridge),
                nameof(FortifiedRequestPaintAction),
                version: 1,
                policy: ActionPolicy.None); // Default paint can omit camo and overlay.
            if (string.IsNullOrEmpty(fortifiedPaintActionId))
                return false;

            harmony.Patch(requestPaintMethod,
                prefix: new HarmonyMethod(typeof(SyncMethodBridge), nameof(RequestPaint_Prefix)));
            return true;
        }

        private static MethodInfo FindRequestPaintMethod(Type paintType)
        {
            foreach (MethodInfo method in paintType.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name != "RequestPaint")
                    continue;

                ParameterInfo[] p = method.GetParameters();
                if (p.Length == 6
                    && p[0].ParameterType == typeof(Color)
                    && p[1].ParameterType == typeof(Color)
                    && p[2].ParameterType == typeof(Color)
                    && p[4].ParameterType == typeof(float))
                {
                    return method;
                }
            }

            return null;
        }

        private static bool RequestPaint_Prefix(
            ThingComp __instance,
            Color colorOne,
            Color colorTwo,
            Color colorThree,
            Def camo,
            float brightness,
            Def overlay)
        {
            if (applyingPaint || !Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            Multiplayer.RequestAction(
                fortifiedPaintActionId,
                1,
                new object[]
                {
                    __instance,
                    PackColor(colorOne),
                    PackColor(colorTwo),
                    PackColor(colorThree),
                    camo,
                    brightness,
                    overlay
                },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_DeadManSwitch] Paint request rejected: " + reason);
                });
            return false;
        }

        private static bool FortifiedRequestPaintAction(
            ThingComp comp,
            int c1Rgba,
            int c2Rgba,
            int c3Rgba,
            Def camo,
            float brightness,
            Def overlay)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                return false;

            using (Multiplayer.ColonyScope(comp.parent.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                applyingPaint = true;
                try
                {
                    requestPaintMethod.Invoke(comp, new object[]
                    {
                        UnpackColor(c1Rgba),
                        UnpackColor(c2Rgba),
                        UnpackColor(c3Rgba),
                        camo,
                        brightness,
                        overlay
                    });
                }
                finally
                {
                    applyingPaint = false;
                }
            }

            return true;
        }

        private static int PackColor(Color color)
        {
            Color32 c = color;
            return (c.r << 24) | (c.g << 16) | (c.b << 8) | c.a;
        }

        private static Color UnpackColor(int rgba)
        {
            byte r = (byte)((rgba >> 24) & 0xFF);
            byte g = (byte)((rgba >> 16) & 0xFF);
            byte b = (byte)((rgba >> 8) & 0xFF);
            byte a = (byte)(rgba & 0xFF);
            return new Color32(r, g, b, a);
        }
    }
}
