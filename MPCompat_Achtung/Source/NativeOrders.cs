using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Achtung
{
    // Achtung's own multiplayer flag belongs to the Zetrith API. Opt into individual
    // branches only. Enabling it globally would also start a second work tick loop.
    internal static class NativeOrders
    {
        private static MethodInfo active, thorough, portal, isEnterable;
        private static Type workType, portalType;
        private static string thoroughId, portalId;

        internal static void Install(Harmony harmony)
        {
            Type support = AccessTools.TypeByName("AchtungMod.MultiplayerSupport");
            if (support == null)
                return;
            active = AccessTools.PropertyGetter(support, "IsActive");
            if (active == null)
                return;

            // The native save branch includes started and cancelled. AllForcedJobs
            // and the periodic break check use stable pawn order in this branch.
            var branch = new HarmonyMethod(typeof(NativeOrders), nameof(EnableBranch));
            foreach (string target in new[] {
                "AchtungMod.ForcedJob:ExposeData", "AchtungMod.ForcedWork:AllForcedJobs",
                "AchtungMod.ForcedWork:WorldComponentTick" })
            {
                MethodInfo method = AccessTools.Method(target);
                if (method != null)
                    harmony.Patch(method, transpiler: branch);
            }

            thorough = AccessTools.Method(support, "StartThoroughWork");
            portal = AccessTools.Method(support, "EnterPortal");
            workType = AccessTools.TypeByName("AchtungMod.ThoroughWorkType");
            portalType = portal?.GetParameters().ElementAtOrDefault(1)?.ParameterType;
            isEnterable = portalType == null ? null : AccessTools.Method(portalType, "IsEnterable", new[] { typeof(string).MakeByRefType() });
            if (workType == null || !workType.IsEnum || thorough == null || portalType == null
                || !typeof(Thing).IsAssignableFrom(portalType) || isEnterable?.ReturnType != typeof(bool))
            {
                Log.Warning("[MPCompat_Achtung] Native thorough-work or portal orders unavailable.");
                return;
            }

            thoroughId = Multiplayer.RegisterAction(typeof(NativeOrders), nameof(ThoroughAction), 1, ActionPolicy.CancelNullArguments);
            portalId = Multiplayer.RegisterAction(typeof(NativeOrders), nameof(PortalAction), 1, ActionPolicy.CancelNullArguments);
            if (Refused(thoroughId) || Refused(portalId))
            {
                Log.Warning("[MPCompat_Achtung] Additional order registration refused. Using native menus.");
                return;
            }

            // A menu replayed by ColonyTogether already executes on the host. A local
            // menu sends one request instead of issuing a second generic pawn job.
            harmony.Patch(thorough, prefix: new HarmonyMethod(typeof(NativeOrders), nameof(ThoroughPrefix)));
            harmony.Patch(portal, prefix: new HarmonyMethod(typeof(NativeOrders), nameof(PortalPrefix)));
            foreach (var name in new[] { "CleanRoom", "FightFire" })
            {
                MethodInfo start = AccessTools.Method("AchtungMod.FloatMenuOptionProvider_" + name + ":StartWork");
                if (start != null)
                    harmony.Patch(start, transpiler: branch);
            }

            // Select the portal button by the command it calls, not a compiler-generated name.
            var provider = AccessTools.TypeByName("AchtungMod.FloatMenuOptionProvider_EnterMapPortal_GetSingleOptionFor_Patch");
            var click = provider?.GetNestedTypes(AccessTools.all)
                .SelectMany(t => AccessTools.GetDeclaredMethods(t))
                .FirstOrDefault(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 0
                    && m.GetMethodBody() != null && PatchProcessor.GetOriginalInstructions(m).Any(i => i.Calls(portal)));
            if (click != null)
                harmony.Patch(click, transpiler: branch);
            else
                Log.Warning("[MPCompat_Achtung] Portal menu changed. Using the default job relay.");
        }

        internal static bool Refused(string id) =>
            string.IsNullOrEmpty(id) || id.StartsWith("refused|", StringComparison.OrdinalIgnoreCase);

        private static bool MultiplayerBranch(bool native) => native || Multiplayer.InSession;

        private static IEnumerable<CodeInstruction> EnableBranch(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo enabled = AccessTools.Method(typeof(NativeOrders), nameof(MultiplayerBranch));
            int matches = 0;
            foreach (var ins in instructions)
            {
                yield return ins;
                if (ins.Calls(active))
                {
                    matches++;
                    yield return new CodeInstruction(OpCodes.Call, enabled);
                }
            }
            if (matches == 0)
                Log.Warning("[MPCompat_Achtung] Missing multiplayer decision in " + original);
        }

        private static bool ThoroughPrefix(List<Pawn> __0, IntVec3 __1, object __2)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;
            Map map = Find.CurrentMap;
            if (map != null && __0?.Count > 0 && !DraftOrderSync.ExceedsBatchLimit(__0.Count))
                Multiplayer.RequestAction(thoroughId, 1, new object[] { __0, map, __1, Convert.ToInt32(__2) }, Completed);
            return false;
        }

        private static bool PortalPrefix(List<Pawn> __0, Thing __1)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
                return true;
            if (__1?.Map != null && __0?.Count > 0 && !DraftOrderSync.ExceedsBatchLimit(__0.Count))
                Multiplayer.RequestAction(portalId, 1, new object[] { __0, __1.Map, __1 }, Completed);
            return false;
        }

        private static void Completed(ActionStatus status, object result, string reason)
        {
            if (status == ActionStatus.Rejected || status == ActionStatus.Faulted
                || status == ActionStatus.Uncertain || (status == ActionStatus.Completed && result is false))
                Messages.Message(string.IsNullOrEmpty(reason) ? "Achtung order no longer available." : reason,
                    MessageTypeDefOf.RejectInput, false);
        }

        private static bool ThoroughAction(List<Pawn> pawns, Map map, IntVec3 cell, int kind)
        {
            if (map == null || !cell.InBounds(map) || !Enum.IsDefined(workType, kind))
                return false;
            return Execute(pawns, map, allowed =>
                thorough.Invoke(null, new object[] { allowed, cell, Enum.ToObject(workType, kind) }));
        }

        private static bool PortalAction(List<Pawn> pawns, Map map, Thing target)
        {
            if (!portalType.IsInstanceOfType(target) || !target.Spawned || target.Map != map
                || isEnterable.Invoke(target, new object[] { null }) is not true)
                return false;
            return Execute(pawns, map, allowed => portal.Invoke(null, new object[] { allowed, target }));
        }

        private static bool Execute(List<Pawn> pawns, Map map, Action<List<Pawn>> apply)
        {
            int player = Multiplayer.CurrentPlayer;
            var caller = Multiplayer.Player(player);
            if (caller == null || caller.IsSpectator || map == null || !Find.Maps.Contains(map)
                || pawns == null || pawns.Count == 0 || pawns.Count > DraftOrderSync.MaxBatchPawns)
                return false;

            // The native helpers recheck CanStart / CanEnterPortal immediately before
            // creating jobs. Use only controllable pawns still on the confirmed map.
            var allowed = pawns.Where(p => p != null && p.Spawned && p.Map == map && !p.Dead && !p.Downed
                && p.Faction?.IsPlayer == true && Multiplayer.CanControl(player, p))
                .Distinct().OrderBy(p => p.thingIDNumber).ToList();
            using (Multiplayer.MessagesFor(player))
            {
                foreach (var group in allowed.GroupBy(p => p.Faction))
                    using (Multiplayer.ColonyScope(group.Key))
                        apply(group.ToList());
            }
            return allowed.Count != 0;
        }
    }
}
