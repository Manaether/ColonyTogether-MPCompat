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

internal sealed class Retrofit
{
    private static readonly Type vehicleType = Bridge.Vf("Vehicles.VehiclePawn");
    private static readonly Type portalType = Bridge.Vif("SimplePortalLib.CompSimplePortal");
    private static readonly FieldInfo link = AccessTools.Field(portalType, "linkedPortal");
    private static readonly FieldInfo pather = AccessTools.Field(vehicleType, "vehiclePather");
    private static readonly PropertyInfo moving = AccessTools.Property(pather.FieldType, "Moving");
    private static readonly PropertyInfo drafted = AccessTools.Property(vehicleType, "Drafted");
    private static readonly PropertyInfo aboard = AccessTools.Property(vehicleType, "AllPawnsAboard");
    private static readonly PropertyInfo size = AccessTools.Property(Bridge.Vif("RVwithPD.CompProperties_RVwitPD"), "MapSize");
    private static readonly MethodInfo enabled = AccessTools.Method(Bridge.Vif("VehicleManager"), "InteriorEnabled", new[] { typeof(string) });
    private static readonly MethodInfo init = AccessTools.Method(Bridge.Vif("RVwithPD.CompRVwithPD"), "initPD", Type.EmptyTypes);
    private static readonly MethodInfo dirty = AccessTools.Method(Bridge.Ct("NativeJournal"), "MarkDirty", new[] { typeof(IEnumerable<Thing>) });
    private static string action, addBoxAction, upgradeAction;
    private readonly Game game = Current.Game;
    private readonly int mapId, pawnId, factionId, width, height;
    private readonly string label;
    private readonly Map existing;
    private readonly int[] upgrade;
    private readonly string changes;
    private bool sent;

    private Retrofit(Pawn pawn, IntVec3 floor)
    {
        mapId = pawn.Map.uniqueID;
        pawnId = pawn.thingIDNumber;
        factionId = pawn.Faction.loadID;
        width = floor.x;
        height = floor.z;
        label = pawn.LabelShort;
        existing = Bridge.Interior(pawn);
    }

    private Retrofit(Pawn pawn, Map map, InteriorUpgrade update) : this(pawn, map.Size)
    {
        upgrade = update.Preview;
        changes = update.MoveCab
            ? Text("Move the existing cab door to the right wall.", "Déplacer l’accès à la cabine sur la paroi droite.")
            : Text($"Remove {update.Count} factory partition tiles.", $"Retirer {update.Count} cases de cloison d’origine.");
    }

