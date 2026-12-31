using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_WalkTheWorld;

[StaticConstructorOnStartup]
public static class Startup
{
    internal const string Id = "mpcompat.walktheworld";
    private static volatile bool ready;
    private static string travelAction;
    [ThreadStatic] internal static bool Transferring;

    static Startup()
    {
        if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11) return;
        var travel = AccessTools.TypeByName("WalkTheWorld.WalkTheWorld");
        if (travel == null) return;
        var harmony = new Harmony(Id);
        try
        {
            // Validate the installed fallback before replacing its screen-dependent
            // simulation path. No patches on generic caravan or map generation APIs.
            var tick = AccessTools.DeclaredMethod(travel, "GameComponentTick", Type.EmptyTypes);
            var detect = AccessTools.DeclaredMethod(travel, "GetLeavingPawn", Type.EmptyTypes);
            if (tick == null || detect?.ReturnType != typeof(Pawn))
                throw new MissingMethodException("Unexpected Walk the World departure path");

            // The unconverted 1.6 assembly refers to old Unity types through
            // the settings in GameComponentTick. Its detector is independent
            // of them and returns null before any route or map creation.
            MethodInfo departure = tick;
            try
            {
                if (PatchProcessor.GetOriginalInstructions(tick).FindAll(i => i.Calls(detect)).Count != 1)
                    throw new MissingMethodException("Unexpected Walk the World departure path");
            }
            catch (FileNotFoundException ex) when (ex.FileName?.StartsWith("UnityEngine.", StringComparison.Ordinal) == true)
            {
                departure = detect;
            }
            harmony.Patch(departure, prefix: new HarmonyMethod(typeof(Startup), nameof(NativeTick)) { priority = Priority.First });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootUpdate), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(Startup), nameof(ScreenFrame)));
            Require(Multiplayer.RegisterWindowRule(typeof(EdgeWindow), "local"), "local travel window");
            travelAction = Multiplayer.RegisterAction(typeof(Startup), nameof(Travel), 4, ActionPolicy.CancelNullArguments);
            Require(travelAction, "edge travel");
            Require(Multiplayer.RegisterCompatibilityFor(typeof(Startup), "addvans.WalkTheWorld"), "compatibility");
            WorldCommands.Install(harmony, travel.Assembly);
            MountedParty.Install(harmony);
            if (VehicleTravel.Available)
            {
                try { VehicleArrival.Install(harmony); }
                catch (Exception ex)
                {
                    Log.Warning("[MPCompat_WalkTheWorld] Native caravan route recovery unavailable. " +
                        ex.GetBaseException().Message);
                }
            }
            ready = true;
            Log.Message("[MPCompat_WalkTheWorld] Host-validated edge travel enabled.");
        }
        catch (Exception ex)
        {
            ready = false;
            harmony.UnpatchAll(Id);
            Log.Error("[MPCompat_WalkTheWorld] Edge travel was not installed: " + ex.Message);
        }
    }

    internal static void Require(string value, string operation)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CT refused " + operation);
    }

    internal static bool NativeTick() => !ready || !Multiplayer.InSession;

    private static void ScreenFrame()
    {
        if (ready) EdgeUI.Frame();
    }

    internal static void Submit(Map origin, int targetTileId, int[] ids, TravelIntent intent,
        int settlementId, int factionId, Action<ActionStatus,object,string> done)
    {
        if (!ready || !Multiplayer.InSession || origin == null || !HostTravel.ValidIds(ids))
        {
            done?.Invoke(ActionStatus.Rejected, null, "Travel is unavailable.");
            return;
        }
        Multiplayer.RequestAction(travelAction, 4, new object[] { origin, targetTileId, ids, (int)intent, settlementId, factionId }, done);
    }

    internal static bool CanStart => ready && Multiplayer.InSession && Multiplayer.IsHost && UnityData.IsInMainThread &&
        !Transferring && Scribe.mode == LoadSaveMode.Inactive;

    internal static int Travel(Map origin, int targetTileId, int[] ids, int intent = 0,
        int settlementId = -1, int factionId = -1)
    {
        if (!CanStart ||
            origin == null || targetTileId < 0 || !HostTravel.ValidIds(ids)) return -1;
        if (intent is < 0 or > (int)TravelIntent.EnterSite ||
            (intent == 0 ? settlementId != -1 || factionId != -1 :
                settlementId < 0 || factionId < (SiteTravel.IsSite((TravelIntent)intent) ? -1 : 0))) return -9;
        Transferring = true;
        try { return HostTravel.Execute(origin, targetTileId, ids, (TravelIntent)intent, settlementId, factionId); }
        finally { Transferring = false; }
    }
}
