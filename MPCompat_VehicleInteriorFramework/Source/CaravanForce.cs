using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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
    private static readonly ConditionalWeakTable<LordJob_FormAndSendCaravan, object> forced = new();

    private static void InstallForce(Harmony harmony)
    {
        forceAction = Multiplayer.RegisterAction(typeof(CaravanBridge), nameof(ForceOnHost), 1, ActionPolicy.None);
        Bridge.Require(forceAction, "force interior departure");
        var plan = api.Start.DeclaringType;
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CaravanFormingUtility),
            nameof(CaravanFormingUtility.ForceCaravanDepart), new[] { typeof(Lord) }),
            prefix: new HarmonyMethod(typeof(CaravanBridge), nameof(ConfirmForce)) { priority = Priority.First + 1 });
        harmony.Patch(AccessTools.DeclaredMethod(plan, "CargoReady"), prefix: First(nameof(ForceCargoReady)));
        harmony.Patch(AccessTools.DeclaredMethod(plan, "ProjectedCount"), prefix: First(nameof(StopItemHauls)));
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
        Multiplayer.RequestAction(forceAction, 1, new object[] { map.uniqueID, __0.loadID, lead.thingIDNumber },
            (status, result, reason) =>
            {
                if (game != Current.Game || status == ActionStatus.Pending) return;
                if (status == ActionStatus.Completed && result is 1)
                    Messages.Message(CargoBox.Text("No more cargo will be loaded. Waiting for the crew and current hauls.",
                        "Chargement arrêté. En attente de l’équipage et des transports en cours."),
                        MessageTypeDefOf.NeutralEvent, false);
                else if (result is -6) Reject("TooBigCaravanMassUsage".Translate());
                else Reject(CargoBox.Text("The host could not verify this caravan or its ownership.",
                    "Le serveur ne peut pas vérifier cette caravane ou son propriétaire."));
            });
        return false;
    }

    internal static int ForceOnHost(int mapId, int lordId, int leadId)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread || applying ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            lordId < 0 || leadId <= 0 || MapGenerator.mapBeingGenerated != null) return -1;

        var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && !m.Disposed && !m.IsPocketMap);
        var lord = map?.lordManager?.lords.SingleOrDefault(l => l.loadID == lordId);
        if (lord?.LordJob is not LordJob_FormAndSendCaravan job || job.GetType() != api.Start.DeclaringType ||
            job.lord != lord || api.JobVehicles.GetValue(job) is not IEnumerable<Pawn> vehicles ||
            vehicles.FirstOrDefault() is not { } lead || lead.thingIDNumber != leadId ||
            api.JobPassengers.GetValue(job) is not List<Pawn> passengers || passengers.Count == 0) return -1;

        int sender = Multiplayer.CurrentPlayer;
        if (!Bridge.Authorized(sender, lead, out int colony)) return -2;
        Faction faction = lead.Faction;
        using var scope = Multiplayer.ColonyScope(faction);
        if (Faction.OfPlayer != faction || lord.faction != faction || !Bridge.MapAllowed(map, faction, colony) ||
            !passengers.All(Owned)) return -2;
        foreach (var vehicle in vehicles)
        {
            if (vehicle?.Map != map || vehicle.GetLord() != lord || !Owned(vehicle) ||
                ((IEnumerable<Pawn>)api.Aboard.GetValue(vehicle)).Any(p => !Owned(p))) return -2;
            if (Bridge.Interior(vehicle) is { } cabin)
            {
                if (cabin.Disposed || Bridge.Vehicle(cabin) != vehicle ||
                    cabin.mapPawns.AllPawnsSpawned.Any(p => !Owned(p)) ||
                    cabin.listerThings.AllThings.Any(t => t.Spawned && t.def.category == ThingCategory.Item &&
                        (!api.Controls(sender, t) || (t.Faction != null && t.Faction != faction)))) return -2;
            }
            if (!Payload.CanDepart(vehicle)) return -6;
        }
        // Let VIF finish any in-flight haul and handle boarding, role checks,
        // driving to the exit and departure on the colony's normal ticks.
        ApproveForce(job);
        return 1;

        bool Owned(Pawn pawn) => pawn?.Faction == faction && api.Controls(sender, pawn) &&
            Bridge.Authorized(sender, pawn, out int owner) && owner == colony;
    }

    internal static void ApproveForce(LordJob_FormAndSendCaravan plan) => forced.GetOrCreateValue(plan);
    internal static bool ForceApproved(LordJob_FormAndSendCaravan plan) => forced.TryGetValue(plan, out _);

    internal static void ExposeForce(LordJob_FormAndSendCaravan plan)
    {
        bool approved = ForceApproved(plan);
        Scribe_Values.Look(ref approved, "aeVifStopItemLoading", false);
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        if (approved) ApproveForce(plan);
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
