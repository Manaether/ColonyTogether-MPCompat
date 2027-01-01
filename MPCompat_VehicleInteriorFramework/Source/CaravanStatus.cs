using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using static MPCompat_VehicleInteriorFramework.CargoBox;

namespace MPCompat_VehicleInteriorFramework;

// Read only the selected vehicle's local view. The host still performs every
// check on its own simulation tick. No network polling or map inventory scans.
internal static class CaravanStatus
{
    private static readonly Type Plan = Bridge.Vif("VehicleInteriorFramework.LordJob_PrepareInteriorCaravan");
    private static readonly FieldInfo Leaving = AccessTools.DeclaredField(Plan, "leaving");
    private static readonly FieldInfo Problem = AccessTools.DeclaredField(Plan, "packingProblem");
    private static string DropMessage => Text("Waiting for a safe place to set down cargo.",
        "En attente d’un endroit sûr pour déposer le chargement.");
    internal static void WaitingForDrop(LordJob_FormAndSendCaravan plan) => Problem.SetValue(plan, DropMessage);
    private static readonly FieldInfo Passengers = AccessTools.DeclaredField(Plan, "passengers");
    private static readonly FieldInfo Vehicles = AccessTools.DeclaredField(Plan, "vehicles");
    private static readonly FieldInfo Seats = AccessTools.DeclaredField(Plan, "seats");
    private static readonly FieldInfo Rider = AccessTools.Field(Seats.FieldType.GetGenericArguments()[0], "pawn");
    private static readonly PropertyInfo SeatVehicle = AccessTools.Property(Rider.DeclaringType, "Vehicle");
    private static readonly PropertyInfo Aboard = AccessTools.Property(Bridge.Vf("Vehicles.VehiclePawn"), "AllPawnsAboard");
    private static readonly MethodInfo Onboard = AccessTools.DeclaredMethod(Plan, "Onboard");
    private static readonly MethodInfo Hauls = AccessTools.DeclaredMethod(Plan, "PackingHauls");
    private static readonly FieldInfo Handlers = AccessTools.Field(Bridge.Vf("Vehicles.VehiclePawn"), "handlers");
    private static readonly PropertyInfo Required = AccessTools.Property(Bridge.Vf("Vehicles.VehicleRoleHandler"), "RequiredForMovement");
    private static readonly PropertyInfo Fulfilled = AccessTools.Property(Bridge.Vf("Vehicles.VehicleRoleHandler"), "RoleFulfilled");
    private sealed class Cache { internal long Next; internal string Line; }
    private static readonly ConditionalWeakTable<LordJob_FormAndSendCaravan,Cache> cache = new();

    internal static void Install(Harmony h) => h.Patch(
        AccessTools.DeclaredMethod(Bridge.Vif("RVwithPD.CompRVwithPD"), "CompInspectStringExtra"),
        postfix: new HarmonyMethod(typeof(CaravanStatus), nameof(Inspect)));

    private static void Inspect(ThingComp __instance, ref string __result)
    {
        if (!Bridge.Active || __instance.parent is not Pawn vehicle || vehicle.Faction != Faction.OfPlayer ||
            vehicle.lord?.LordJob is not LordJob_FormAndSendCaravan job || job.GetType() != Plan) return;
        var state = cache.GetOrCreateValue(job);
        long now = Environment.TickCount64;
        if (now >= state.Next)
        {
            state.Next = now + 500;
            try { state.Line = Describe(job); }
            catch (Exception ex)
            {
                state.Line = null;
                Log.WarningOnce("[MPCompat_VehicleInteriorFramework] Cannot read caravan status. " +
                    ex.GetBaseException().Message, 131845232);
            }
        }
        if (state.Line != null)
            __result = string.IsNullOrEmpty(__result) ? state.Line : __result + "\n" + state.Line;
    }

    internal static string Describe(LordJob_FormAndSendCaravan job)
    {
        bool forced = CaravanBridge.ShowForced(job);
        var title = forced ? Text("Forced departure", "Départ forcé") : Text("Caravan", "Caravane");
        return title + " · " + Detail(job, forced);
    }

    private static string Detail(LordJob_FormAndSendCaravan job, bool forced)
    {
        var vehicles = (IEnumerable<Pawn>)Vehicles.GetValue(job);
        if (forced && CaravanBridge.ForceBlocker(job) is { } problem) return problem;
        if (Leaving.GetValue(job) is true) return Text("Heading to exit", "En route vers la sortie");
        foreach (var (worker, haul) in (List<(Pawn,Verse.AI.Job)>)Hauls.Invoke(job,null))
        {
            if (haul.targetC.Thing is Pawn) return Text("Moving passenger", "Transport de passager") + " · " + worker.LabelShort;
            if (forced) return (Problem.GetValue(job) as string == DropMessage ? DropMessage :
                Text("Stopping haul", "Arrêt du transport")) + " · " + worker.LabelShort;
        }
        if (!forced)
        {
            var (item, delta) = CaravanDeparture.Differences(job).OrderByDescending(d => d.missing).FirstOrDefault();
            if (delta != 0)
                return (delta > 0 ? Text("Missing", "Manquant") : Text("Surplus", "Excédent")) +
                    $" {Math.Abs(delta)} × {item?.def?.label ?? item?.def?.defName ?? "?"}";
        }
        if (vehicles.Any(v => !Payload.CanDepart(v))) return Text("Over capacity", "Surcharge");
        foreach (var seat in (IEnumerable)Seats.GetValue(job))
            if (Rider.GetValue(seat) is Pawn rider && SeatVehicle.GetValue(seat) is Pawn vehicle &&
                !((IEnumerable<Pawn>)Aboard.GetValue(vehicle)).Contains(rider))
                return Text("Waiting for seat", "Place à rejoindre") + " · " + rider.LabelShort;
        foreach (var pawn in (List<Pawn>)Passengers.GetValue(job))
            if (Onboard.Invoke(job, new object[]{pawn}) is not true)
                return Text("Waiting for", "En attente de") + " " + pawn.LabelShort;
        foreach (var vehicle in vehicles)
            foreach (var role in (IEnumerable)Handlers.GetValue(vehicle))
                if (Required.GetValue(role) is true && Fulfilled.GetValue(role) is not true)
                    return Text("Driver required", "Conducteur requis");
        return Text("Checking crew and exit", "Vérification de l’équipage et de la sortie");
    }
}
