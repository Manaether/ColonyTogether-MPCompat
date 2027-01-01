using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_VehicleInteriorFramework;

internal static partial class CaravanBridge
{
    // VIF refreshes substitute cargo while packing. Enforce CT ownership when the
    // job picks a source as well as when the host accepts the original selection.
    private static bool GuardPackingHaul(LordJob_FormAndSendCaravan __instance, List<Pawn> ___passengers, bool ___reform,
        Thing item, bool unloading, bool allowInventory, ref IEnumerable<Map> destinations, ref Job job, ref bool __result)
    {
        if (!Bridge.Active) return true;
        if (Bridge.Host && (item is Pawn || !ForceApproved(__instance)) &&
            !CaravanDeparture.Personal(__instance, ___passengers, item) &&
            HaulSourceAllowed(__instance, item, unloading, ___reform, ___passengers))
        {
            if (allowInventory && !unloading && item is not Pawn)
                destinations = CargoRoutes.FloorDestinations(destinations);
            return true;
        }
        job = null;
        __result = false;
        return false;
    }

    private static bool HaulSourceAllowed(object plan, Thing item, bool unloading, bool reform, List<Pawn> passengers)
    {
        if (item?.MapHeld is not { } source ||
            api.JobVehicles.GetValue(plan) is not IList vehicles || vehicles.Count == 0 ||
            vehicles[0] is not Pawn lead || lead.Map is not { } origin || lead.Faction is not { } faction)
            return false;
        int colony = Bridge.Colony(faction);
        if (!Bridge.MapAllowed(origin, faction, colony) ||
            (source != origin && !vehicles.Cast<Pawn>().Any(vehicle => Bridge.Interior(vehicle) == source)) ||
            (item.Faction != null && item.Faction != faction) ||
            (item.SpawnedParentOrMe is Pawn holder && holder.Faction != faction) ||
            (!unloading && item is not Pawn && item.IsForbidden(faction)))
            return false;
        Pawn pocketOwner = null;
        if (reform && source == origin && item.ParentHolder is Pawn_InventoryTracker pocket &&
            pocket.pawn.Map == origin && !api.Vehicle.IsInstanceOfType(pocket.pawn))
        {
            pocketOwner = pocket.pawn;
            if (!passengers.Contains(pocketOwner)) return false;
        }
        var actors = Multiplayer.Players.Where(player =>
            player.Connected && !player.IsSpectator && player.Colony == colony).ToArray();
        return actors.Length > 0 && actors.All(player => api.Controls(player.Slot, item) &&
            (pocketOwner == null || api.Controls(player.Slot, pocketOwner)));
    }
}
