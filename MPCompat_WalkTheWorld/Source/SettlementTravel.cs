using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WalkTheWorld;

internal enum TravelIntent { Walk, Trade, Attack, AttackFriendly, VisitAlly, VisitSite, AttackSite, EnterSite }

internal readonly record struct VisitOffer(int SettlementId, int FactionId, string Label,
    string FactionName, bool Hostile, bool Trade, bool Attack, bool PlayerVisit = false, TravelIntent? SiteAction = null);

internal static class SettlementTravel
{
    // Attack() defers generation beyond CT's request and colony scope on an unloaded tile.
    // Bind only the synchronous vanilla implementation supported by this build.
    private static readonly Action<Caravan, Settlement> attackNow =
        AccessTools.DeclaredMethod(typeof(SettlementUtility), "AttackNow", new[] { typeof(Caravan), typeof(Settlement) })
            ?.CreateDelegate<Action<Caravan, Settlement>>();

    internal static Settlement SingleSettlement(PlanetTile tile, Caravan except = null)
    {
        Settlement result = null;
        foreach (var obj in Find.WorldObjects.AllWorldObjects)
        {
            if (obj == except || obj.Tile != tile) continue;
            if (result != null || obj is not Settlement settlement) return null;
            result = settlement;
        }
        return result?.Spawned == true ? result : null;
    }

    private static Settlement Resolve(PlanetTile tile, Caravan except = null)
    {
        var result = SingleSettlement(tile, except);
        if (result == null || result.HasMap || result.Faction?.def?.isPlayer != false ||
            result.Faction.defeated || Find.Maps.Any(map => map.Tile == tile)) return null;
        return result;
    }

    private static bool CanNegotiate(Pawn pawn, Settlement target) =>
        pawn.skills?.GetSkill(SkillDefOf.Social)?.TotallyDisabled == false &&
        !StatDefOf.TradePriceImprovement.Worker.IsDisabledFor(pawn) &&
        pawn.CanTradeWith(target.Faction, target.TraderKind).Accepted;

    private static VisitOffer Describe(Settlement target, Pawn[] pawns)
    {
        var faction = target.Faction;
        bool hostile = faction.HostileTo(pawns[0].Faction);
        bool trade = !hostile && !faction.def.permanentEnemy && target.Visitable && target.CanTradeNow &&
            target.TraderKind != null && pawns.Any(p => CanNegotiate(p, target));
        bool attack = attackNow != null && target.Attackable && !target.EnterCooldownBlocksEntering();
        return new(target.ID, faction.loadID, target.Label, faction.Name, hostile, trade, attack);
    }

    internal static VisitOffer? Offer(int tileId, Pawn[] pawns)
    {
        var home = SingleSettlement(tileId);
        if (home?.Faction?.def?.isPlayer == true && home.Faction != pawns[0].Faction)
            return new VisitOffer(home.ID, home.Faction.loadID, home.Label, home.Faction.Name,
                false, false, false, PlayerVisit: true);
        var settlement = Resolve(tileId);
        if (settlement == null) return SiteTravel.Offer(tileId);
        var offer = Describe(settlement, pawns);
        // The host permits retreat from NPC maps, but no direct settlement-to-settlement hop.
        return pawns[0].Map.ParentFaction?.def?.isPlayer == false
            ? offer with { Attack = false, Trade = false } : offer;
    }

    internal static int Check(VisitOffer visit, TravelIntent intent, int settlementId, int factionId)
    {
        if (visit.SiteAction is TravelIntent action)
            return action == intent && visit.SettlementId == settlementId && visit.FactionId == factionId ? 0 : -24;
        if (settlementId < 0 || factionId < 0 || settlementId != visit.SettlementId || factionId != visit.FactionId)
            return -9;
        if (visit.PlayerVisit) return intent == TravelIntent.VisitAlly ? 0 : -9;
        return intent switch
        {
            TravelIntent.Trade => visit.Trade && !visit.Hostile ? 0 : -10,
            TravelIntent.Attack => visit.Attack && visit.Hostile ? 0 : -11,
            TravelIntent.AttackFriendly => visit.Attack && !visit.Hostile ? 0 : -11,
            _ => -9
        };
    }

    internal static int Visit(PlanetTile tile, MountedParty party, Faction faction, int slot,
        TravelIntent intent, int settlementId, int factionId, Func<int> recheck)
    {
        Pawn[] pawns = party.Riders; // Only selected colonists can negotiate.
        Settlement settlement = Resolve(tile);
        if (settlement == null) return -9;
        int denied = Check(Describe(settlement, pawns), intent, settlementId, factionId);
        if (denied != 0) return denied;
        denied = recheck();
        if (denied != 0) return denied;
        if (Resolve(tile) != settlement || LongEventHandler.AnyEventNowOrWaiting) return -9;
        denied = Check(Describe(settlement, pawns), intent, settlementId, factionId);
        if (denied != 0) return denied;

        using var messages = Multiplayer.MessagesFor(slot);
        try
        {
            // One adjacent step. A valid destination would auto-execute the first world menu choice.
            Caravan caravan = CaravanExitMapUtility.ExitMapAndCreateCaravan(party.Members, faction, tile,
                tile, PlanetTile.Invalid, sendMessage: false);
            if (caravan == null || !caravan.Spawned || caravan.Faction != faction || caravan.Tile != tile ||
                caravan.pather.Moving || caravan.PawnsListForReading.Count != party.Members.Length ||
                !party.Members.All(caravan.PawnsListForReading.Contains) || Resolve(tile, caravan) != settlement ||
                Check(Describe(settlement, pawns), intent, settlementId, factionId) != 0) return -12;

            // Let the guest invoke CT's native trade command on the replicated caravan.
            // Trade.Arrived would also move the host's camera and open a window during transfer.
            if (intent == TravelIntent.Trade)
                return CaravanVisitUtility.SettlementVisitedNow(caravan) == settlement &&
                    (bool)CaravanArrivalAction_Trade.CanTradeWith(caravan, settlement) ? caravan.ID : -12;

            if (!(bool)CaravanArrivalAction_AttackSettlement.CanAttack(caravan, settlement)) return -12;
            party.Enter(() => attackNow(caravan, settlement));
            Map map = settlement.Map;
            return map != null && map.Parent == settlement && party.Arrived(map, faction)
                ? map.uniqueID : -12;
        }
        catch (Exception ex)
        {
            Log.Error("[MPCompat_WalkTheWorld] Check the party before retrying settlement travel: " + ex);
            return -12;
        }
    }
}
