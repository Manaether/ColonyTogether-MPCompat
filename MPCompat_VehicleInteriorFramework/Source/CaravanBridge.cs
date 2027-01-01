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
    private static string action;
    private static Bindings api;
    private static bool applying;

    internal static void Install(Harmony harmony)
    {
        api = new Bindings();
        action = Multiplayer.RegisterAction(typeof(CaravanBridge), nameof(Apply), Version, ActionPolicy.CancelNullArguments);
        Bridge.Require(action, "vehicle interior caravan packing");
        harmony.Patch(api.Send, prefix: First(nameof(BeforeSend)));
        harmony.Patch(api.Check, prefix: First(nameof(BeforeCheck)));
        harmony.Patch(api.Form, prefix: First(nameof(Form)));
        harmony.Patch(api.Reform, prefix: First(nameof(Reform)));
        harmony.Patch(api.AskLeave, prefix: First(nameof(AskLeave)));
        harmony.Patch(api.DebugForm, prefix: First(nameof(DebugForm)));
        harmony.Patch(api.TryHaul, prefix: First(nameof(GuardPackingHaul)));
    }

    private static HarmonyMethod First(string method) =>
        new HarmonyMethod(typeof(CaravanBridge), method) { priority = Priority.First };

    private static bool Guest => Bridge.Active && !Bridge.Host;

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
        !Guest || !HasInterior(__0?.transferables) || PrepareSendRows(__0.transferables) ||
        Reject("The caravan selection changed. Reopen Form caravan and reselect the crew and supplies.");

    // Warning confirmations and reforming can re-enter validation on a later tick.
    private static bool BeforeCheck(ref bool __result)
    {
        if (!Guest || api.Formation.GetValue(null) is not { } info ||
            api.Dialog.GetValue(info) is not Dialog_FormCaravan dialog || BeforeSend(dialog)) return true;
        __result = false;
        return false;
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
            var wire = new List<int>();
            foreach (TransferableOneWay row in rows.Where(row => row.CountToTransfer > 0))
            {
                if (wire.Count + 2L + row.things.Count > MaxWords)
                    return Reject("The caravan selection is too large.");
                wire.Add(row.CountToTransfer);
                wire.Add(row.things.Count);
                wire.AddRange(row.things.Select(thing => thing.thingIDNumber));
            }
            int[] manifest = wire.ToArray();
            int[] seats = (int[])api.Seats.Invoke(null, new object[] { vehicles });
            if (!ValidRows(manifest) || !ValidSeats(seats))
                return Reject("Reopen the caravan dialog and select the crew and cargo again.");
            int[] route = { meet.x, meet.z, exit.x, exit.z, start.tileId, destination.tileId, reform ? 1 : 0 };
            Game game = Current.Game;
            Multiplayer.RequestAction(action, Version, new object[] { origin, route, manifest, seats }, (status, result, reason) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                if (status != ActionStatus.Completed || result is not int code || code != 1)
                    Reject(status == ActionStatus.Completed && result is int failure ? Failure(failure) : "The host could not start interior caravan packing.");
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning("[MPCompat_VehicleInteriorFramework] Caravan request failed. " + ex.GetBaseException().Message);
            return Reject("The interior caravan request could not be sent.");
        }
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

    private static string Failure(int code) => code switch
    {
        -2 => "The host could not verify ownership of the vehicle, crew, or selected cargo.",
        -3 => "The crew, cargo, or seats changed. Reopen the caravan dialog and try again.",
        -4 => "The destination or departure point is no longer available.",
        -5 => "The caravan has no available driver for its required vehicle roles.",
        -6 => "Selected cargo exceeds vehicle capacity.",
        _ => "The host could not start interior caravan packing."
    };
}
