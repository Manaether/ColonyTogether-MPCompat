using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_WalkTheWorld
{
    internal static class EdgeUI
    {
        private const float PollInterval = 0.15f;
        private const float ReplyTimeout = 35f;
        private const float RaidTimeout = 120f;
        private const float ReplicaTimeout = 60f;

        private static readonly HashSet<Pawn> edgeLatch = new();
        private static Game game;
        private static int player;
        private static string playerKey;
        private static float nextPoll;
        private static EdgeWindow window;
        private static TravelRequest request;

        internal sealed class TravelRequest
        {
            internal TravelRequest(Map origin, int[] pawns, TravelIntent intent, int targetTileId, float now)
            {
                Origin = origin;
                Pawns = pawns;
                Intent = intent;
                TargetTileId = targetTileId;
                Deadline = now + (intent is TravelIntent.Attack or TravelIntent.AttackFriendly ||
                    SiteTravel.IsSite(intent) ? RaidTimeout : ReplyTimeout);
            }

            internal int CaravanId { get; init; } = -1;
            internal Map Origin { get; }
            internal int[] Pawns { get; }
            internal TravelIntent Intent { get; }
            private int TargetTileId { get; }
            internal float Deadline { get; private set; }
            internal ActionStatus? Status { get; private set; }
            internal int Destination { get; private set; } = -1;
            internal string Reason { get; private set; }
            internal bool FollowView { get; private set; } = true;
            internal Map FocusedMap { get; private set; }
            internal Map ViewedMap => FocusedMap ?? Origin;
            private int previousTile = -1;
            private int[] previousObjects = Array.Empty<int>();

            internal void Receive(ActionStatus status, object result, string reason, float now)
            {
                if (status == ActionStatus.Pending) return;
                Status = status;
                Destination = result is int destinationId ? destinationId : -1;
                Reason = reason;
                if (status == ActionStatus.Completed)
                    Deadline = now + ReplicaTimeout;
                else if (status == ActionStatus.Uncertain)
                    Deadline = Math.Max(Deadline, now + ReplicaTimeout);
            }

            internal bool WaitForReply(float now)
            {
                if (Status.HasValue) return false;
                if (now < Deadline) return true;
                Receive(ActionStatus.Uncertain, null, null, now);
                return false;
            }

            internal bool MatchesDestination(int tile, int id) => tile == TargetTileId &&
                (Status == ActionStatus.Uncertain || (Status == ActionStatus.Completed && id == Destination));

            // A hidden world selector can retain a tile or objects from an earlier visit.
            internal void RememberWorldSelection(WorldSelector selector)
            {
                previousTile = selector.SelectedTile.tileId;
                previousObjects = selector.SelectedObjects.Select(o => o.ID).ToArray();
            }

            internal bool NewWorldSelection(WorldSelector selector)
            {
                if ((selector.SelectedTile.Valid && selector.SelectedTile.tileId != previousTile) ||
                    selector.SelectedObjects.Any(o => o.ID != CaravanId && !previousObjects.Contains(o.ID)))
                    return true;
                // Once cleared, selecting even the same tile or object is a new choice.
                if (selector.SelectedTile.tileId != previousTile || selector.SelectedObjects.Count < previousObjects.Length)
                    RememberWorldSelection(selector);
                return false;
            }

            internal void ObserveView(Map current, bool drawingMap, bool viewedMapLoaded, bool unrelatedSelection,
                bool atDestination = false)
            {
                if (!FollowView) return;
                // DeinitAndRemoveMap forces planet view over maps[0] (or null) when
                // the last traveller leaves. A still-loaded view is a manual switch.
                bool changedView = drawingMap
                    ? current != null && !atDestination && current != ViewedMap
                    : current != null && viewedMapLoaded;
                if (unrelatedSelection || changedView)
                    FollowView = false;
                else if (drawingMap && atDestination)
                    FocusedMap = current; // The destination can be shown before the reply.
                else if (!viewedMapLoaded)
                    FocusedMap = null;
            }

            internal bool AtDestination(Map map) => map != null && Intent != TravelIntent.Trade &&
                map.Tile.tileId == TargetTileId && (Status != ActionStatus.Completed || map.uniqueID == Destination);

            internal void Focus(Map map) => FocusedMap = map;
        }

        internal static void Frame()
        {
            if (Application.isBatchMode)
                return;

            float now = Time.realtimeSinceStartup;
            if (now < nextPoll)
                return;
            nextPoll = now + PollInterval;

            Game current = Current.Game;
            if (current == null || !TryLocalPlayer(out int slot))
            {
                Reset();
                return;
            }

            string key = Multiplayer.PlayerKey(slot);
            if (game != current || player != slot || playerKey != key)
            {
                Reset();
                game = current;
                player = slot;
                playerKey = key;
            }

            edgeLatch.RemoveWhere(pawn => !OnEdge(pawn));

            if (request != null)
            {
                UpdateRequest(now);
                return;
            }

            bool eligible = TrySelection(slot, out Map origin, out Pawn[] pawns, out int targetTileId);
            if (window != null)
            {
                if (!eligible || !window.Matches(origin, targetTileId, pawns))
                    CloseWindow();
                return;
            }

            if (!eligible || pawns.Any(edgeLatch.Contains) || Find.WindowStack.WindowsForcePause)
                return;

            foreach (Pawn pawn in pawns)
                edgeLatch.Add(pawn);

            var offer = SettlementTravel.Offer(targetTileId, pawns);
            if (offer.HasValue && !offer.Value.SiteAction.HasValue && VehicleTravel.Is(pawns[0]))
            {
                ShowFailure(Refusal(-21));
                return;
            }
            window = new EdgeWindow(origin, targetTileId, pawns, offer);
            Find.WindowStack.Add(window);
        }

        private static bool TryLocalPlayer(out int slot)
        {
            slot = -1;
            if (!Multiplayer.InSession)
                return false;

            slot = Multiplayer.LocalPlayer;
            var local = Multiplayer.Player(slot);
            return local != null && local.Connected && !local.IsSpectator;
        }

        private static bool TrySelection(int slot, out Map origin, out Pawn[] pawns, out int targetTileId)
        {
            origin = Find.CurrentMap;
            pawns = null;
            targetTileId = -1;
            if (origin == null || !WorldRendererUtility.DrawingMap || Find.Selector == null)
                return false;

            var selected = Find.Selector.SelectedPawns;
            if (selected.Count < 1 || selected.Count > Route.MaxPawns ||
                Find.Selector.SelectedObjects.Count != selected.Count)
                return false;

            pawns = selected.OrderBy(pawn => pawn.thingIDNumber).ToArray();
            return Route.TryTarget(origin, pawns, out targetTileId) &&
                pawns.All(pawn => Multiplayer.CanControl(slot, pawn));
        }

        private static bool OnEdge(Pawn pawn)
        {
            if (!pawn.Spawned || pawn.Map == null)
                return false;

            return Route.Departure(pawn, pawn.Map) != Direction8Way.Invalid;
        }

        internal static void Confirm(EdgeWindow source, TravelIntent intent)
        {
            if (!ReferenceEquals(window, source) || request != null)
                return;

            CloseWindow();
            if (Current.Game != game || !TryLocalPlayer(out int slot) || slot != player ||
                Multiplayer.PlayerKey(slot) != playerKey ||
                !TrySelection(slot, out Map origin, out Pawn[] pawns, out int targetTileId) ||
                !source.Matches(origin, targetTileId, pawns))
            {
                ShowFailure(Text("The edge or selection changed.", "Le bord ou la sélection a changé."));
                return;
            }

            VisitOffer? offer = SettlementTravel.Offer(targetTileId, pawns);
            bool settlementIntent = intent != TravelIntent.Walk;
            if (offer.HasValue != settlementIntent || !source.MatchesOffer(offer))
            {
                ShowFailure(Refusal(SiteTravel.IsSite(intent) ? -24 : -9));
                return;
            }

            int denial = offer is VisitOffer visit ? SettlementTravel.Check(visit, intent, visit.SettlementId, visit.FactionId) : 0;
            if (denial != 0)
            {
                ShowFailure(Refusal(denial));
                return;
            }

            var submitted = new TravelRequest(origin, pawns.Select(pawn => pawn.thingIDNumber).ToArray(),
                intent, targetTileId, Time.realtimeSinceStartup);
            submitted.RememberWorldSelection(Find.WorldSelector);
            request = submitted;
            try
            {
                Startup.Submit(origin, targetTileId, submitted.Pawns, intent, offer?.SettlementId ?? -1,
                    offer?.FactionId ?? -1, (status, result, reason) =>
                    {
                        if (ReferenceEquals(request, submitted))
                            submitted.Receive(status, result, reason, Time.realtimeSinceStartup);
                    });
            }
            catch (Exception error)
            {
                submitted.Receive(ActionStatus.Uncertain, null, null, Time.realtimeSinceStartup);
                Log.Warning("[MPCompat_WalkTheWorld] Travel request failed: " + error.Message);
            }
        }

        internal static void RequestCaravan(string action, int caravanId, int tileId, int[] ids)
        {
            if (request != null) return;
            var submitted = new TravelRequest(null, ids, TravelIntent.Walk, tileId, Time.realtimeSinceStartup)
                { CaravanId = caravanId };
            request = submitted;
            try
            {
                Multiplayer.RequestAction(action, 1, new object[] { caravanId, tileId, ids }, (status, result, reason) =>
                {
                    if (ReferenceEquals(request, submitted))
                        submitted.Receive(status, result, reason, Time.realtimeSinceStartup);
                });
            }
            catch (Exception error)
            {
                submitted.Receive(ActionStatus.Uncertain, null, null, Time.realtimeSinceStartup);
                Log.Warning("[MPCompat_WalkTheWorld] Caravan request failed: " + error.Message);
            }
        }

        private static void UpdateRequest(float now)
        {
            TravelRequest pending = request;
            Map current = Find.CurrentMap;
            bool drawingMap = WorldRendererUtility.DrawingMap;
            bool unrelatedSelection = drawingMap
                ? Find.Selector.SelectedObjects.Any(selected => selected is not Pawn pawn ||
                    Array.BinarySearch(pending.Pawns, pawn.thingIDNumber) < 0)
                : pending.NewWorldSelection(Find.WorldSelector);
            pending.ObserveView(current, drawingMap, pending.ViewedMap != null && Find.Maps.Contains(pending.ViewedMap),
                unrelatedSelection, drawingMap && pending.AtDestination(current));
            if (pending.WaitForReply(now)) return;

            if (pending.Status is not (ActionStatus.Completed or ActionStatus.Uncertain))
            {
                string reason = string.IsNullOrWhiteSpace(pending.Reason) ?
                    Text("The host could not confirm travel.", "L’hôte n’a pas pu confirmer le déplacement.") : pending.Reason;
                FinishWithFailure(CheckCaravan(pending, reason));
                return;
            }

            if (pending.Status == ActionStatus.Completed && pending.Destination < 0)
            {
                FinishWithFailure(Refusal(pending.Destination));
                return;
            }

            if (pending.Intent == TravelIntent.Trade)
            {
                UpdateTrade(pending, now);
                return;
            }

            foreach (Map destination in Find.Maps)
            {
                if (destination.Disposed || !pending.MatchesDestination(destination.Tile.tileId, destination.uniqueID))
                    continue;

                // CT can create the map replica before applying its pawn snapshots.
                var arrived = ArrivedGroup(pending.Pawns, destination.mapPawns.AllPawnsSpawned);
                if (arrived != null)
                {
                    if (pending.FollowView)
                    {
                        var leader = arrived.FirstOrDefault(p => p.RaceProps?.Humanlike == true) ?? arrived[0];
                        if (!TryFocus(destination, leader))
                        {
                            // Retry only the local camera, never the multiplayer action.
                            if (now < pending.Deadline) return;
                            ShowHint(Text("The group arrived. Open the destination map to see it.",
                                "Le groupe est arrivé. Ouvrez la carte de destination pour le voir."));
                        }
                    }
                    request = null;
                    foreach (Pawn pawn in arrived)
                    {
                        if (OnEdge(pawn))
                            edgeLatch.Add(pawn);
                    }
                    if (pending.Intent is TravelIntent.Attack or TravelIntent.AttackFriendly)
                    {
                        ShowHint(Text("After winning the raid, reform the caravan to take your group and loot.",
                            "Après la victoire, reformez la caravane pour repartir avec le groupe et le butin."));
                    }
                    return;
                }

                // Open a preview only for a host-confirmed map. An uncertain reply
                // needs the complete observed party before anything changes on screen.
                if (pending.Status == ActionStatus.Completed && pending.FollowView && pending.FocusedMap == null)
                {
                    if (TryFocus(destination, null))
                        pending.Focus(destination);
                    break;
                }
            }

            if (now >= pending.Deadline)
                FinishWithoutReplica(pending, Text("Travel completed, but the destination group is still unavailable.",
                    "Le déplacement est terminé, mais le groupe à destination n’est pas encore disponible."));
        }

        private static bool TryFocus(Map destination, Pawn leader)
        {
            if (LongEventHandler.AnyEventNowOrWaiting || Current.ProgramState != ProgramState.Playing)
                return false;
            if (leader != null)
                CameraJumper.TryJumpAndSelect(leader, CameraJumper.MovementMode.Cut);
            else if (!WorldRendererUtility.DrawingMap || Find.CurrentMap != destination)
                CameraJumper.TryJump(destination.Center, destination);
            return WorldRendererUtility.DrawingMap && Find.CurrentMap == destination &&
                (leader == null || Find.Selector.IsSelected(leader));
        }

        internal static Pawn[] ArrivedGroup(int[] expected, IEnumerable<Pawn> spawned)
        {
            Pawn[] arrived = spawned.Where(pawn => Array.BinarySearch(expected, pawn.thingIDNumber) >= 0)
                .OrderBy(pawn => pawn.thingIDNumber).ToArray();
            return expected.SequenceEqual(arrived.Select(pawn => pawn.thingIDNumber)) ? arrived : null;
        }

        // The host has verified the full manifest. The guest only submitted the selected
        // colonists, so allow up to one additional animal per rider on that exact caravan.
        internal static bool MatchesTrade(int[] selected, List<Pawn> members)
        {
            if (members.Count < selected.Length || members.Count > selected.Length * 2) return false;
            var missing = new HashSet<int>(selected);
            var seen = new HashSet<int>();
            foreach (var member in members)
            {
                if (member == null || !seen.Add(member.thingIDNumber)) return false;
                if (!missing.Remove(member.thingIDNumber) && member.RaceProps?.Animal != true) return false;
            }
            return missing.Count == 0;
        }

        private static void UpdateTrade(TravelRequest pending, float now)
        {
            var caravans = Find.WorldObjects.AllWorldObjects.OfType<Caravan>()
                .Where(candidate => pending.MatchesDestination(candidate.Tile.tileId, candidate.ID) &&
                    MatchesTrade(pending.Pawns, candidate.PawnsListForReading))
                .Take(2).ToArray();
            if (caravans.Length == 1)
            {
                request = null;
                if (pending.FollowView)
                    CameraJumper.TryJumpAndSelect(caravans[0]);
                ShowHint(Text("Use the caravan’s Trade command at the settlement.",
                    "Utilisez la commande Commercer de la caravane dans la colonie."));
                return;
            }

            if (now >= pending.Deadline)
            {
                FinishWithoutReplica(pending, Text("The caravan was formed, but it is still unavailable here.",
                    "La caravane a été formée, mais elle n’est pas encore disponible ici."));
            }
        }

        private static void FinishWithoutReplica(TravelRequest pending, string confirmedMessage)
        {
            if (pending.Status == ActionStatus.Completed)
            {
                FinishWithFailure(CheckCaravan(pending, confirmedMessage));
                return;
            }

            string reason = string.IsNullOrWhiteSpace(pending.Reason) ?
                Text("The host did not confirm travel.", "L’hôte n’a pas confirmé le déplacement.") : pending.Reason;
            FinishWithFailure(reason + " " + Text("Check the party and world map before trying again.",
                "Vérifiez le groupe et la carte du monde avant de réessayer."));
        }

        private static string CheckCaravan(TravelRequest pending, string message) =>
            pending.Intent == TravelIntent.Walk ? message : message + " " +
                Text("Check the world map before trying again.", "Vérifiez la carte du monde avant de réessayer.");

        private static string Refusal(int code) => code switch
        {
            -2 => Text("You cannot control every pawn in this group.", "Vous ne contrôlez pas tous les colons du groupe."),
            -3 => Text("The group is no longer at the same valid edge.", "Le groupe n’est plus au même bord valide."),
            -4 => Text("The destination is occupied or unsupported.", "La destination est occupée ou non prise en charge."),
            -24 => Text("Site unavailable. Check the objective, colony access and entry cooldown.",
                "Site indisponible. Vérifiez l’objectif, les droits de la colonie et le délai d’entrée."),
            -5 => Text("The destination could not be generated.", "La carte de destination n’a pas pu être générée."),
            -6 => Text("No safe arrival cell was found.", "Aucune case d’arrivée sûre n’a été trouvée."),
            -9 => Text("This settlement has changed or is unavailable.", "Cette colonie a changé ou n’est plus disponible."),
            -10 => Text("Trade is unavailable or the group has no eligible negotiator.",
                "Le commerce est indisponible ou le groupe n’a aucun négociateur apte."),
            -11 => Text("The settlement cannot be attacked now. Check its relations and attack cooldown.",
                "La colonie ne peut pas être attaquée pour le moment. Vérifiez les relations et le délai entre deux attaques."),
            -13 => Text("Cannot leave this map by that route. Try forming a caravan.",
                "Ce trajet est indisponible depuis cette carte. Essayez de former une caravane."),
            -14 => Text("Visit unavailable. Check the alliance, loaded settlement and entry cooldown.",
                "Visite indisponible. Vérifiez l’alliance, le chargement de la colonie et le délai d’entrée."),
            -15 => Text("Put down carried items or pawns before walking out.",
                "Déposez les objets ou les personnages portés avant de partir."),
            -21 => Text("Select one crewed ground vehicle. Use a caravan for settlement visits, raids or mixed groups.",
                "Sélectionnez un véhicule terrestre avec équipage. Utilisez une caravane pour les visites, raids ou groupes mixtes."),
            -22 => Text("Check the driver, fuel and passengers. Everyone aboard must belong to your colony.",
                "Vérifiez le pilote, le carburant et les passagers. Tous les occupants doivent appartenir à votre colonie."),
            -26 => Text("Vehicle overloaded. Check the Cargo tab and unload items outside the vehicle. Cabin goods count too.",
                "Véhicule surchargé. Vérifiez le chargement et déposez des objets à l’extérieur. Le contenu de la cabine compte aussi."),
            -27 => Text("This vehicle cannot cross the terrain on the current or destination world tile.",
                "Ce véhicule ne peut pas traverser le terrain de la tuile actuelle ou de destination."),
            -25 => Text("No usable vehicle routes on the destination map. Try again shortly or choose another tile.",
                "Aucun itinéraire praticable à destination. Réessayez dans un instant ou choisissez une autre tuile."),
            -23 => Text("No clear landing with a vehicle route inland. The vehicle has not departed.",
                "Aucune zone d’arrivée avec un passage vers l’intérieur de la carte. Le véhicule n’est pas parti."),
            -20 => Text("The caravan moved or its members changed. Select it again on the world map.",
                "La caravane a bougé ou sa composition a changé. Sélectionnez-la à nouveau sur la carte du monde."),
            -19 => Text("ColonyTogether delays entry here. Wait for the map to resume or use a regular caravan.",
                "ColonyTogether diffère cette arrivée. Attendez la reprise ou utilisez une caravane classique."),
            -18 => Text("The destination is frozen. Wait for it to resume before leaving.",
                "La carte de destination est gelée. Attendez sa reprise avant de partir."),
            -17 => Text("The mount is unavailable or changed. Check the rider and mount before travelling.",
                "La monture a changé ou est indisponible. Vérifiez le cavalier et sa monture avant de partir."),
            -16 => Text("The group is still in a caravan. Check its route on the world map before trying again.",
                "Le groupe est encore en caravane. Vérifiez son trajet sur la carte du monde avant de réessayer."),
            -7 or -12 => Text("Travel may have started. Check the party and world map before trying again.",
                "Départ incertain. Vérifiez le groupe et la carte du monde avant de réessayer."),
            _ => Text("The host could not complete this travel request.", "L’hôte n’a pas pu effectuer ce déplacement."),
        };

        private static void FinishWithFailure(string message)
        {
            request = null;
            ShowFailure(message);
        }

        private static void ShowFailure(string message) =>
            Messages.Message(message, MessageTypeDefOf.RejectInput, historical: false);

        private static void ShowHint(string message) =>
            Messages.Message(message, MessageTypeDefOf.NeutralEvent, historical: false);

        private static void Reset()
        {
            CloseWindow();
            request = null;
            edgeLatch.Clear();
            game = null;
            playerKey = null;
        }

        private static void CloseWindow()
        {
            EdgeWindow closing = window;
            window = null;
            if (closing != null)
                closing.Close(doCloseSound: false);
        }

        internal static void Closed(EdgeWindow closed)
        {
            if (ReferenceEquals(window, closed))
                window = null;
        }

        internal static string Text(string english, string french) =>
            LanguageDatabase.activeLanguage?.folderName.StartsWith("French", StringComparison.OrdinalIgnoreCase) == true
                ? french
                : english;
    }

    internal sealed class EdgeWindow : Window
    {
        private readonly Map origin;
        private readonly int target;
        private readonly Pawn[] pawns;
        private readonly VisitOffer? offer;
        private bool confirmingAttack;

        internal EdgeWindow(Map origin, int target, Pawn[] pawns, VisitOffer? offer)
        {
            this.origin = origin;
            this.target = target;
            this.pawns = pawns;
            this.offer = offer;
            closeOnAccept = false;
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = false;
        }

        public override Vector2 InitialSize => offer.HasValue ? new(490f, 230f) : new(450f, 190f);

        internal bool Matches(Map map, int targetTileId, Pawn[] group) =>
            map == origin && targetTileId == target && pawns.SequenceEqual(group, ReferenceEqualityComparer.Instance);

        internal bool MatchesOffer(VisitOffer? current) =>
            offer?.SettlementId == current?.SettlementId && offer?.FactionId == current?.FactionId &&
            offer?.Hostile == current?.Hostile && offer?.PlayerVisit == current?.PlayerVisit &&
            offer?.SiteAction == current?.SiteAction;

        public override void DoWindowContents(Rect inRect)
        {
            string names = string.Join(", ", pawns.Select(pawn => pawn.LabelShort));
            if (offer is VisitOffer visit)
            {
                if (visit.SiteAction is TravelIntent intent) DrawSite(inRect, visit, intent, names);
                else DrawSettlement(inRect, visit, names);
                return;
            }

            string label = EdgeUI.Text($"Travel to adjacent tile {target} with the selected group?",
                $"Rejoindre la tuile voisine {target} avec la sélection actuelle ?");
            Widgets.Label(new Rect(0f, 4f, inRect.width, 82f), label + "\n" + names);

            float width = (inRect.width - 12f) / 2f;
            float y = inRect.height - 36f;
            if (Widgets.ButtonText(new Rect(0f, y, width, 36f), EdgeUI.Text("Stay here", "Rester ici")))
                Close();
            if (Widgets.ButtonText(new Rect(width + 12f, y, width, 36f), EdgeUI.Text("Confirm travel", "Confirmer le déplacement")))
                EdgeUI.Confirm(this, TravelIntent.Walk);
        }

        private void DrawSite(Rect rect, VisitOffer visit, TravelIntent intent, string names)
        {
            string title = string.IsNullOrEmpty(visit.FactionName) ? visit.Label : $"{visit.Label} ({visit.FactionName})";
            bool attack = intent == TravelIntent.AttackSite;
            string detail = attack
                ? EdgeUI.Text("Entering counts as an attack and can change faction relations.",
                    "Entrer compte comme une attaque et peut modifier les relations avec la faction.")
                : EdgeUI.Text("Enter this site as a caravan?", "Entrer sur ce site en caravane ?");
            float y = rect.height - 36f, width = (rect.width - 12f) / 2f;
            Widgets.Label(new Rect(0f, 4f, rect.width, y - 8f), title + "\n" + names + "\n" + detail);
            if (Widgets.ButtonText(new Rect(0f, y, width, 36f), EdgeUI.Text("Stay here", "Rester ici")))
                Close();
            string label = !attack ? EdgeUI.Text("Enter site", "Entrer sur le site") :
                confirmingAttack ? EdgeUI.Text("Confirm attack", "Confirmer l’attaque") : EdgeUI.Text("Attack", "Attaquer");
            if (Widgets.ButtonText(new Rect(width + 12f, y, width, 36f), label))
            {
                if (attack && !confirmingAttack) confirmingAttack = true;
                else EdgeUI.Confirm(this, intent);
            }
        }

        private void DrawSettlement(Rect inRect, VisitOffer visit, string names)
        {
            string settlement = $"{visit.Label} ({visit.FactionName})";
            float y = inRect.height - 36f;
            if (visit.PlayerVisit)
            {
                string question = EdgeUI.Text("Requires an alliance and a loaded colony map.",
                    "Une alliance et une carte de colonie chargée sont nécessaires.");
                Widgets.Label(new Rect(0f, 4f, inRect.width, y - 8f), settlement + "\n" + names + "\n" + question);
                float width = (inRect.width - 12f) / 2f;
                if (Widgets.ButtonText(new Rect(0f, y, width, 36f), EdgeUI.Text("Stay here", "Rester ici")))
                    Close();
                if (Widgets.ButtonText(new Rect(width + 12f, y, width, 36f),
                    EdgeUI.Text("Visit allied colony", "Visiter la colonie alliée")))
                    EdgeUI.Confirm(this, TravelIntent.VisitAlly);
                return;
            }
            if (confirmingAttack)
            {
                string prompt = EdgeUI.Text($"Attack {settlement} with this group?", $"Attaquer {settlement} avec ce groupe ?");
                if (!visit.Hostile)
                {
                    prompt += "\n" + EdgeUI.Text("This attack will make the faction hostile.",
                        "Cette attaque rendra la faction hostile.");
                }

                Widgets.Label(new Rect(0f, 4f, inRect.width, y - 8f), prompt + "\n" + names);
                float width = (inRect.width - 12f) / 2f;
                if (Widgets.ButtonText(new Rect(0f, y, width, 36f), EdgeUI.Text("Back", "Retour")))
                    confirmingAttack = false;
                if (Widgets.ButtonText(new Rect(width + 12f, y, width, 36f),
                    EdgeUI.Text("Confirm attack", "Confirmer l’attaque")))
                    EdgeUI.Confirm(this, visit.Hostile ? TravelIntent.Attack : TravelIntent.AttackFriendly);
                return;
            }

            string detail = visit.Trade || visit.Attack ? names : names + "\n" +
                EdgeUI.Text("Trade and attack are unavailable.", "Commerce et attaque indisponibles.");
            Widgets.Label(new Rect(0f, 4f, inRect.width, y - 8f), settlement + "\n" + detail);

            int actions = 1 + (visit.Trade ? 1 : 0) + (visit.Attack ? 1 : 0);
            float actionWidth = (inRect.width - 12f * (actions - 1)) / actions;
            float nextX = actionWidth + 12f;
            if (Widgets.ButtonText(new Rect(0f, y, actionWidth, 36f), EdgeUI.Text("Stay here", "Rester ici")))
                Close();
            if (visit.Trade)
            {
                if (Widgets.ButtonText(new Rect(nextX, y, actionWidth, 36f), EdgeUI.Text("Trade", "Commercer")))
                    EdgeUI.Confirm(this, TravelIntent.Trade);
                nextX += actionWidth + 12f;
            }
            if (visit.Attack && Widgets.ButtonText(new Rect(nextX, y, actionWidth, 36f), EdgeUI.Text("Attack", "Attaquer")))
                confirmingAttack = true;
        }

        public override void PostClose()
        {
            base.PostClose();
            EdgeUI.Closed(this);
        }
    }
}
