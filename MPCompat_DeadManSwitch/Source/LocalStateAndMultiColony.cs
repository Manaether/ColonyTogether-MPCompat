using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_DeadManSwitch
{
    internal static class LocalStateAndMultiColony
    {
        private static FieldInfo supplyPodMapParentField;

        public static string Install(Harmony harmony)
        {
            int localComponents = 0;
            int localFields = 0;

            localComponents += TryRegisterLocalComponent("Fortified.MapComponent_MissileFx");
            localComponents += TryRegisterLocalComponent("Fortified.MapComponent_InterceptEffects");
            localComponents += TryRegisterLocalComponent("Fortified.MapComponent_TerminalImpactMarkers");
            localComponents += TryRegisterLocalComponent("DMS.GameComponent_DMSMusic");

            Type musicMapType = AccessTools.TypeByName("DMS.MapComponent_DMSMusicState");
            if (musicMapType != null)
            {
                localFields += TryRegisterLocalField(musicMapType, "facts");
                localFields += TryRegisterLocalField(musicMapType, "DebugInjection");
                localFields += TryRegisterLocalField(musicMapType, "<EncounterSong>k__BackingField");
                localFields += TryRegisterLocalStatic(musicMapType, "cachedMap");
                localFields += TryRegisterLocalStatic(musicMapType, "cachedComp");
            }

            Type musicGameType = AccessTools.TypeByName("DMS.GameComponent_DMSMusic");
            if (musicGameType != null)
            {
                localFields += TryRegisterLocalStatic(musicGameType, "cachedGame");
                localFields += TryRegisterLocalStatic(musicGameType, "cached");
            }

            bool gestationOk = PatchSecondaryGestation(harmony);
            bool weaponCaseOk = PatchWeaponCase(harmony);
            bool dormantOk = PatchCanBeDormantNpcChance(harmony);
            bool supplyPodOk = PatchSpawnSupplyPod(harmony);

            return $"localComps={localComponents}, localFields={localFields}, gestationFaction={gestationOk}, weaponCase={weaponCaseOk}, dormantNpc={dormantOk}, supplyPodOwner={supplyPodOk}";
        }

        private static int TryRegisterLocalComponent(string fullName)
        {
            Type type = AccessTools.TypeByName(fullName);
            if (type == null)
                return 0;

            string result = Multiplayer.RegisterLocalComponent(type);
            if (Startup.IsRefused(result))
                return 0;

            return 1;
        }

        private static int TryRegisterLocalField(Type owner, string fieldName)
        {
            if (owner.GetField(fieldName, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return 0;

            string result = Multiplayer.RegisterLocalField(owner, fieldName);
            return Startup.IsRefused(result) ? 0 : 1;
        }

        private static int TryRegisterLocalStatic(Type owner, string fieldName)
        {
            if (owner.GetField(fieldName, BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return 0;

            string result = Multiplayer.RegisterLocalStaticField(owner, fieldName);
            return Startup.IsRefused(result) ? 0 : 1;
        }

        private static bool PatchSecondaryGestation(Harmony harmony)
        {
            Type gestationType = AccessTools.TypeByName("DMS.Building_SecondaryGestation");
            MethodInfo spawnSetup = gestationType != null
                ? AccessTools.Method(gestationType, "SpawnSetup", new[] { typeof(Map), typeof(bool) })
                : null;
            if (spawnSetup == null)
                return false;

            harmony.Patch(spawnSetup,
                prefix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(SecondaryGestation_SpawnSetup_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DisposeScope_Finalizer)));
            return true;
        }

        private static void SecondaryGestation_SpawnSetup_Prefix(Building __instance, Map map, bool respawningAfterLoad, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || respawningAfterLoad || __instance.Faction != null)
                return;

            // Let DMS honor claimByPlayerOnSpawn in the map owner's colony.
            Faction owner = map?.ParentFaction;
            if (owner != null && owner.IsPlayer && owner != Faction.OfPlayerSilentFail)
                __state = Multiplayer.ColonyScope(owner);
        }

        private static bool PatchWeaponCase(Harmony harmony)
        {
            Type weaponCaseType = AccessTools.TypeByName("DMS.CompWeaponCase");
            MethodInfo postSpawn = weaponCaseType != null
                ? AccessTools.Method(weaponCaseType, "PostSpawnSetup", new[] { typeof(bool) })
                : null;
            if (postSpawn == null)
                return false;

            harmony.Patch(postSpawn,
                prefix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(WeaponCase_PostSpawnSetup_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DisposeScope_Finalizer)));
            return true;
        }

        private static void WeaponCase_PostSpawnSetup_Prefix(ThingComp __instance, bool respawningAfterLoad, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || respawningAfterLoad)
                return;

            Faction faction = __instance?.parent?.Faction;
            if (faction != null && faction.IsPlayer && faction != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(faction);
        }

        private static bool PatchCanBeDormantNpcChance(Harmony harmony)
        {
            Type dormantType = AccessTools.TypeByName("DMS.CompCanBeDormant_NPCChance");
            if (dormantType == null)
                return false;

            MethodInfo getAwake = AccessTools.PropertyGetter(dormantType, "Awake");
            MethodInfo ensureAwake = AccessTools.Method(dormantType, "EnsurePlayerAwakeState", Type.EmptyTypes);
            MethodInfo tryRoll = AccessTools.Method(dormantType, "TryRollNpcDormancy", Type.EmptyTypes);

            bool any = false;
            if (getAwake != null)
            {
                harmony.Patch(getAwake,
                    postfix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DormantNpc_GetAwake_Postfix)));
                any = true;
            }

            if (ensureAwake != null)
            {
                harmony.Patch(ensureAwake,
                    prefix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DormantNpc_EnsureAwake_Prefix)),
                    finalizer: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DisposeScope_Finalizer)));
                any = true;
            }

            if (tryRoll != null)
            {
                harmony.Patch(tryRoll,
                    prefix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DormantNpc_TryRoll_Prefix)));
                any = true;
            }

            return any;
        }

        private static void DormantNpc_GetAwake_Postfix(ThingComp __instance, ref bool __result)
        {
            if (Multiplayer.InSession && __instance?.parent?.Faction != null && __instance.parent.Faction.IsPlayer)
                __result = true;
        }

        private static void DormantNpc_EnsureAwake_Prefix(ThingComp __instance, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            Faction faction = __instance?.parent?.Faction;
            if (faction != null && faction.IsPlayer && faction != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(faction);
        }

        private static bool DormantNpc_TryRoll_Prefix(ThingComp __instance)
        {
            return !Multiplayer.InSession || __instance?.parent?.Faction == null || !__instance.parent.Faction.IsPlayer;
        }

        private static bool PatchSpawnSupplyPod(Harmony harmony)
        {
            Type partType = AccessTools.TypeByName("DMS.QuestPart_SpawnSupplyPod");
            if (partType == null)
                return false;

            supplyPodMapParentField = AccessTools.Field(partType, "mapParent");
            MethodInfo spawnPod = AccessTools.Method(partType, "SpawnPod", Type.EmptyTypes);
            if (supplyPodMapParentField == null || spawnPod == null)
                return false;

            harmony.Patch(spawnPod,
                prefix: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(SpawnSupplyPod_Prefix)),
                finalizer: new HarmonyMethod(typeof(LocalStateAndMultiColony), nameof(DisposeScope_Finalizer)));
            return true;
        }

        private static void SpawnSupplyPod_Prefix(object __instance, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || __instance == null)
                return;

            var mp = supplyPodMapParentField?.GetValue(__instance) as MapParent;
            Map targetMap = mp?.Map ?? Find.AnyPlayerHomeMap;
            Faction owner = targetMap?.ParentFaction;
            if (owner != null && owner.IsPlayer && owner != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(owner);
        }

        private static void DisposeScope_Finalizer(IDisposable __state)
        {
            __state?.Dispose();
        }
    }
}
