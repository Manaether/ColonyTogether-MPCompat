using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_DeadManSwitch
{
    internal static class DmseAndAncientCorpsSync
    {
        private static string toggleLandfillActionId;
        private static FieldInfo startLandfillField;

        public static string Install(Harmony harmony, bool hasDmse, bool hasDmseVge, bool hasAncientCorps)
        {
            string dmseVge = hasDmseVge ? InstallDmseVge(harmony) : "skipped";
            string dmse = hasDmse ? InstallDmse(harmony) : "skipped";
            string ancient = hasAncientCorps ? InstallAncientCorps(harmony) : "skipped";
            return $"dmseVge={dmseVge}, dmse={dmse}, ancientCorps={ancient}";
        }

        private static string InstallDmseVge(Harmony harmony)
        {
            int patched = 0;

            Type pdCompat = AccessTools.TypeByName("DMSE.VGE.PointDefenceCompat");
            MethodInfo isNonPlayer = pdCompat != null ? AccessTools.Method(pdCompat, "IsNonPlayerMarked") : null;
            if (isNonPlayer != null)
            {
                harmony.Patch(isNonPlayer,
                    postfix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(IsNonPlayerMarked_Postfix)));
                patched++;
            }

            Type radiusPatch = AccessTools.TypeByName("DMSE.VGE.CompPointDefence_InterceptionRadius_Patch");
            MethodInfo radiusPostfix = radiusPatch != null ? AccessTools.Method(radiusPatch, "Postfix") : null;
            if (radiusPostfix != null)
            {
                harmony.Patch(radiusPostfix,
                    prefix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(RadiusPatch_Prefix)),
                    finalizer: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(DisposeScope_Finalizer)));
                patched++;
            }

            Type startingShip = AccessTools.TypeByName("DMSE.VGE.StartingShipVGE");
            MethodInfo applyMethod = startingShip != null
                ? AccessTools.Method(startingShip, "Apply", new[] { typeof(List<Thing>) })
                : null;
            if (applyMethod != null)
            {
                harmony.Patch(applyMethod,
                    prefix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(StartingShipApply_Prefix)),
                    finalizer: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(DisposeScope_Finalizer)));
                patched++;
            }

            return $"{patched}/3";
        }

        private static void IsNonPlayerMarked_Postfix(ThingComp comp, ref bool __result)
        {
            if (Multiplayer.InSession && comp?.parent?.Faction != null && comp.parent.Faction.IsPlayer)
                __result = false;
        }

        private static void RadiusPatch_Prefix(ThingComp __0, ref IDisposable __state)
        {
            if (!Multiplayer.InSession)
                return;

            Faction faction = __0?.parent?.Faction;
            if (faction != null && faction.IsPlayer && faction != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(faction);
        }

        private static void StartingShipApply_Prefix(List<Thing> spawnedThings, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || spawnedThings == null)
                return;

            for (int i = 0; i < spawnedThings.Count; i++)
            {
                Thing t = spawnedThings[i];
                if (t == null || !t.Spawned)
                    continue;

                Faction owner = (t.Faction != null && t.Faction.IsPlayer) ? t.Faction : t.Map?.ParentFaction;
                if (owner != null && owner.IsPlayer && owner != Faction.OfPlayer)
                {
                    __state = Multiplayer.ColonyScope(owner);
                    return;
                }
            }
        }

        private static void DisposeScope_Finalizer(IDisposable __state)
        {
            __state?.Dispose();
        }

        private static string InstallDmse(Harmony harmony)
        {
            bool landfillOk = InstallLandfillSync(harmony);
            bool timelineGuard = false;
            int localFields = 0;
            bool craterHostility = false;

            Type timelineType = AccessTools.TypeByName("DMSE.ImpactTimeline");
            MethodInfo checkRollback = timelineType != null
                ? AccessTools.Method(timelineType, "CheckRollback", Type.EmptyTypes)
                : null;
            if (checkRollback != null)
            {
                harmony.Patch(checkRollback,
                    prefix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(CheckRollback_Prefix)));
                timelineGuard = true;
            }

            Type huntdownType = AccessTools.TypeByName("DMSE.ScenPart_Huntdown");
            if (huntdownType != null)
            {
                localFields += TryRegisterLocalField(huntdownType, "cachedAlertMap");
                localFields += TryRegisterLocalField(huntdownType, "alertCached");
            }

            Type craterUtil = AccessTools.TypeByName("DMSE.ImpactCraterUtility");
            MethodInfo makeHostile = craterUtil != null
                ? AccessTools.Method(craterUtil, "MakeAllFactionsHostileToPlayerFromImpact", Type.EmptyTypes)
                : null;
            if (makeHostile != null)
            {
                harmony.Patch(makeHostile,
                    postfix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(MakeAllHostile_Postfix)));
                craterHostility = true;
            }

            return $"landfill={landfillOk}, timelineGuard={timelineGuard}, huntdownLocal={localFields}, craterHostile={craterHostility}";
        }

        private static bool InstallLandfillSync(Harmony harmony)
        {
            Type landfillType = AccessTools.TypeByName("DMSE.CompLandFillable");
            if (landfillType == null)
                return false;

            startLandfillField = AccessTools.Field(landfillType, "startLandfill");
            MethodInfo getGizmos = AccessTools.Method(landfillType, "CompGetGizmosExtra", Type.EmptyTypes);
            if (startLandfillField == null || getGizmos == null)
                return false;

            toggleLandfillActionId = Multiplayer.RegisterAction(
                typeof(DmseAndAncientCorpsSync), nameof(DmseToggleLandfillAction), 1, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(toggleLandfillActionId))
                return false;

            harmony.Patch(getGizmos,
                postfix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(Landfill_GetGizmos_Postfix)));
            return true;
        }

        private static void Landfill_GetGizmos_Postfix(ThingComp __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null || __result == null)
                return;

            var wrapped = new List<Gizmo>();
            foreach (Gizmo gizmo in __result)
            {
                if (gizmo is Command_Action cmd && cmd.action != null)
                {
                    ThingComp comp = __instance;
                    cmd.action = () =>
                    {
                        Multiplayer.RequestAction(
                            toggleLandfillActionId,
                            1,
                            new object[] { comp },
                            (status, _, reason) =>
                            {
                                if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                                    Log.Warning("[MPCompat_DeadManSwitch] Landfill toggle rejected: " + reason);
                            });
                    };
                }

                wrapped.Add(gizmo);
            }

            __result = wrapped;
        }

        private static bool DmseToggleLandfillAction(ThingComp comp)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || comp?.parent == null)
                return false;

            Faction mapOwner = comp.parent.Map?.ParentFaction;
            if (comp.parent.Faction != null)
            {
                if (Multiplayer.ControlRefusal(player, comp.parent).Length > 0)
                    return false;
            }
            else if (mapOwner != null && mapOwner.IsPlayer && !PlayerControlsAnyColonistOnMap(player, comp.parent.Map))
            {
                return false;
            }

            Faction scope = comp.parent.Faction ?? mapOwner ?? Faction.OfPlayer;
            using (Multiplayer.ColonyScope(scope))
            using (Multiplayer.MessagesFor(player))
            {
                bool current = (bool)startLandfillField.GetValue(comp);
                startLandfillField.SetValue(comp, !current);
            }

            return true;
        }

        private static bool PlayerControlsAnyColonistOnMap(int player, Map map)
        {
            List<Pawn> colonists = map?.mapPawns?.FreeColonists;
            if (colonists == null)
                return false;

            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p != null && Multiplayer.ControlRefusal(player, p).Length == 0)
                    return true;
            }

            return false;
        }

        private static bool CheckRollback_Prefix()
        {
            return !Multiplayer.InSession || Multiplayer.IsHost;
        }

        private static void MakeAllHostile_Postfix()
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            List<Faction> allFactions = Find.FactionManager?.AllFactionsListForReading;
            if (allFactions == null)
                return;

            Faction defaultPlayer = Faction.OfPlayer;
            for (int i = 0; i < allFactions.Count; i++)
            {
                Faction playerFaction = allFactions[i];
                if (playerFaction == null || !playerFaction.IsPlayer || playerFaction == defaultPlayer)
                    continue;

                for (int j = 0; j < allFactions.Count; j++)
                {
                    Faction other = allFactions[j];
                    if (other == null || other == playerFaction || other.defeated)
                        continue;

                    int delta = playerFaction.GoodwillToMakeHostile(other);
                    if (delta < 0)
                        playerFaction.TryAffectGoodwillWith(other, delta, false, false, HistoryEventDefOf.AttackedSettlement, null);
                }
            }
        }

        private static string InstallAncientCorps(Harmony harmony)
        {
            int patched = 0;

            Type utilType = AccessTools.TypeByName("AncientCorps.AncientCorpsUltility");
            MethodInfo setHostile = utilType != null
                ? AccessTools.Method(utilType, "SetHostileToPlayer", new[] { typeof(Map), typeof(Pawn) })
                : null;
            if (setHostile != null)
            {
                harmony.Patch(setHostile,
                    prefix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(AncientSetHostile_Prefix)),
                    finalizer: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(DisposeScope_Finalizer)));
                patched++;
            }

            Type disableMechs = AccessTools.TypeByName("AncientCorps.CompUseEffect_DisableMechs");
            MethodInfo doEffect = disableMechs != null
                ? AccessTools.Method(disableMechs, "DoEffect", new[] { typeof(Pawn) })
                : null;
            if (doEffect != null)
            {
                harmony.Patch(doEffect,
                    prefix: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(DisableMechs_Prefix)),
                    finalizer: new HarmonyMethod(typeof(DmseAndAncientCorpsSync), nameof(DisposeScope_Finalizer)));
                patched++;
            }

            return $"{patched}/2";
        }

        private static void AncientSetHostile_Prefix(Map map, Pawn targetPawn, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            Faction colony = ResolveColonyFaction(map, targetPawn);
            if (colony != null && colony != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(colony);
        }

        private static Faction ResolveColonyFaction(Map map, Pawn targetPawn)
        {
            if (targetPawn?.Faction != null && targetPawn.Faction.IsPlayer)
                return targetPawn.Faction;

            if (map?.ParentFaction != null && map.ParentFaction.IsPlayer)
                return map.ParentFaction;

            List<Pawn> colonists = map?.mapPawns?.FreeColonists;
            if (colonists != null)
            {
                for (int i = 0; i < colonists.Count; i++)
                {
                    Faction f = colonists[i]?.Faction;
                    if (f != null && f.IsPlayer)
                        return f;
                }
            }

            return null;
        }

        private static void DisableMechs_Prefix(Pawn usedBy, ref IDisposable __state)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost)
                return;

            Faction faction = usedBy?.Faction;
            if (faction != null && faction.IsPlayer && faction != Faction.OfPlayer)
                __state = Multiplayer.ColonyScope(faction);
        }

        private static int TryRegisterLocalField(Type owner, string fieldName)
        {
            if (owner.GetField(fieldName, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return 0;

            string result = Multiplayer.RegisterLocalField(owner, fieldName);
            return Startup.IsRefused(result) ? 0 : 1;
        }
    }
}
