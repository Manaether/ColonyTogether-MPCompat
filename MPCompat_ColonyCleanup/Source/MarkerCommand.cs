using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ColonyCleanup;

internal sealed class MarkerCommand
{
    private static string removeAction, retiredAction;
    private static bool enabled;
    private readonly string settlementName;
    private readonly MarkerKey key;
    private readonly Game game;
    private bool sent;

    private MarkerCommand(WorldObject marker)
    {
        key = MarkerKey.From(marker);
        if (marker is Settlement settlement) settlementName = settlement.Name ?? settlement.Label;
        game = Current.Game;
    }

    private static string Text(string en, string fr) =>
        LanguageDatabase.activeLanguage?.folderName?.StartsWith("French", StringComparison.OrdinalIgnoreCase) == true
            ? fr : en;

    internal static void Install(Harmony harmony, Assembly core)
    {
        if (!AdminAccess.Bind(core)) throw new MissingMemberException("Admin rights unavailable");
        MarkerGuard.Bind(core);
        // Keep clicks and dialogs local. The host resolves the requested type independently
        // for each action, using only the four identity fields.
        Require(Multiplayer.RegisterLocalMethod(typeof(MarkerCommand), nameof(Confirm)));
        Require(Multiplayer.RegisterWindowRule(typeof(RemoveDialog), "local"));
        removeAction = Multiplayer.RegisterAction(typeof(MarkerCommand), nameof(Remove), 1, ActionPolicy.None);
        Require(removeAction);
        RetiredSettlement.Bind(core);
        retiredAction = Multiplayer.RegisterAction(typeof(MarkerCommand), nameof(RemoveRetired), 1, ActionPolicy.None);
        Require(retiredAction);
        harmony.Patch(AccessTools.DeclaredMethod(typeof(WorldObject), nameof(WorldObject.GetGizmos), Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(MarkerCommand), nameof(Append)));
        enabled = true;
    }

