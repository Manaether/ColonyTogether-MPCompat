using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_WalkTheWorld;

// Replace only WTW's own buttons. CT's generic world gizmo relay carries the
// selected world object, but not the tile the player was over when they clicked.
internal sealed class WorldCommands
{
    private static Type buttons;
    private static FieldInfo tasked;
    private static string walkAction;
    private readonly Caravan caravan;

    internal WorldCommands(Caravan caravan) => this.caravan = caravan;

    internal static void Install(Harmony harmony, Assembly native)
    {
        buttons = native.GetType("WalkTheWorld.HarmonyPatches.WorldObject_GetGizmos_Patch", true);
        var visit = native.GetType("WalkTheWorld.VisitCell", true);
        tasked = AccessTools.DeclaredField(visit, "TaskedToRemove");
        if (tasked?.FieldType != typeof(bool)) throw new MissingFieldException("VisitCell.TaskedToRemove");
        harmony.Patch(AccessTools.DeclaredMethod(buttons, "Postfix"),
            postfix: new HarmonyMethod(typeof(WorldCommands), nameof(Wrap)));
        harmony.Patch(AccessTools.DeclaredMethod(visit, "ShouldRemoveMapNow"),
            prefix: new HarmonyMethod(typeof(WorldCommands), nameof(CheckRemoval)));
        Startup.Require(Multiplayer.RegisterLocalMethod(typeof(WorldCommands), nameof(Click)), "local caravan button");
        walkAction = Multiplayer.RegisterAction(typeof(WorldCommands), nameof(WalkTile), 1, ActionPolicy.CancelNullArguments);
        Startup.Require(walkAction, "caravan exploration");
    }

    private static void Wrap(WorldObject __1, ref IEnumerable<Gizmo> __result)
    {
        if (Multiplayer.InSession && __1 is Caravan or Camp) __result = Commands(__1, __result);
    }

    private static IEnumerable<Gizmo> Commands(WorldObject owner, IEnumerable<Gizmo> original)
    {
        foreach (var gizmo in original)
        {
            if (gizmo is Command_Action command && command.action?.Method.DeclaringType?.DeclaringType == buttons)
            {
                if (owner is Caravan moving)
                    command.action = new WorldCommands(moving).Click;
                else if (owner is Camp camp)
                {
                    // Preserve WTW's normal confirmation via CT's native world relay.
                    Action confirm = command.action;
                    command.action = () =>
                    {
                        if (CanAbandon(camp))
                        {
                            RememberCamp(camp);
                            confirm();
                        }
                        else Messages.Message(EdgeUI.Text("Only the owning colony can abandon an empty exploration camp.",
                            "Seule la colonie propriétaire peut abandonner un camp d’exploration vide."),
                            MessageTypeDefOf.RejectInput, historical: false);
                    };
                }
            }
            yield return gizmo;
        }
    }

    private static bool Occupied(Map map) => map.mapPawns.AllPawnsSpawned.Any(p =>
        p.Faction?.def?.isPlayer == true || p.HostFaction?.def?.isPlayer == true);

    internal static bool CanAbandon(Camp camp)
    {
        if (!Multiplayer.InSession || !Multiplayer.IsHost || camp.Faction?.def?.isPlayer != true ||
            camp.Map is not Map map || map.Parent != camp || Occupied(map)) return false;
        int slot = Multiplayer.CurrentPlayer;
        var player = Multiplayer.Players.SingleOrDefault(p => p.Slot == slot);
        object rules = HostTravel.Rules();
        if (player == null || player.IsSpectator || !player.Connected || rules == null ||
            AccessTools.PropertyGetter(rules.GetType(), "Active")?.Invoke(rules, null) is not bool active ||
            (active ? player.Colony <= 0 : player.Colony != 0)) return false;
        return camp.Faction == Faction.OfPlayer && HostTravel.OwnMap(map, camp.Faction, rules, player.Colony);
    }

    private sealed record Confirmation(Map Map, Faction Faction, int Group);
    private static readonly ConditionalWeakTable<Camp, Confirmation> confirmations = new();

    internal static void RememberCamp(Camp camp)
    {
        int group = Multiplayer.Players.Single(p => p.Slot == Multiplayer.CurrentPlayer).Colony;
        confirmations.AddOrUpdate(camp, new Confirmation(camp.Map, camp.Faction, group));
    }