    internal static void Install(Harmony h)
    {
        if (link == null || moving == null || drafted == null || aboard == null || size == null ||
            enabled == null || init == null || dirty == null) throw new MissingMemberException("Interior creation");
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(Retrofit), nameof(Confirm)), "retrofit confirmation");
        Bridge.Require(Multiplayer.RegisterWindowRule(typeof(Prompt), "local"), "retrofit dialog");
        action = Multiplayer.RegisterAction(typeof(Retrofit), nameof(Create), 1, ActionPolicy.None);
        Bridge.Require(action, "create interior");
        addBoxAction = Multiplayer.RegisterAction(typeof(Retrofit), nameof(Equip), 1, ActionPolicy.None);
        Bridge.Require(addBoxAction, "add cargo box");
        InteriorUpgrade.VerifyBindings();
        upgradeAction = Multiplayer.RegisterAction(typeof(Retrofit), nameof(Upgrade), 1, ActionPolicy.CancelNullArguments);
        Bridge.Require(upgradeAction, "update existing interior");
        h.Patch(init, prefix: new HarmonyMethod(typeof(Retrofit), nameof(Begin)),
            postfix: new HarmonyMethod(typeof(Retrofit), nameof(Finish)),
            finalizer: new HarmonyMethod(typeof(Retrofit), nameof(End)));
        h.Patch(AccessTools.Method(init.DeclaringType, "CompGetGizmosExtra"),
            postfix: new HarmonyMethod(typeof(Retrofit), nameof(Append)));
    }

    // Native auto-generation on new vehicles must use the vehicle's colony too.
    private static bool Begin(ThingComp __instance, out Hull.Generation __state)
    {
        __state = null;
        if (!Bridge.Active) return true;
        if (!Bridge.Host || __instance.parent is not Pawn pawn || pawn.Faction?.def?.isPlayer != true ||
            Find.Maps.Count > sbyte.MaxValue || !Unlinked(pawn, Find.Maps)) return false;
        var scope = Multiplayer.ColonyScope(pawn.Faction);
        try
        {
            if (Faction.OfPlayer != pawn.Faction) return false;
            __state = new Hull.Generation(__instance, scope);
            return true;
        }
        finally
        {
            if (__state == null) scope?.Dispose();
        }
    }

    private static void Finish(Hull.Generation __state) => __state?.Complete();
    private static void End(Hull.Generation __state) => __state?.Dispose();

    internal static bool Unlinked(Pawn pawn, IEnumerable<Map> maps) =>
        Bridge.Interior(pawn) == null && !maps.Any(map => Bridge.Vehicle(map) == pawn);

    internal static bool Parked(bool pathKnown, bool drafted, bool moving, bool forming, int occupants) =>
        pathKnown && !drafted && !moving && !forming && occupants == 0;

    internal static bool Stationary(Pawn pawn, bool requireEmpty = false)
    {
        var path = pather.GetValue(pawn);
        return Parked(path != null, drafted.GetValue(pawn) is not false,
            path == null || moving.GetValue(path) is not false, CargoBox.Packing(pawn),
            requireEmpty ? (aboard.GetValue(pawn) as ICollection)?.Count ?? -1 : 0);
    }

    private static bool Empty(Pawn pawn) => Stationary(pawn, requireEmpty: true);

    private static ThingComp Portal(ThingWithComps thing) => thing?.AllComps?.FirstOrDefault(portalType.IsInstanceOfType);

    private static bool Candidate(Pawn pawn, out IntVec3 floor)
    {
        floor = default;
        if (pawn == null || !vehicleType.IsInstanceOfType(pawn) || !pawn.Spawned || pawn.Destroyed || pawn.Dead ||
            pawn.Faction?.def?.isPlayer != true || pawn.Map.Parent is not Settlement || pawn.Map.ParentFaction != pawn.Faction ||
            Hull.Definition(pawn) == null || Bridge.Component(pawn) is not { } comp ||
            Bridge.Interior(pawn) != null || Portal(pawn) is not { } portal || link.GetValue(portal) != null ||
            enabled.Invoke(null, new object[] { pawn.def.defName }) is not true) return false;
        floor = (IntVec3)size.GetValue(comp.props);
        return floor.x >= 2 && floor.z >= 2;
    }

    private static string Text(string en, string fr) =>
        LanguageDatabase.activeLanguage?.folderName?.StartsWith("French", StringComparison.OrdinalIgnoreCase) == true ? fr : en;

    private static IEnumerable<Gizmo> Append(IEnumerable<Gizmo> __result, ThingComp __instance)
    {
        foreach (var gizmo in __result)
        {
            // Do not expose a second, unchecked create or destroy path in multiplayer dev mode.
            if (DebugSettings.ShowDevGizmos && Bridge.Active && gizmo is Command_Action debug &&
                (debug.action?.Method == init || debug.defaultLabel == "RVwithPD.DisposePD".Translate().ToString()))
                continue;
            yield return gizmo;
        }
        if (!Startup.Ready || !Bridge.Active || __instance.parent is not Pawn pawn ||
            pawn.Faction != Faction.OfPlayer || !pawn.Spawned || pawn.Dead) yield break;
        var interior = Bridge.Interior(pawn);
        IntVec3 floor = default;
        if (interior == null)
        {
            if (!Candidate(pawn, out floor)) yield break;
        }
        else
        {
            if (CabinEntry.For(pawn, interior) is { } access)
                yield return new CabinEntry(pawn, access).Command();
            if (CargoStorageTab.Shelf(pawn) is { } shelf)
                yield return new CargoUnload(pawn, shelf).Command();
            if (pawn.Map.Parent is not Settlement || pawn.Map.ParentFaction != pawn.Faction ||
                !Hull.HasInterior(pawn)) yield break;
            if (InteriorUpgrade.Inspect(pawn, interior) is { } update)
            {
                var request = new Retrofit(pawn, interior, update);
                var upgradeCommand = new Command_Action
                {
                    defaultLabel = Text("Update interior", "Moderniser l’intérieur"),
                    defaultDesc = request.changes + Text(" Keep this map, furniture and cargo.",
                        " Conserver la carte, le mobilier et la cargaison."),
                    icon = TexCommand.Install,
                    action = request.Confirm
                };
                if (!Empty(pawn))
                    upgradeCommand.Disable(ParkingHint());
                else if (update.Obstruction() is { IsValid: true } cell)
                    upgradeCommand.Disable(Text($"Clear tile ({cell.x}, {cell.z}), including wall attachments and active jobs.",
                        $"Libérez la case ({cell.x}, {cell.z}), y compris les objets muraux et les tâches en cours."));
                yield return upgradeCommand;
            }
            if (CargoBox.Present(interior)) yield break;
        }
        var command = new Command_Action
        {
            defaultLabel = interior == null ? Text("Retrofit interior", "Aménager l’intérieur") :
                Text("Add cargo box", "Ajouter un coffre"),
            defaultDesc = interior == null ? Text($"Create a shaped interior up to {floor.x} × {floor.z} with a cargo box.",
                $"Créer un intérieur de {floor.x} × {floor.z} maximum avec un coffre.") :
                Text("Fit a cargo box on an empty tile. Preserve the existing interior.",
                    "Placer un coffre sur une case libre en conservant l’intérieur actuel."),
            icon = TexCommand.ForbidOff,
            action = new Retrofit(pawn, floor).Confirm
        };
        if (!Empty(pawn)) command.Disable(ParkingHint());
        yield return command;
    }

    private static string ParkingHint() => Text("Park, undraft and empty the seats. Cancel caravan formation first.",
        "Stationnez le véhicule, démobilisez-le et videz les sièges. Annulez la formation de caravane.");

    private sealed class Prompt : Dialog_MessageBox
    {
        internal Prompt(string text, Action accept, bool update = false)
            : base(text, update ? Text("Update", "Moderniser") : Text("Retrofit", "Aménager"), accept, "Cancel".Translate())
        {
            forcePause = false;
            closeOnCancel = true;
        }
    }

    private void Confirm()
    {
        if (sent || !Bridge.Active || game != Current.Game) return;
        if (upgrade != null)
        {
            Find.WindowStack.Add(new Prompt(Text(
                $"Update {label}? {changes}\n\nThe {width - 2} × {height - 2} floor, furniture and cargo stay in place. Keep a backup before saving.",
                $"Moderniser {label} ? {changes}\n\nLe sol de {width - 2} × {height - 2}, le mobilier et la cargaison restent en place. Gardez une copie de la sauvegarde."), Submit, true));
            return;
        }
        Find.WindowStack.Add(new Prompt(existing == null ? Text(
            $"Create a permanent interior up to {width} × {height} in {label}? Keep a backup before saving.",
            $"Créer un intérieur permanent de {width} × {height} maximum dans {label} ? Gardez une copie de la sauvegarde.") :
            Text($"Add a cargo box to the existing interior of {label}? The floor plan will stay unchanged.",
                $"Ajouter un coffre dans {label} sans modifier l’intérieur existant ?"), Submit));
    }

    private void Submit()
    {
        if (sent || !Bridge.Active || game != Current.Game) return;
        sent = true;
        if (upgrade != null)
            Multiplayer.RequestAction(upgradeAction, 1, new object[] { mapId, pawnId, factionId, existing.uniqueID, upgrade }, Completed);
        else if (existing != null)
            Multiplayer.RequestAction(addBoxAction, 1, new object[] { mapId, pawnId, factionId, existing.uniqueID }, Completed);
        else
            Multiplayer.RequestAction(action, 1, new object[] { mapId, pawnId, factionId, width, height }, Completed);
    }

    private void Completed(ActionStatus status, object result, string reason)
    {
        if (game != Current.Game || status == ActionStatus.Pending) return;
        int code = status == ActionStatus.Completed && result is int value ? value : -1;
        string message = code switch
        {
            1 when upgrade != null => Text($"Interior updated in {label}.", $"Intérieur modernisé dans {label}."),
            0 when upgrade != null => Text("Update cancelled. Check the vehicle, ownership, wall attachments and occupied tiles.",
                "Modernisation annulée. Vérifiez le véhicule, sa colonie, les objets muraux et les cases occupées."),
            _ when upgrade != null => Text("Update unconfirmed. Check the interior and host log before saving.",
                "Modernisation non confirmée. Vérifiez l’intérieur et le journal du serveur avant de sauvegarder."),
            1 when existing != null => Text($"Cargo box ready in {label}.", $"Coffre installé dans {label}."),
            1 => Text($"Interior ready in {label}.", $"Intérieur prêt dans {label}."),
            0 when existing != null => Text("Check ownership and clear two adjacent interior floor tiles.",
                "Vérifiez la colonie et libérez deux cases adjacentes dans l’intérieur."),
            0 => Text("Check colony ownership, seats, location and interior settings.",
                "Vérifiez la colonie, les sièges, la position et les paramètres de l’intérieur."),
            _ => Text("Interior creation unconfirmed. Check the host log before saving.",
                "Création non confirmée. Vérifiez le journal du serveur avant de sauvegarder.")
        };
        Messages.Message(message, code == 1 ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.RejectInput, historical: false);
    }

    internal static int Create(int mapId, int pawnId, int factionId, int width, int height) =>
        Execute(mapId, pawnId, factionId, width, height, null);

    internal static int Equip(int mapId, int pawnId, int factionId, int interiorId) =>
        Execute(mapId, pawnId, factionId, 0, 0, interiorId);

    internal static int Upgrade(int mapId, int pawnId, int factionId, int interiorId, int[] preview) =>
        preview is { Length: >= 3 and <= 64 } ? Execute(mapId, pawnId, factionId, 0, 0, interiorId, preview) : 0;

    private static int Execute(int mapId, int pawnId, int factionId, int width, int height, int? interiorId, int[] preview = null)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread || Current.ProgramState != ProgramState.Playing ||
            Scribe.mode != LoadSaveMode.Inactive || MapGenerator.mapBeingGenerated != null ||
            LongEventHandler.AnyEventNowOrWaiting || (interiorId == null && Find.Maps.Count > sbyte.MaxValue)) return 0;
        try
        {
            var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && !m.Disposed && !m.IsPocketMap);
            var pawn = map?.mapPawns.AllPawnsSpawned.SingleOrDefault(p => p.thingIDNumber == pawnId);
            if (pawn?.Faction?.loadID != factionId || !Bridge.Authorized(Multiplayer.CurrentPlayer, pawn, out int colony)) return 0;
            using var scope = Multiplayer.ColonyScope(pawn.Faction);
            if (Faction.OfPlayer != pawn.Faction || !Bridge.MapAllowed(map, pawn.Faction, colony) ||
                map.Parent is not Settlement || map.ParentFaction != pawn.Faction || !map.IsPlayerHome ||
                !vehicleType.IsInstanceOfType(pawn) || !Empty(pawn)) return 0;
            if (interiorId.HasValue)
            {
                var existing = Bridge.Interior(pawn);
                if (existing == null || existing.uniqueID != interiorId.Value || !Find.Maps.Contains(existing) ||
                    Portal(pawn) is not { } entry || link.GetValue(entry) is not ThingWithComps gate ||
                    gate.Map != existing || Portal(gate) is not { } reverseGate || link.GetValue(reverseGate) != pawn)
                    return 0;
                if (preview != null)
                    return gate is Building door && Ownership.VehicleOwner(pawn, existing) == colony &&
                        InteriorUpgrade.Inspect(pawn, existing)?.Apply(door, preview) == true ? 1 : 0;
                return CargoBox.Open(pawn, existing) && Hull.AddBox(pawn, existing) ? 1 : 0;
            }
            if (!Candidate(pawn, out var floor) || width != floor.x || height != floor.z ||
                !Unlinked(pawn, Find.Maps)) return 0;

            init.Invoke(Bridge.Component(pawn), null);
            var interior = Bridge.Interior(pawn);
            if (interior == null || !Find.Maps.Contains(interior) || Bridge.Vehicle(interior) != pawn || !CargoBox.Present(interior) ||
                link.GetValue(Portal(pawn)) is not ThingWithComps exit || exit.Map != interior ||
                Portal(exit) is not { } reverse || link.GetValue(reverse) != pawn)
                throw new InvalidOperationException("VIF did not finish linking the vehicle and its exit.");
            Ownership.Bind(pawn, interior);
            dirty.Invoke(null, new object[] { new Thing[] { pawn, exit } });
            return 1;
        }
        catch (Exception error)
        {
            Log.Error("[MPCompat_VehicleInteriorFramework] Check the vehicle before saving. " + error.GetBaseException());
            return -1;
        }
    }
}