    private static void Require(string result)
    {
        if (string.IsNullOrWhiteSpace(result) || result.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ColonyTogether refused the marker command");
    }

    private static void Append(WorldObject __instance, ref IEnumerable<Gizmo> __result)
    {
        if (!enabled || !Multiplayer.InSession) return;
        // Settlement and MapParent both enumerate base.GetGizmos().
        if (__instance is Settlement settlement)
        {
            if (AdminAccess.ShowButton() && RetiredSettlement.CanOffer(settlement))
                __result = WithButton(__result, settlement);
        }
        else if (MarkerGuard.VanillaMarker(__instance) && __instance.Tile.Layer.IsRootSurface && AdminAccess.ShowButton())
            __result = WithButton(__result, __instance);
    }

    private static IEnumerable<Gizmo> WithButton(IEnumerable<Gizmo> original, WorldObject marker)
    {
        foreach (var gizmo in original) yield return gizmo;
        bool retired = marker is Settlement;
        yield return new Command_Action
        {
            defaultLabel = retired ? Text("Clear retired settlement", "Retirer la colonie inactive")
                : Text("Clear abandoned site", "Retirer le site abandonné"),
            defaultDesc = retired
                ? Text("Admin only. Clear the leftover settlement of a retired colony. Its faction and history remain.",
                    "Administration. Retire le site d’une ancienne colonie. Sa faction et son historique sont conservés.")
                : Text("Admin only. Clear this marker so the tile can be settled again under normal rules.",
                    "Administration. Retire ce marqueur pour permettre une nouvelle installation selon les règles normales."),
            icon = TexButton.Delete,
            action = new MarkerCommand(marker).Confirm
        };
    }

    private void Confirm()
    {
        if (sent || !Multiplayer.InSession || game != Current.Game || !AdminAccess.ShowButton()) return;
        string message = settlementName != null ? Text(
            $"Remove the retired settlement {settlementName} from tile {key.Tile}? This cannot be undone. Its faction and history remain. Settling again generates a fresh map.",
            $"Retirer l’ancienne colonie {settlementName} de la case {key.Tile} ? Cette action est irréversible. Sa faction et son historique sont conservés. Une nouvelle installation générera une nouvelle carte.")
            : Text(
            $"Remove the abandoned settlement marker on tile {key.Tile}? This cannot be undone. Settling again generates a new map. Existing settlement limits still apply.",
            $"Retirer le marqueur de colonie abandonnée sur la case {key.Tile} ? Cette action est irréversible. Une nouvelle installation générera une nouvelle carte. Les limites de colonies restent en vigueur.");
        Find.WindowStack.Add(new RemoveDialog(message, Submit));
    }

    private sealed class RemoveDialog : Dialog_MessageBox
    {
        internal RemoveDialog(string message, Action confirm)
            : base(message, Text("Remove marker", "Retirer le marqueur"), confirm,
                "Cancel".Translate(), buttonADestructive: true)
        {
            forcePause = false;
            closeOnCancel = true;
        }
    }

    private void Submit()
    {
        if (sent || !Multiplayer.InSession || game != Current.Game || !AdminAccess.ShowButton()) return;
        sent = true;
        if (settlementName == null)
            Multiplayer.RequestAction(removeAction, 1, new object[] { key.Id, key.Tile, key.Faction, key.Created }, Completed);
        else
            Multiplayer.RequestAction(retiredAction, 1, new object[] { key.Id, key.Tile, key.Faction, key.Created }, Completed);
    }

    private void Completed(ActionStatus status, object result, string reason)
    {
        if (game != Current.Game || status == ActionStatus.Pending) return;
        int outcome = status == ActionStatus.Completed && result is int value ? value : -1;
        string message = outcome switch
        {
            1 when settlementName != null => Text($"Removed {settlementName} from tile {key.Tile}.",
                $"{settlementName} a été retirée de la case {key.Tile}."),
            1 => Text($"Abandoned marker removed from tile {key.Tile}.", $"Marqueur retiré de la case {key.Tile}."),
            0 => Text("Only a connected administrator can clear a site.", "Seul un administrateur connecté peut retirer ce site."),
            2 when settlementName != null => Text(
                $"Cannot clear {settlementName}. Check colony ownership, maps, caravans, quests, trade requests and warrants.",
                $"Impossible de retirer {settlementName}. Vérifiez la faction, les cartes, les caravanes, les quêtes, les demandes commerciales et les mandats."),
            2 => Text("The site changed or is protected. Check for caravans, other objects, colonies or quests.",
                "Le site a changé ou est protégé. Vérifiez les caravanes, les autres objets, les colonies et les quêtes."),
            _ => Text("Removal unconfirmed. Check the world map before trying again.",
                "Retrait non confirmé. Vérifiez la carte du monde avant de réessayer.")
        };
        Messages.Message(message, outcome == 1 ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.RejectInput,
            historical: false);
    }

    internal static int Remove(int id, int tile, int faction, int created) =>
        Execute(new MarkerKey(id, tile, faction, created), false);

    internal static int RemoveRetired(int id, int tile, int faction, int created) =>
        Execute(new MarkerKey(id, tile, faction, created), true);

    private static int Execute(MarkerKey key, bool retired)
    {
        if (!enabled || !Multiplayer.InSession || !Multiplayer.IsHost ||
            !AdminAccess.Authorized(Multiplayer.CurrentPlayer)) return 0;
        WorldObject marker;
        try
        {
            marker = retired ? RetiredSettlement.FindRemovable(key) : MarkerGuard.FindRemovable(key);
        }
        catch (Exception error)
        {
            // A broken modded quest or world object must never bypass the safety checks.
            Log.Warning("[Colony Cleanup] Could not verify the site. " + error.GetType().Name);
            return 2;
        }
        if (marker == null) return 2;

        if (retired)
        {
            // MapParent.Abandon creates another marker. Destroy notifies the faction manager.
            // Use the holder's removal path for an already unloaded site.
            Find.WorldObjects.Remove(marker);
            return !marker.Spawned ? 1 : -1;
        }
        marker.Destroy();
        return marker.Destroyed && !marker.Spawned ? 1 : -1;
    }
}