    // VisitCell otherwise acts on its confirmation flag unconditionally during a later tick.
    private static bool CheckRemoval(Camp __instance, ref bool __0, ref bool __result)
    {
        if (!Multiplayer.InSession || __instance.Map is not Map map) return true;
        bool occupied = Occupied(map);
        if (tasked.GetValue(__instance) is true)
        {
            bool known = confirmations.TryGetValue(__instance, out var saved);
            confirmations.Remove(__instance);
            if (!occupied && known && saved.Map == map && saved.Faction == __instance.Faction &&
                HostTravel.Rules() is object rules && HostTravel.OwnMap(map, saved.Faction, rules, saved.Group))
                return true;
            tasked.SetValue(__instance, false);
        }
        else if (!occupied) return true;
        __0 = __result = false;
        return false;
    }

    private static PlanetTile Over(Caravan c) => CaravanUtility.GetTileCurrentlyOver(c);
    private static int[] Members(Caravan c) =>
        c.PawnsListForReading.Select(p => p.thingIDNumber).OrderBy(id => id).ToArray();

    internal void Click()
    {
        if (!Multiplayer.InSession || !caravan.Spawned) return;
        var tile = Over(caravan);
        var ids = Members(caravan);
        if (ids.Length > 128)
        {
            Messages.Message(EdgeUI.Text("ColonyTogether supports up to 128 caravan members per request.",
                "ColonyTogether accepte jusqu’à 128 membres par demande."), MessageTypeDefOf.RejectInput, historical: false);
            return;
        }
        EdgeUI.RequestCaravan(walkAction, caravan.ID, tile.tileId, ids);
    }

    private static bool ValidTerrain(PlanetTile tile) => tile.Valid && tile.Layer.IsRootSurface &&
        !Find.World.Impassable(tile) && tile.Tile.PrimaryBiome != null &&
        tile.Tile.PrimaryBiome != BiomeDefOf.Ocean && tile.Tile.PrimaryBiome != BiomeDefOf.Lake &&
        tile.Tile.Landmark == null;

    internal static int WalkTile(int caravanId, int tileId, int[] ids)
    {
        if (!Startup.CanStart || caravanId < 0 || tileId < 0 || ids is not { Length: >= 1 and <= 128 } ||
            ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Length) return -1;
        Startup.Transferring = true;
        bool entering = false;
        try
        {
            var objects = Find.WorldObjects.AllWorldObjects;
            var c = objects.OfType<Caravan>().SingleOrDefault(o => o.ID == caravanId);
            if (c == null || !c.Spawned || !ids.SequenceEqual(Members(c))) return -20;
            var tile = Over(c);
            if (tile.tileId != tileId) return -20;
            if (!ValidTerrain(tile)) return -4;
            int slot = Multiplayer.CurrentPlayer;
            var faction = c.Faction;
            object rules = HostTravel.Rules();
            Pawn[] party = c.PawnsListForReading.ToArray();
            if (faction == null || party.Any(p => p.Faction != faction) ||
                !HostTravel.CanMove(slot, party, rules, out int group)) return -2;

            using var scope = Multiplayer.ColonyScope(faction);
            if (Faction.OfPlayer != faction) return -2;
            bool Allowed(out Map map)
            {
                map = Find.Maps.SingleOrDefault(m => m.Tile == tile);
                var parent = map?.Parent;
                return !objects.Any(o => o != c && o != parent && o.Tile == tile) &&
                    (map == null || (parent is Camp && HostTravel.OwnMap(map, faction, rules, group) &&
                        !parent.EnterCooldownBlocksEntering()));
            }
            if (!Allowed(out Map target)) return -4;
            target ??= HostTravel.Generate(tile, faction);
            if (target == null) return -5;
            if (!ReferenceEquals(rules, HostTravel.Rules()) || !c.Spawned || !objects.Contains(c) ||
                Over(c) != tile ||
                !ids.SequenceEqual(Members(c)) || !party.All(c.PawnsListForReading.Contains)) return -20;
            if (c.Faction != faction || Faction.OfPlayer != faction || party.Any(p => p.Faction != faction) ||
                !HostTravel.CanMove(slot, party, rules, out int current) || current != group) return -2;
            if (!Allowed(out Map actual) || actual != target || !ValidTerrain(tile)) return -4;
            if (ArrivalGate.Blocked(target)) return -18;

            if (ArrivalGate.Delayed(target, c, false)) return -19;
            entering = true;
            MountedParty.EnterCaravan(party, () => CaravanEnterMapUtility.Enter(c, target, CaravanEnterMode.Edge,
                CaravanDropInventoryMode.DoNotDrop, draftColonists: true));
            if (party.All(p => p.Spawned && p.Map == target)) return target.uniqueID;
            return c.Spawned && party.All(c.PawnsListForReading.Contains) ? -16 : -7;
        }
        catch (Exception ex)
        {
            Log.Error("[MPCompat_WalkTheWorld] Walk This Tile failed: " + ex);
            return entering ? -7 : -8;
        }
        finally { Startup.Transferring = false; }
    }
}
