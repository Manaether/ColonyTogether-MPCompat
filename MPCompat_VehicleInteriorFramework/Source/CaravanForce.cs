using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI.Group;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    private static string forceAction;
    private static FieldInfo sent;
    // Local confirmation is presentation only. Only forced controls simulation.
    private static readonly ConditionalWeakTable<LordJob_FormAndSendCaravan, object> confirmed = new();
    private sealed class Approval
    {
        internal int Colony = -1;
        internal int LastCheck = 1;
    }
    private static readonly ConditionalWeakTable<LordJob_FormAndSendCaravan, Approval> forced = new();

    private static void InstallForce(Harmony harmony)
    {
        forceAction = Multiplayer.RegisterAction(typeof(CaravanBridge), nameof(ForceOnHost), 1, ActionPolicy.None);
        Bridge.Require(forceAction, "force interior departure");
        var plan = api.Start.DeclaringType;
        sent = AccessTools.DeclaredField(plan, "sent") ?? throw new MissingFieldException("VIF sent");
        CaravanStatus.Install(harmony);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CaravanFormingUtility),
            nameof(CaravanFormingUtility.ForceCaravanDepart), new[] { typeof(Lord) }),
            prefix: new HarmonyMethod(typeof(CaravanBridge), nameof(ConfirmForce)) { priority = Priority.First + 1 });
        harmony.Patch(AccessTools.DeclaredMethod(plan, "CargoReady"), prefix: First(nameof(ForceCargoReady)));
        harmony.Patch(AccessTools.DeclaredMethod(plan, "ProjectedCount"), prefix: First(nameof(StopItemHauls)));
        harmony.Patch(AccessTools.DeclaredMethod(plan, "LordJobTick"), prefix: First(nameof(SettleHauls)));
        harmony.Patch(AccessTools.DeclaredMethod(plan, "NextHaul"), prefix: First(nameof(PassengerHaulsOnly)));
    }

    // Only the confirmation callback reaches this method. Opening or dismissing
    // the dialog does not change the order. The guest never touches the lord.
    private static bool ConfirmForce(Lord __0)
    {
        if (!Bridge.Active || __0?.LordJob?.GetType() != api.Start.DeclaringType) return true;
        if (api.JobVehicles.GetValue(__0.LordJob) is not IEnumerable<Pawn> vehicles ||
            vehicles.FirstOrDefault() is not { Map: { } map } lead || __0.loadID < 0)
            return Reject(CargoBox.Text("This caravan is no longer available.", "Cette caravane est indisponible."));
        var game = Current.Game;
        var plan = (LordJob_FormAndSendCaravan)__0.LordJob;
        Multiplayer.RequestAction(forceAction, 1, new object[] { map.uniqueID, __0.loadID, lead.thingIDNumber },
            (status, result, reason) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                if (status != ActionStatus.Completed || result is not int code)
                {
                    Reject(CargoBox.Text("No host confirmation. Check the connection and the caravan before retrying.",
                        "Aucune confirmation du serveur. Vérifiez la connexion et la caravane avant de réessayer."));
                    return;
                }
                if (code != 1) { Reject(ForceFailure(code)); return; }
                confirmed.GetOrCreateValue(plan);
                Messages.Message(CargoBox.Text("Force accepted. Leaving with actual cargo once the crew and exit are ready.",
                    "Départ forcé accepté. La caravane partira avec le chargement actuel dès que l’équipage et la sortie seront prêts."),
                    MessageTypeDefOf.NeutralEvent, false);
            });
        return false;
    }

    internal static int ForceOnHost(int mapId, int lordId, int leadId)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread || applying ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            lordId < 0 || leadId <= 0 || MapGenerator.mapBeingGenerated != null) return -1;

        applying = true;
        try
        {
            int code = ValidateAndApprove(mapId, lordId, leadId, Multiplayer.CurrentPlayer);
            if (code != 1)
                Log.Message($"[MPCompat_VehicleInteriorFramework] Force refused on map {mapId}, plan {lordId}, vehicle {leadId}: {code}.");
            return code;
        }
        catch (Exception ex)
        {
            Log.ErrorOnce("[MPCompat_VehicleInteriorFramework] Force validation failed. " + ex.GetBaseException(), 18008304);
            return -11;
        }
        finally { applying = false; }
    }

    private static int ValidateAndApprove(int mapId, int lordId, int leadId, int sender)
    {
        var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && !m.Disposed && !m.IsPocketMap);
        var lord = map?.lordManager?.lords.SingleOrDefault(l => l.loadID == lordId);
        if (lord?.LordJob is not LordJob_FormAndSendCaravan job || job.GetType() != api.Start.DeclaringType ||
            job.lord != lord || api.JobVehicles.GetValue(job) is not IEnumerable<Pawn> vehicles ||
            vehicles.FirstOrDefault() is not { } lead || lead.thingIDNumber != leadId) return -3;
        if (sent.GetValue(job) is true) return -10;
        if (!Bridge.Authorized(sender, lead, out int colony)) return -2;

        Faction faction = lead.Faction;
        using var scope = Multiplayer.ColonyScope(faction);
        if (Faction.OfPlayer != faction || lord.faction != faction) return -7;
        int code = ValidateLoad(job, map, vehicles, colony, sender);
        if (code != 1) return code;
        // Never re-resolve requested stacks. Only the live load is travelling.
        forced.GetOrCreateValue(job).Colony = colony;
        TryStopLoading(job, (List<Pawn>)api.JobPassengers.GetValue(job));
        return 1;
    }

    internal static int Recheck(LordJob_FormAndSendCaravan job)
    {
        if (!forced.TryGetValue(job, out var approval) || !Bridge.Host) return 1;
        // 0.6.4 and 0.7.0 saved a boolean only. Resolve its lord's colony on
        // the first live check, after cross references have been restored.
        try
        {
            int colony = approval.Colony < 0 ? Bridge.Colony(job.lord.faction) : approval.Colony;
            var vehicles = (IEnumerable<Pawn>)api.JobVehicles.GetValue(job);
            int code = ValidateLoad(job, job.lord.Map, vehicles, colony, null);
            if (code == 1) approval.Colony = colony;
            else if (code != approval.LastCheck)
                Log.Message($"[MPCompat_VehicleInteriorFramework] Forced plan {job.lord.loadID} waiting: {code}.");
            return approval.LastCheck = code;
        }
        catch (Exception ex)
        {
            Log.ErrorOnce("[MPCompat_VehicleInteriorFramework] Departure check failed. " + ex.GetBaseException(), 18008306);
            return approval.LastCheck = -11;
        }
    }

    internal static string ForceBlocker(LordJob_FormAndSendCaravan plan) =>
        forced.TryGetValue(plan, out var state) && state.LastCheck != 1 ? ForceFailure(state.LastCheck) : null;

    private static int ValidateLoad(LordJob_FormAndSendCaravan job, Map map, IEnumerable<Pawn> vehicles,
        int colony, int? sender)
    {
        var lord = job.lord;
        var faction = lord.faction;
        if (!Bridge.MapAllowed(map, faction, colony)) return -7;
        if (vehicles == null || !vehicles.Any()) return -4;
        bool Owned(Pawn pawn) => sender.HasValue ? ControlsCrew(sender.Value, faction, colony, pawn) :
            pawn != null && pawn.Faction == faction && !pawn.Dead && !pawn.Destroyed && api.ColonyControls(colony, pawn);
        bool Allowed(Thing stack) => sender.HasValue ? ControlsStack(sender.Value, faction, stack) :
            (stack.Faction == null || stack.Faction == faction) && api.ColonyControls(colony, stack);
        if (api.JobPassengers.GetValue(job) is not List<Pawn> passengers ||
            passengers.Count == 0 || !passengers.All(Owned)) return -5;
        foreach (var vehicle in vehicles)
        {
            if (vehicle?.Map != map || vehicle.GetLord() != lord || !Owned(vehicle)) return -4;
            if (!ReadLoad(vehicle, out var cabin, out var seated, out var cargo)) return -8;
            if (!seated.All(Owned) || (cabin != null && !cabin.mapPawns.AllPawnsSpawned.All(Owned))) return -5;
            var actual = cargo.ToList();
            if (cabin != null)
                foreach (var resident in cabin.mapPawns.AllPawnsSpawned)
                    if (resident.carryTracker?.CarriedThing is { } held && held is not Pawn)
                        actual.Add(held);
            if (!actual.All(Allowed)) return -9;
            if (!Payload.DepartureFits(vehicle, actual)) return -6;
        }
        return 1;
    }

    internal static string ForceFailure(int code) => code switch
    {
        -1 => CargoBox.Text("Host busy or saving. Retry when play resumes.", "Serveur occupé ou en sauvegarde. Réessayez à la reprise."),
        -2 => CargoBox.Text("Your colony cannot control the lead vehicle.", "Votre colonie ne contrôle pas le véhicule de tête."),
        -3 => CargoBox.Text("The packing order changed. Reselect the caravan.", "L’ordre de chargement a changé. Resélectionnez la caravane."),
        -4 => CargoBox.Text("A vehicle left this group or is no longer controlled.", "Un véhicule a quitté le groupe ou échappe à votre contrôle."),
        -5 => CargoBox.Text("Check the crew and cabin occupants. All must belong to your colony.", "Vérifiez que tout l’équipage et les occupants sont de votre colonie."),
        -6 => CargoBox.Text("Actual load exceeds capacity. Unload cargo before forcing departure.", "Charge réelle excessive. Déchargez avant de forcer le départ."),
        -7 => CargoBox.Text("Your colony cannot depart from this map with this group.", "Votre colonie ne peut pas partir de cette carte avec ce groupe."),
        -8 => CargoBox.Text("A vehicle interior is unavailable or disconnected.", "Un intérieur est indisponible ou déconnecté."),
        -9 => CargoBox.Text("Your colony cannot control an item aboard.", "Votre colonie ne contrôle pas un objet à bord."),
        -10 => CargoBox.Text("This caravan has already left.", "Cette caravane est déjà partie."),
        _ => CargoBox.Text("The host could not check departure. See the server log.", "Échec de la vérification. Consultez le journal du serveur.")
    };

    internal static bool ShowForced(LordJob_FormAndSendCaravan plan) =>
        ForceApproved(plan) || confirmed.TryGetValue(plan, out _);

    internal static bool ForceApproved(LordJob_FormAndSendCaravan plan) => forced.TryGetValue(plan, out _);

    internal static void ExposeForce(LordJob_FormAndSendCaravan plan)
    {
        bool approved = ForceApproved(plan);
        Scribe_Values.Look(ref approved, "aeVifStopItemLoading", false);
        int colony = forced.TryGetValue(plan, out var approval) ? approval.Colony : -1;
        if (approved) Scribe_Values.Look(ref colony, "aeVifDepartureColony", -1);
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        if (approved) forced.GetOrCreateValue(plan).Colony = colony;
        else forced.Remove(plan);
    }

    private static bool ForceCargoReady(LordJob_FormAndSendCaravan __instance, ref bool __result)
    {
        if (!ForceApproved(__instance) || !Bridge.Host) return true;
        __result = true;
        return false;
    }

    // VIF compares projected count against the order for both pickup and
    // unloading. Returning the target makes both item deltas zero, even for
    // unlisted cargo. The separate passenger-hauling loop is unchanged.
    private static bool StopItemHauls(LordJob_FormAndSendCaravan __instance, TransferableOneWay __0, ref int __result)
    {
        if (!ForceApproved(__instance) || !Bridge.Host) return true;
        __result = __0?.CountToTransfer ?? 0;
        return false;
    }
}
