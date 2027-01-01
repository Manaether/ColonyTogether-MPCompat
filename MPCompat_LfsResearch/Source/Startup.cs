using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsResearch
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.research";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.Research";

        private enum QueueOp
        {
            Add = 1,
            PutFirst = 2,
            ResearchNow = 3,
            Remove = 4,
            MoveTo = 5,
            Move = 6,
            Reorder = 7,
            Clear = 8,
            Start = 9,
            Stop = 10,
            DevFinish = 11,
            DevResearch = 12,
            DevApplyTechprint = 13
        }

        private static readonly string[] LocalWindows =
        {
            "UIRethemed.Research.CategoriesWindow",
            "UIRethemed.Research.CategoryWindow",
            "UIRethemed.Research.ResearchFinishedWindow",
            "UIRethemed.Research.TabGroupWindow",
            "UIRethemed.Research.TabNameWindow",
            "UIRethemed.Research.TabsWindow"
        };

        internal static Type ResearchQueueType;
        internal static Type QueueLineType;
        internal static FieldInfo QueueProjectsField;
        internal static FieldInfo QueueOthersField;
        internal static FieldInfo QueueFinishedField;
        internal static FieldInfo QueueLineKeyField;
        internal static FieldInfo QueueLineProjectsField;

        private static PropertyInfo queueOfProp;
        private static MethodInfo queueTickMethod;
        private static MethodInfo setDirtyMethod;
        private static MethodInfo qaAdd, qaPutFirst, qaResearchNow, qaRemove;
        private static MethodInfo qaMoveTo, qaMove, qaReorder, qaClear;
        private static MethodInfo qaStart, qaStop, qaDevFinish, qaDevResearch, qaDevApplyTechprint;

        private const int QueueActionVersion = 2;
        private static string queueActionId;

        [ThreadStatic]
        private static bool tickingColonies;

        [ThreadStatic]
        private static bool resolvingOf;

        [ThreadStatic]
        private static bool executingHostAction;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            ResearchQueueType = AccessTools.TypeByName("UIRethemed.Research.ResearchQueue");
            QueueLineType = AccessTools.TypeByName("UIRethemed.Research.QueueLine");
            Type mpCompatType = AccessTools.TypeByName("UIRethemed.Research.MultiplayerCompat");
            Type queueActionsType = AccessTools.TypeByName("UIRethemed.Research.QueueActions");
            Type researchDataType = AccessTools.TypeByName("UIRethemed.Research.ResearchData");

            if (ResearchQueueType == null || QueueLineType == null || queueActionsType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            foreach (string typeName in LocalWindows)
            {
                Type type = AccessTools.TypeByName(typeName);
                if (type == null || type.IsAbstract || !typeof(Window).IsAssignableFrom(type))
                    continue;

                string res = Multiplayer.RegisterWindowRule(type, "local");
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning($"[MPCompat_LfsResearch] Failed to register local window rule for {typeName}: {res}");
                }
            }

            QueueProjectsField = AccessTools.Field(ResearchQueueType, "projects");
            QueueOthersField = AccessTools.Field(ResearchQueueType, "others");
            QueueFinishedField = AccessTools.Field(ResearchQueueType, "finished");
            QueueLineKeyField = AccessTools.Field(QueueLineType, "key");
            QueueLineProjectsField = AccessTools.Field(QueueLineType, "projects");

            queueOfProp = AccessTools.Property(ResearchQueueType, "Of");
            queueTickMethod = AccessTools.Method(ResearchQueueType, "GameComponentTick", Type.EmptyTypes);
            setDirtyMethod = researchDataType != null ? AccessTools.Method(researchDataType, "SetDirty", Type.EmptyTypes) : null;

            qaAdd = AccessTools.Method(queueActionsType, "Add", new[] { typeof(ResearchProjectDef) });
            qaPutFirst = AccessTools.Method(queueActionsType, "PutFirst", new[] { typeof(ResearchProjectDef) });
            qaResearchNow = AccessTools.Method(queueActionsType, "ResearchNow", new[] { typeof(ResearchProjectDef) });
            qaRemove = AccessTools.Method(queueActionsType, "Remove", new[] { typeof(ResearchProjectDef) });
            qaMoveTo = AccessTools.Method(queueActionsType, "MoveTo", new[] { typeof(ResearchProjectDef), typeof(int) });
            qaMove = AccessTools.Method(queueActionsType, "Move", new[] { typeof(ResearchProjectDef), typeof(int) });
            qaReorder = AccessTools.Method(queueActionsType, "Reorder", new[] { typeof(ResearchProjectDef), typeof(int) });
            qaClear = AccessTools.Method(queueActionsType, "Clear", new[] { typeof(string) });
            qaStart = AccessTools.Method(queueActionsType, "Start", new[] { typeof(ResearchProjectDef) });
            qaStop = AccessTools.Method(queueActionsType, "Stop", new[] { typeof(ResearchProjectDef) });
            qaDevFinish = AccessTools.Method(queueActionsType, "DevFinish", new[] { typeof(ResearchProjectDef) });
            qaDevResearch = AccessTools.Method(queueActionsType, "DevResearch", new[] { typeof(ResearchProjectDef) });
            qaDevApplyTechprint = AccessTools.Method(queueActionsType, "DevApplyTechprint", new[] { typeof(ResearchProjectDef) });

            if (QueueProjectsField == null || QueueOthersField == null || QueueFinishedField == null
                || QueueLineKeyField == null || QueueLineProjectsField == null
                || queueOfProp == null || queueTickMethod == null)
            {
                Log.Error("[MPCompat_LfsResearch] Expected ResearchQueue members are missing; hooks were not installed.");
                return;
            }

            queueActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(ResearchQueueAction),
                version: QueueActionVersion,
                policy: ActionPolicy.None);

            if (string.IsNullOrEmpty(queueActionId) || queueActionId.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                Log.Error("[MPCompat_LfsResearch] Failed to register ResearchQueueAction.");
                return;
            }

            var harmony = new Harmony(HarmonyId);

            MethodInfo activeGetter = mpCompatType != null ? AccessTools.PropertyGetter(mpCompatType, "Active") : null;
            if (activeGetter != null)
            {
                harmony.Patch(activeGetter, postfix: new HarmonyMethod(typeof(Startup), nameof(MultiplayerActive_Postfix)));
            }

            harmony.Patch(queueOfProp.GetGetMethod(true), postfix: new HarmonyMethod(typeof(Startup), nameof(QueueOf_Postfix)));
            harmony.Patch(queueTickMethod, prefix: new HarmonyMethod(typeof(Startup), nameof(QueueTick_Prefix)));

            var notifyPostfix = new HarmonyMethod(typeof(Startup), nameof(QueueMutated_Postfix));
            PatchIfFound(harmony, AccessTools.Method(ResearchQueueType, "Notify_Started", new[] { typeof(ResearchProjectDef) }), postfix: notifyPostfix);
            PatchIfFound(harmony, AccessTools.Method(ResearchQueueType, "Notify_Finished", new[] { typeof(ResearchProjectDef) }), postfix: notifyPostfix);
            PatchIfFound(harmony, AccessTools.Method(ResearchQueueType, "Resume", new[] { typeof(ResearchProjectDef) }), postfix: notifyPostfix);

            var hostActionPostfix = new HarmonyMethod(typeof(Startup), nameof(HostQueueAction_Postfix));
            PatchIfFound(harmony, qaAdd, prefix: First(nameof(Prefix_Add)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaPutFirst, prefix: First(nameof(Prefix_PutFirst)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaResearchNow, prefix: First(nameof(Prefix_ResearchNow)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaRemove, prefix: First(nameof(Prefix_Remove)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaMoveTo, prefix: First(nameof(Prefix_MoveTo)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaMove, prefix: First(nameof(Prefix_Move)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaReorder, prefix: First(nameof(Prefix_Reorder)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaClear, prefix: First(nameof(Prefix_Clear)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaStart, prefix: First(nameof(Prefix_Start)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaStop, prefix: First(nameof(Prefix_Stop)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaDevFinish, prefix: First(nameof(Prefix_DevFinish)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaDevResearch, prefix: First(nameof(Prefix_DevResearch)), postfix: hostActionPostfix);
            PatchIfFound(harmony, qaDevApplyTechprint, prefix: First(nameof(Prefix_DevApplyTechprint)), postfix: hostActionPostfix);

            Log.Message("[MPCompat_LfsResearch] Per-colony queues enabled with ColonyTogether research ownership (1.1.0).");
        }

        private static HarmonyMethod First(string methodName)
        {
            return new HarmonyMethod(typeof(Startup), methodName) { priority = Priority.First };
        }

        private static void PatchIfFound(Harmony harmony, MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (target != null)
            {
                harmony.Patch(target, prefix: prefix, postfix: postfix);
            }
        }

        private static void MultiplayerActive_Postfix(ref bool __result)
        {
            if (Multiplayer.InSession)
            {
                __result = true;
            }
        }

        private static void QueueOf_Postfix(ref object __result)
        {
            if (!Multiplayer.InSession || resolvingOf || __result == null || Current.Game == null)
                return;

            Faction faction = Faction.OfPlayerSilentFail;
            if (faction == null)
                return;

            LfsResearchColonyQueues store = LfsResearchColonyQueues.CurrentStore;
            if (store == null)
                return;

            resolvingOf = true;
            try
            {
                __result = store.GetQueueForColony(faction.loadID, __result);
            }
            finally
            {
                resolvingOf = false;
            }
        }

        private static bool QueueTick_Prefix(object __instance)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || tickingColonies || Current.Game == null || Find.FactionManager == null)
                return true;

            List<Faction> colonies = Find.FactionManager.AllFactionsListForReading
                .Where(f => f?.def?.isPlayer == true)
                .ToList();

            if (colonies.Count <= 1)
                return true;

            LfsResearchColonyQueues store = LfsResearchColonyQueues.CurrentStore;
            if (store == null)
                return true;

            // Capture the native owner before switching to any other colony.
            if (store.EnsurePrimaryFactionId() < 0)
                return false; // Never tick multiple colonies against the same native queue.
            int ticksGame = Find.TickManager?.TicksGame ?? 0;
            tickingColonies = true;
            try
            {
                foreach (Faction colony in colonies)
                {
                    using (Multiplayer.ColonyScope(colony))
                    {
                        if (!ResearchOwnership.MatchesManager(colony)) continue;
                        object q = store.GetQueueForColony(colony.loadID, __instance);
                        LfsResearchColonyQueues.ReadCounts(q, out int projBefore, out int finBefore);
                        queueTickMethod.Invoke(q, null);
                        LfsResearchColonyQueues.ReadCounts(q, out int projAfter, out int finAfter);

                        if (projBefore != projAfter || finBefore != finAfter || (ticksGame % 2500 == 0))
                        {
                            store.CaptureFromLive(colony.loadID, q);
                            if (ReferenceEquals(q, __instance) && (projBefore != projAfter || finBefore != finAfter))
                            {
                                Multiplayer.SendNow(__instance);
                            }
                        }
                    }
                }
            }
            finally
            {
                tickingColonies = false;
            }

            return false;
        }

        private static void QueueMutated_Postfix(object __instance)
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || executingHostAction)
                return;

            CaptureAndSendCurrent(__instance);
        }

        private static void HostQueueAction_Postfix()
        {
            if (!Multiplayer.InSession || !Multiplayer.IsHost || executingHostAction)
                return;

            object current = queueOfProp?.GetValue(null, null);
            CaptureAndSendCurrent(current);
        }

        private static void CaptureAndSendCurrent(object queue)
        {
            if (queue == null || Current.Game == null)
                return;

            Faction faction = Faction.OfPlayerSilentFail;
            if (faction == null)
                return;

            LfsResearchColonyQueues store = LfsResearchColonyQueues.CurrentStore;
            if (store == null || store.EnsurePrimaryFactionId() < 0 ||
                !ResearchOwnership.MatchesManager(faction)) return;
            GameComponent nativeComp = Current.Game.GetComponent(ResearchQueueType);
            if (!ReferenceEquals(queue, store.GetQueueForColony(faction.loadID, nativeComp))) return;
            store.CaptureFromLive(faction.loadID, queue);

            if (nativeComp != null && ReferenceEquals(nativeComp, queue))
            {
                Multiplayer.SendNow(nativeComp);
            }
        }

        private static bool CanUseDevResearch(int player)
        {
            // API v11 has no per-player cheat query. Check the same rule as native commands.
            Type bridge = AccessTools.TypeByName("ColonyTogether.Bridge");
            object host = bridge == null ? null : AccessTools.Field(bridge, "Host")?.GetValue(null);
            if (host == null)
                return false;

            var members = AccessTools.Property(host.GetType(), "Members")?.GetValue(host) as System.Collections.IEnumerable;
            Type access = AccessTools.TypeByName("ColonyTogether.CheatAccess");
            if (members == null || access == null)
                return false;

            foreach (object member in members)
            {
                if (member == null || !Equals(AccessTools.Field(member.GetType(), "Id")?.GetValue(member), player))
                    continue;

                MethodInfo allowed = AccessTools.Method(access, "Allowed", new[] {
                    host.GetType(), member.GetType(), typeof(Map), typeof(IntVec3?), typeof(IEnumerable<Thing>) });
                return allowed?.Invoke(null, new object[] { host, member, null, null, Array.Empty<Thing>() }) is true;
            }
            return false;
        }

        private static void ResearchQueueAction(int opInt, string defOrKey, int arg, int expectedGroup, int expectedFaction)
        {
            if (!Enum.IsDefined(typeof(QueueOp), opInt))
                throw new InvalidOperationException("Invalid research queue operation.");

            var op = (QueueOp)opInt;
            int playerSlot = Multiplayer.CurrentPlayer;
            MpPlayer caller = Multiplayer.Player(playerSlot);
            if (!Multiplayer.InSession || !Multiplayer.IsHost || caller == null || !caller.Connected || caller.IsSpectator)
                throw new InvalidOperationException("A participating player is required to modify research queues.");

            // ColonyTogether enters the caller's faction before invoking the action.
            // The assignment may have changed since the guest clicked.
            Faction colony = Faction.OfPlayerSilentFail;
            if (caller.Colony != expectedGroup || colony == null || colony.loadID != expectedFaction)
                throw new InvalidOperationException("Your colony assignment changed before this research request arrived.");
            if (!ResearchOwnership.Assigned(caller, colony))
                throw new InvalidOperationException("Research requires an active assignment to this colony.");

            if (op == QueueOp.DevFinish || op == QueueOp.DevResearch || op == QueueOp.DevApplyTechprint)
            {
                if (!Prefs.DevMode || !CanUseDevResearch(playerSlot))
                    throw new InvalidOperationException("Developer research requires Dev Mode and cheat permission for this colony.");
            }

            var store = LfsResearchColonyQueues.CurrentStore;
            if (store == null || store.EnsurePrimaryFactionId() < 0)
                throw new InvalidOperationException("The primary research faction is unavailable. Check the colony assignments.");

            ResearchProjectDef project = null;
            if (op != QueueOp.Clear)
            {
                project = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defOrKey);
                if (project == null)
                    throw new InvalidOperationException("Unknown research project: " + defOrKey);
            }

            bool previous = executingHostAction;
            executingHostAction = true;
            try
            {
                using (Multiplayer.ColonyScope(colony))
                {
                    if (!ResearchOwnership.MatchesManager(colony))
                        throw new InvalidOperationException("This colony’s research manager is still loading.");
                    var native = Current.Game.GetComponent(ResearchQueueType);
                    object queue = store.GetQueueForColony(colony.loadID, native);
                    if (queue == null || !ReferenceEquals(queue, queueOfProp.GetValue(null, null)))
                        throw new InvalidOperationException("The research queue does not match the selected colony.");
                    InvokeQueueOp(op, project, defOrKey ?? "", arg);
                    CaptureAndSendCurrent(queue);
                    setDirtyMethod?.Invoke(null, null);
                }
            }
            finally
            {
                executingHostAction = previous;
            }
        }

        private static void InvokeQueueOp(QueueOp op, ResearchProjectDef project, string lineKey, int arg)
        {
            switch (op)
            {
                case QueueOp.Add: qaAdd?.Invoke(null, new object[] { project }); break;
                case QueueOp.PutFirst: qaPutFirst?.Invoke(null, new object[] { project }); break;
                case QueueOp.ResearchNow: qaResearchNow?.Invoke(null, new object[] { project }); break;
                case QueueOp.Remove: qaRemove?.Invoke(null, new object[] { project }); break;
                case QueueOp.MoveTo: qaMoveTo?.Invoke(null, new object[] { project, arg }); break;
                case QueueOp.Move: qaMove?.Invoke(null, new object[] { project, arg }); break;
                case QueueOp.Reorder: qaReorder?.Invoke(null, new object[] { project, arg }); break;
                case QueueOp.Clear: qaClear?.Invoke(null, new object[] { lineKey }); break;
                case QueueOp.Start: qaStart?.Invoke(null, new object[] { project }); break;
                case QueueOp.Stop: qaStop?.Invoke(null, new object[] { project }); break;
                case QueueOp.DevFinish: qaDevFinish?.Invoke(null, new object[] { project }); break;
                case QueueOp.DevResearch: qaDevResearch?.Invoke(null, new object[] { project }); break;
                case QueueOp.DevApplyTechprint: qaDevApplyTechprint?.Invoke(null, new object[] { project }); break;
            }
        }

        private static bool InterceptProject(QueueOp op, ResearchProjectDef project, int arg = 0)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            if (project == null)
                return false;

            SendAction(op, project.defName, arg);
            return false;
        }

        private static void SendAction(QueueOp op, string defOrKey, int arg)
        {
            MpPlayer caller = Multiplayer.Player(Multiplayer.LocalPlayer);
            Faction colony = Faction.OfPlayerSilentFail;
            if (caller == null || !caller.Connected || caller.IsSpectator || caller.Colony < 0 || colony == null)
                return;

            Multiplayer.RequestAction(
                queueActionId,
                QueueActionVersion,
                new object[] { (int)op, defOrKey ?? "", arg, caller.Colony, colony.loadID },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_LfsResearch] Research queue action refused: " + reason);
                    }
                });
        }

        private static bool Prefix_Add(ResearchProjectDef project) => InterceptProject(QueueOp.Add, project);
        private static bool Prefix_PutFirst(ResearchProjectDef project) => InterceptProject(QueueOp.PutFirst, project);
        private static bool Prefix_ResearchNow(ResearchProjectDef project) => InterceptProject(QueueOp.ResearchNow, project);
        private static bool Prefix_Remove(ResearchProjectDef project) => InterceptProject(QueueOp.Remove, project);
        private static bool Prefix_MoveTo(ResearchProjectDef project, int landing) => InterceptProject(QueueOp.MoveTo, project, landing);
        private static bool Prefix_Move(ResearchProjectDef project, int step) => InterceptProject(QueueOp.Move, project, step);
        private static bool Prefix_Reorder(ResearchProjectDef project, int landing) => InterceptProject(QueueOp.Reorder, project, landing);
        private static bool Prefix_Start(ResearchProjectDef project) => InterceptProject(QueueOp.Start, project);
        private static bool Prefix_Stop(ResearchProjectDef project) => InterceptProject(QueueOp.Stop, project);
        private static bool Prefix_DevFinish(ResearchProjectDef project) => InterceptProject(QueueOp.DevFinish, project);
        private static bool Prefix_DevResearch(ResearchProjectDef project) => InterceptProject(QueueOp.DevResearch, project);
        private static bool Prefix_DevApplyTechprint(ResearchProjectDef project) => InterceptProject(QueueOp.DevApplyTechprint, project);

        private static bool Prefix_Clear(string lineKey)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            SendAction(QueueOp.Clear, lineKey ?? "", 0);
            return false;
        }
    }
}
