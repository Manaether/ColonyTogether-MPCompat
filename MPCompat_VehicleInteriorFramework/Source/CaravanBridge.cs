using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    private const int Version = 1;
    private const int MaxWords = 8192;
    private const int MaxPawns = 512;
    internal const int UnavailableRow = -100;
    private static string action;
    private static Bindings api;
    private static bool applying;

    internal static void Install(Harmony harmony)
    {
        api = new Bindings();
        action = Multiplayer.RegisterAction(typeof(CaravanBridge), nameof(Apply), Version, ActionPolicy.CancelNullArguments);
        Bridge.Require(action, "vehicle interior caravan packing");
        harmony.Patch(api.Send, prefix: First(nameof(BeforeSend)));
        harmony.Patch(api.SendHelper, transpiler: new HarmonyMethod(typeof(CaravanBridge), nameof(DeferSuccess)));
        harmony.Patch(api.Check, prefix: First(nameof(BeforeCheck)));
        harmony.Patch(api.Form, prefix: First(nameof(Form)));
        harmony.Patch(api.Reform, prefix: First(nameof(Reform)));
        harmony.Patch(api.AskLeave, prefix: First(nameof(AskLeave)));
        harmony.Patch(api.DebugForm, prefix: First(nameof(DebugForm)));
        harmony.Patch(api.TryHaul, prefix: First(nameof(GuardPackingHaul)));
        CaravanDeparture.Install(harmony, api);
        InstallForce(harmony);
    }

    private static HarmonyMethod First(string method) =>
        new HarmonyMethod(typeof(CaravanBridge), method) { priority = Priority.First };

    private static bool Guest => Bridge.Active && !Bridge.Host;

    // Both Send and the warning dialog call this VF helper. Its void formation
    // call returns before CT replies. Leave exit warnings and other sends alone.
    private static IEnumerable<CodeInstruction> DeferSuccess(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        int start = code.FindIndex(i => i.Calls(api.Form));
        var message = AccessTools.DeclaredMethod(typeof(Messages), nameof(Messages.Message),
            new[] { typeof(string), typeof(LookTargets), typeof(MessageTypeDef), typeof(bool) });
        if (start < 0 || start + 1 >= code.Count || !code[start + 1].LoadsConstant("CaravanFormationProcessStarted"))
            throw new MissingMethodException("Vehicle Framework formation success message changed.");
        var notice = code.Skip(start + 1).Single(i => i.Calls(message));
        notice.operand = AccessTools.DeclaredMethod(typeof(CaravanBridge), nameof(NotifyStarted));
        return code;
    }

    private static void NotifyStarted(string text, LookTargets targets, MessageTypeDef type, bool historical)
    {
        if (Guest && api.Formation.GetValue(null) is { } info &&
            api.Dialog.GetValue(info) is Dialog_FormCaravan dialog && HasInterior(dialog.transferables)) return;
        Messages.Message(text, targets, type, historical);
    }

    // VF reads each row's ThingDef even at zero count, then reads Spawned on
    // individual stacks. A guest can lose a stack while the dialog is open.
    // Keep the row objects used by VF seat assignments and VIF supply tracking.
    internal static bool PrepareSendRows(List<TransferableOneWay> rows)
    {
        static bool Missing(Thing t) => t?.def == null || t.Destroyed || t.stackCount <= 0;
        bool stale = false;
        foreach (var row in rows)
        {
            if (row?.things == null) return false;
            if (row.things.Count == 0) stale = true;
            long available = 0;
            foreach (var thing in row.things)
            {
                if (Missing(thing)) stale = true;
                else available += thing.stackCount;
            }
            if (available < row.CountToTransfer) return false;
            if (stale && row.CountToTransfer > 0 && row.things.Any(t => t is Pawn) &&
                row.things.Take(row.CountToTransfer).Any(Missing)) return false;
        }
        if (stale)
        {
            foreach (var row in rows) row.things.RemoveAll(Missing);
            rows.RemoveAll(row => row.things.Count == 0);
            Log.Message("[MPCompat_VehicleInteriorFramework] Cleared stale caravan references before Send.");
        }
        return true;
    }

    private static bool BeforeSend(Dialog_FormCaravan __0) =>
        !Guest || !HasInterior(__0?.transferables) || CheckSelection(__0);

    private static bool CheckSelection(Dialog_FormCaravan dialog) =>
        PrepareSendRows(dialog.transferables) ||
        Reject("The caravan selection changed. Reopen Form caravan and reselect the crew and supplies.");

    // Warning confirmations and reforming can re-enter validation on a later tick.
    private static bool BeforeCheck(ref bool __result)
    {
        if (!Guest || api.Formation.GetValue(null) is not { } info ||
            api.Dialog.GetValue(info) is not Dialog_FormCaravan dialog || !HasInterior(dialog.transferables)) return true;
        if (CheckSelection(dialog))
        {
            LimitCrew(dialog.transferables, (List<Pawn>)api.FormationPawns.GetValue(info));
            return true;
        }
        __result = false;
        return false;
    }

    // VF caches every member of a positive pawn row. Check only the first
    // CountToTransfer, as RimWorld and the guest request do for grouped animals.
    internal static void LimitCrew(List<TransferableOneWay> rows, List<Pawn> cached)
    {
        foreach (var row in rows)
        {
            int amount = row.CountToTransfer;
            if (amount <= 0 || amount >= row.things.Count || row.AnyThing is not Pawn) continue;
            for (int j = amount; j < row.things.Count; j++)
                if (row.things[j] is Pawn omitted) cached.Remove(omitted);
        }
    }

    private static bool Form(object[] __args)
    {
        if (!Guest || __args[0] is not List<TransferableOneWay> rows || !HasInterior(rows))
            return true;
        Submit(rows, (IntVec3)__args[1], (IntVec3)__args[2], (PlanetTile)__args[3], (PlanetTile)__args[4], false);
        return false;
    }

    private static bool AskLeave(Dialog_FormCaravan __0, ref bool __result)
    {
        if (!Guest || __0?.transferables == null || !HasInterior(__0.transferables))
            return true;
        // Run VIF's leave-behind confirmation before CT's native vehicle relay.
        object[] args = { __0, false };
        api.ConfirmVif.Invoke(null, args);
        __result = (bool)args[1];
        return false;
    }

    private static bool Reform()
    {
        if (!Guest) return true;
        object info = api.Formation.GetValue(null);
        if (info == null || api.Dialog.GetValue(info) is not Dialog_FormCaravan dialog ||
            !HasInterior(dialog.transferables)) return true;

        if (api.Check.Invoke(null, null) is true && api.Lead.GetValue(info) is Pawn lead &&
            Submit(dialog.transferables, lead.Position, lead.Position, lead.Map.Tile,
                (PlanetTile)api.Destination.GetValue(info), true))
            dialog.Close(false);
        return false;
    }

    private static bool DebugForm(Dialog_FormCaravan __instance, ref bool __result)
    {
        if (!Guest || !HasInterior(__instance.transferables)) return true;
        Reject("Use the normal caravan formation command.");
        __result = false;
        return false;
    }

    private static bool HasInterior(IEnumerable<TransferableOneWay> rows) =>
        rows != null && Vehicles(rows).Any(pawn => Bridge.Interior(pawn) != null);

    private static IEnumerable<Pawn> Vehicles(IEnumerable<TransferableOneWay> rows) =>
        rows.Where(row => row?.CountToTransfer > 0 && row.things != null).SelectMany(row => row.things.OfType<Pawn>())
            .Where(api.Vehicle.IsInstanceOfType).Distinct();

    private static bool Submit(List<TransferableOneWay> rows, IntVec3 meet, IntVec3 exit,
        PlanetTile start, PlanetTile destination, bool reform)
    {
        try
        {
            Pawn[] vehicles = Vehicles(rows).ToArray();
            Map origin = vehicles.First().Map;
            if (origin == null || !origin.Tile.Layer.IsRootSurface ||
                (start.Valid && !start.Layer.IsRootSurface) || (destination.Valid && !destination.Layer.IsRootSurface))
                return Reject("Interior caravans require a surface route.");
            int[] assignments = (int[])api.Seats.Invoke(null, new object[] { vehicles });
            if (!BuildSelection(rows, assignments, out var manifest, out var seats, out var defs))
                return Reject("The caravan selection is too large or invalid. Check the crew and cargo.");
            int[] route = { meet.x, meet.z, exit.x, exit.z, start.tileId, destination.tileId, reform ? 1 : 0 };
            Game game = Current.Game;
            Multiplayer.RequestAction(action, Version, new object[] { origin, route, manifest, seats }, (status, result, reason) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                if (PackingStarted(status, result, reform))
                    Messages.Message("CaravanFormationProcessStarted".Translate(), vehicles[0], MessageTypeDefOf.PositiveEvent, false);
                else if (status != ActionStatus.Completed || result is not int code || code != 1)
                    Reject(status == ActionStatus.Completed && result is int failure ? Failure(failure, defs) : "The host could not start interior caravan packing.");
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning("[MPCompat_VehicleInteriorFramework] Caravan request failed. " + ex.GetBaseException().Message);
            return Reject("The interior caravan request could not be sent.");
        }
    }

    internal static bool PackingStarted(ActionStatus status, object result, bool reform) =>
        !reform && status == ActionStatus.Completed && result is 1;

    internal static bool BuildSelection(List<TransferableOneWay> rows, int[] assignments,
        out int[] manifest, out int[] seats, out List<ThingDef> defs)
    {
        manifest = seats = null;
        defs = new List<ThingDef>();
        if (!ValidSeats(assignments)) return false;
        var wire = new List<int>();
        var selected = new HashSet<int>();
        foreach (var row in rows)
        {
            int amount = row.CountToTransfer;
            if (amount <= 0) continue;
            if (row.AnyThing is Pawn)
            {
                // Match vanilla GetPawnsFromTransferables for grouped animals.
                if (amount > row.things.Count || wire.Count + 3L * amount > MaxWords) return false;
                for (int j = 0; j < amount; j++)
                {
                    if (row.things[j] is not Pawn pawn) return false;
                    selected.Add(pawn.thingIDNumber);
                    defs.Add(pawn.def);
                    wire.Add(1);
                    wire.Add(1);
                    wire.Add(pawn.thingIDNumber);
                }
            }
            else
            {
                if (wire.Count + 2L + row.things.Count > MaxWords) return false;
                defs.Add(row.ThingDef);
                wire.Add(amount);
                wire.Add(row.things.Count);
                wire.AddRange(row.things.Select(thing => thing.thingIDNumber));
            }
        }
        // CT exports every seat on the selected vehicles. VIF lets the player
        // uncheck a rider without deleting the assignment in the shared draft.
        var active = new List<int>();
        for (int i = 0; i < assignments.Length; i += 3)
            if (selected.Contains(assignments[i]))
                active.AddRange(new ArraySegment<int>(assignments, i, 3));
        manifest = wire.ToArray();
        seats = active.ToArray();
        return ValidRows(manifest);
    }

    internal static bool ValidRows(int[] wire)
    {
        if (wire == null || wire.Length < 3 || wire.Length > MaxWords) return false;
        var ids = new HashSet<int>();
        for (int i = 0; i < wire.Length;)
        {
            if (wire.Length - i < 2 || wire[i++] <= 0) return false;
            int count = wire[i++];
            if (count < 1 || count > wire.Length - i) return false;
            int end = i + count;
            for (; i < end; i++)
                if (wire[i] <= 0 || !ids.Add(wire[i])) return false;
        }
        return true;
    }

    internal static bool ValidSeats(int[] seats)
    {
        if (seats == null || seats.Length > MaxPawns * 3 || seats.Length % 3 != 0) return false;
        var riders = new HashSet<int>();
        for (int i = 0; i < seats.Length; i += 3)
            if (seats[i] <= 0 || seats[i + 1] <= 0 || seats[i + 2] < 0 || !riders.Add(seats[i])) return false;
        return true;
    }

    private static bool Reject(string message)
    {
        Messages.Message(message, MessageTypeDefOf.RejectInput, false);
        return false;
    }

    internal static string Failure(int code, List<ThingDef> defs)
    {
        if (code <= UnavailableRow && UnavailableRow - code < defs.Count)
        {
            var def = defs[UnavailableRow - code];
            string label = def.label ?? def.defName;
            return def.category == ThingCategory.Pawn
                ? $"The host cannot find a selected pawn or vehicle ({label}). Check the crew and vehicles."
                : $"The host cannot pack the full amount of {label}. Check available stacks and reservations.";
        }
        return code switch
        {
            -2 => "The host could not verify ownership of the vehicle, crew, or selected cargo.",
            -3 => "The host found incompatible items in a caravan row. Reselect the cargo.",
            -4 => "The destination or departure point is no longer available.",
            -5 => "The caravan has no available driver for its required vehicle roles.",
            -6 => "Selected cargo exceeds vehicle capacity.",
            -7 => "The host could not validate the request. Check the map and matching mod versions.",
            -8 => "The vehicle or its interior is no longer available on the departure map.",
            -9 => "The selected seat is unavailable. Reassign the crew to vehicle seats.",
            _ => "The host could not start interior caravan packing."
        };
    }
}
