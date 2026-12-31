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
    private static string action;
    private readonly Game game = Current.Game;
    private readonly int mapId, pawnId, factionId, width, height;
    private readonly string label;
    private bool sent;

    private Retrofit(Pawn pawn, IntVec3 floor)
    {
        mapId = pawn.Map.uniqueID;
        pawnId = pawn.thingIDNumber;
        factionId = pawn.Faction.loadID;
        width = floor.x;
        height = floor.z;
        label = pawn.LabelShort;
    }

    internal static void Install(Harmony h)
    {
        if (link == null || moving == null || drafted == null || aboard == null || size == null ||
            enabled == null || init == null || dirty == null) throw new MissingMemberException("Interior creation");
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(Retrofit), nameof(Confirm)), "retrofit confirmation");
        Bridge.Require(Multiplayer.RegisterWindowRule(typeof(Prompt), "local"), "retrofit dialog");
        action = Multiplayer.RegisterAction(typeof(Retrofit), nameof(Create), 1, ActionPolicy.None);
        Bridge.Require(action, "create interior");
        h.Patch(init, prefix: new HarmonyMethod(typeof(Retrofit), nameof(Begin)),
            finalizer: new HarmonyMethod(typeof(Retrofit), nameof(End)));
        h.Patch(AccessTools.Method(init.DeclaringType, "CompGetGizmosExtra"),
            postfix: new HarmonyMethod(typeof(Retrofit), nameof(Append)));
    }

    // Native auto-generation on new vehicles must use the vehicle's colony too.
    private static bool Begin(ThingComp __instance, out IDisposable __state)
    {
        __state = null;
        if (!Bridge.Active) return true;
        if (!Bridge.Host || __instance.parent is not Pawn pawn || pawn.Faction?.def?.isPlayer != true ||
            Find.Maps.Count > sbyte.MaxValue || !Unlinked(pawn, Find.Maps)) return false;
        __state = Multiplayer.ColonyScope(pawn.Faction);
        return Faction.OfPlayer == pawn.Faction;
    }

    private static void End(IDisposable __state) => __state?.Dispose();

    internal static bool Unlinked(Pawn pawn, IEnumerable<Map> maps) =>
        Bridge.Interior(pawn) == null && !maps.Any(map => Bridge.Vehicle(map) == pawn);

    internal static bool Parked(bool pathKnown, bool drafted, bool moving, bool forming, int occupants) =>
        pathKnown && !drafted && !moving && !forming && occupants == 0;

    private static bool Empty(Pawn pawn)
    {
        var path = pather.GetValue(pawn);
        return Parked(path != null, drafted.GetValue(pawn) is not false,
            path == null || moving.GetValue(path) is not false,
            CaravanFormingUtility.IsFormingCaravan(pawn), (aboard.GetValue(pawn) as ICollection)?.Count ?? -1);
    }

    private static ThingComp Portal(ThingWithComps thing) => thing?.AllComps?.FirstOrDefault(portalType.IsInstanceOfType);

    private static bool Candidate(Pawn pawn, out IntVec3 floor)
    {
        floor = default;
        if (pawn == null || !vehicleType.IsInstanceOfType(pawn) || !pawn.Spawned || pawn.Destroyed || pawn.Dead ||
            pawn.Faction?.def?.isPlayer != true || pawn.Map.Parent is not Settlement || pawn.Map.ParentFaction != pawn.Faction ||
            !pawn.def.defName.StartsWith("VVE_", StringComparison.Ordinal) || Bridge.Component(pawn) is not { } comp ||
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
            pawn.Faction != Faction.OfPlayer || !Candidate(pawn, out var floor)) yield break;
        var command = new Command_Action
        {
            defaultLabel = Text("Retrofit interior", "Aménager l’intérieur"),
            defaultDesc = Text($"Create a {floor.x} × {floor.z} interior in this vehicle.",
                $"Créer un intérieur de {floor.x} × {floor.z} dans ce véhicule."),
            icon = TexCommand.ForbidOff,
            action = new Retrofit(pawn, floor).Confirm
        };
        if (!Empty(pawn))
            command.Disable(Text("Park, undraft and empty the seats. Cancel caravan formation first.",
                "Stationnez le véhicule, démobilisez-le et videz les sièges. Annulez la formation de caravane."));
        yield return command;
    }

    private sealed class Prompt : Dialog_MessageBox
    {
        internal Prompt(string text, Action accept)
            : base(text, Text("Retrofit", "Aménager"), accept, "Cancel".Translate())
        {
            forcePause = false;
            closeOnCancel = true;
        }
    }

    private void Confirm()
    {
        if (sent || !Bridge.Active || game != Current.Game) return;
        Find.WindowStack.Add(new Prompt(Text(
            $"Create a permanent {width} × {height} interior in {label}? Keep a backup before saving.",
            $"Créer un intérieur permanent de {width} × {height} dans {label} ? Gardez une copie de la sauvegarde."), Submit));
    }

    private void Submit()
    {
        if (sent || !Bridge.Active || game != Current.Game) return;
        sent = true;
        Multiplayer.RequestAction(action, 1, new object[] { mapId, pawnId, factionId, width, height }, Completed);
    }

    private void Completed(ActionStatus status, object result, string reason)
    {
        if (game != Current.Game || status == ActionStatus.Pending) return;
        int code = status == ActionStatus.Completed && result is int value ? value : -1;
        string message = code switch
        {
            1 => Text($"Interior ready in {label}.", $"Intérieur prêt dans {label}."),
            0 => Text("Check colony ownership, seats, location and interior settings.",
                "Vérifiez la colonie, les sièges, la position et les paramètres de l’intérieur."),
            _ => Text("Interior creation unconfirmed. Check the host log before saving.",
                "Création non confirmée. Vérifiez le journal du serveur avant de sauvegarder.")
        };
        Messages.Message(message, code == 1 ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.RejectInput, historical: false);
    }

    internal static int Create(int mapId, int pawnId, int factionId, int width, int height)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread || Current.ProgramState != ProgramState.Playing ||
            Scribe.mode != LoadSaveMode.Inactive || MapGenerator.mapBeingGenerated != null ||
            LongEventHandler.AnyEventNowOrWaiting || Find.Maps.Count > sbyte.MaxValue) return 0;
        try
        {
            var map = Find.Maps.SingleOrDefault(m => m.uniqueID == mapId && !m.Disposed && !m.IsPocketMap);
            var pawn = map?.mapPawns.AllPawnsSpawned.SingleOrDefault(p => p.thingIDNumber == pawnId);
            if (pawn?.Faction?.loadID != factionId || !Bridge.Authorized(Multiplayer.CurrentPlayer, pawn, out int colony)) return 0;
            using var scope = Multiplayer.ColonyScope(pawn.Faction);
            if (Faction.OfPlayer != pawn.Faction || !Bridge.MapAllowed(map, pawn.Faction, colony) || !map.IsPlayerHome ||
                !Candidate(pawn, out var floor) || width != floor.x || height != floor.z ||
                !Empty(pawn) || !Unlinked(pawn, Find.Maps)) return 0;

            init.Invoke(Bridge.Component(pawn), null);
            var interior = Bridge.Interior(pawn);
            if (interior == null || !Find.Maps.Contains(interior) || Bridge.Vehicle(interior) != pawn ||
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
