using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_GiddyUp;

internal static class MountedFootprint
{
    private const string PatchId = "mpcompat.giddyup.footprint";
    private static Func<Thing, bool> creature;
    private static AccessTools.FieldRef<HashSet<int>> mounted;
    private static Type driver;

    internal static void Install(Assembly giddy)
    {
        var patches = AccessTools.TypeByName("MIM40kFactions.VehiclePawn.VehicleFootprintPatches");
        if (patches == null) return;
        if (patches.Module.ModuleVersionId != new Guid("c5ea22f3-6658-46c6-8486-6dc01204eeba"))
        {
            Log.Warning("[MPCompat_GiddyUp] Unverified MIM build. Mounted footprint change disabled.");
            return;
        }

        var harmony = new Harmony(PatchId);
        try
        {
            var footprint = patches.Assembly.GetType("MIM40kFactions.VehiclePawn.VehicleFootprint", true);
            creature = AccessTools.DeclaredMethod(footprint, "IsCreature", new[] { typeof(Thing) })
                .CreateDelegate<Func<Thing, bool>>();
            var storage = giddy.GetType("GiddyUp.ExtendedDataStorage", true);
            mounted = AccessTools.StaticFieldRefAccess<HashSet<int>>(AccessTools.DeclaredField(storage, "isMounted"));
            driver = giddy.GetType("GiddyUp.Jobs.JobDriver_Mounted", true);
            var collision = AccessTools.DeclaredMethod(patches, "PawnBlockedByPostfix",
                new[] { typeof(Pawn), typeof(Pawn), typeof(bool).MakeByRefType() });
            harmony.Patch(collision, prefix: new HarmonyMethod(typeof(MountedFootprint), nameof(KeepMimBlock)));
            Log.Message("[MPCompat_GiddyUp] MIM mounted footprint exit enabled on the host.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(PatchId);
            Log.Error("[MPCompat_GiddyUp] Could not install MIM mounted footprint fix. " + ex);
        }
    }

    // MIM's path planner already ignores a body whose rectangle contains the mover.
    // Skip only MIM's extra block in that case, preserving RimWorld's own verdict.
    private static bool KeepMimBlock(Pawn forPawn, Pawn other, ref bool __2)
    {
        if (__2 || other == null || forPawn == null || forPawn == other ||
            other.def.size == IntVec2.One || !creature(other) ||
            forPawn.def.size != IntVec2.One || !other.Spawned || other.Map != forPawn.Map)
            return true;
        var job = other.CurJob;
        if (job?.def?.driverClass != driver || job.targetA.Thing is not Pawn rider ||
            !mounted().Contains(rider.thingIDNumber) || rider.Map != other.Map)
            return true;
        if (!GenAdj.OccupiedRect(other.Position, other.Rotation, other.def.size).Contains(forPawn.Position))
            return true;
        return !Multiplayer.Available || !Multiplayer.InSession || !Multiplayer.IsHost;
    }
}
