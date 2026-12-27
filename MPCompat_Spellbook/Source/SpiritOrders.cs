using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_Spellbook;

[StaticConstructorOnStartup]
internal static class SpiritOrders
{
    private const int Version = 1;
    private const string Package = "redaquasurfer.spirits";
    private const string Tag = "[MPCompat_Spellbook] Spirits ";
    private static readonly string action;
    private static readonly Func<bool> ownsInput, active;
    private static readonly FieldInfo replay;

    static SpiritOrders()
    {
        if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11 || !ModsConfig.IsActive(Package)) return;
        try
        {
            var controls = AccessTools.TypeByName("ColonyTogether.NativeControls");
            var windows = AccessTools.TypeByName("ColonyTogether.GenericLocalWindows");
            var input = AccessTools.DeclaredMethod(typeof(Command_Ability), nameof(Command_Ability.ProcessInput), new[] { typeof(Event) });
            if (controls == null || windows == null || input == null || !Multiplayer.Supports(nameof(Multiplayer.ColonyScope)))
                throw new InvalidOperationException("Missing native input or faction bindings.");
            ownsInput = AccessTools.PropertyGetter(controls, "OwnsInput").CreateDelegate<Func<bool>>();
            active = AccessTools.PropertyGetter(controls, "Active").CreateDelegate<Func<bool>>();
            replay = AccessTools.Field(windows, "Running");
            if (replay?.FieldType != typeof(bool) || !replay.IsStatic)
                throw new InvalidOperationException("Missing replay guard.");
            action = Multiplayer.RegisterAction(typeof(SpiritOrders), nameof(CastSpiritSelf), Version, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Action registration refused.");
            // NativeGizmoRelay.Prefix is a normal boolean prefix. Suppressing the original
            // here also skips its send. CT may install it after static initialization.
            new Harmony("mpcompat.spellbook.spirits").Patch(input,
                prefix: new HarmonyMethod(typeof(SpiritOrders), nameof(GuestInput)) { priority = Priority.First });
            Log.Message(Tag + "guest self-cast relay installed.");
        }
        catch (Exception e) { Log.Warning(Tag + "relay unavailable, leaving native input intact. " + e.Message); }
    }

    private static bool Supported(string name) => name is "REDS_Invisibility" or "REDS_InvisibilityOff"
        or "REDS_Invisibility_R" or "REDS_InvisibilityOff_R";

    private static bool SupportedShape(Ability a) =>
        a?.GetType() == typeof(Ability) && Supported(a.def?.defName)
        && string.Equals(a.def.modContentPack?.PackageIdPlayerFacing, Package, StringComparison.OrdinalIgnoreCase)
        && !a.def.targetRequired && !a.def.targetWorldCell && !a.def.groupAbility
        && a.def.gizmoClass == typeof(Command_Ability);

    private static bool Matches(Ability a) => SupportedShape(a)
        && a.verb?.GetType() == typeof(Verb_CastAbility) && ((Verb_CastAbility)a.verb).ability == a
        && a.verb.Caster == a.pawn && a.verb.verbProps?.nonInterruptingSelfCast == true
        && !a.verb.verbProps.targetable && a.verb.verbProps.targetParams?.canTargetSelf == true;

    private static bool GuestInput(Command_Ability __instance)
    {
        if (__instance.GetType() != typeof(Command_Ability) || !SupportedShape(__instance.Ability)
            || !Multiplayer.InSession || Multiplayer.IsHost || !ownsInput() || !active()
            || (bool)replay.GetValue(null) || Multiplayer.CurrentPlayer != Multiplayer.LocalPlayer) return true;
        var a = __instance.Ability;
        var pawn = a.pawn;
        var game = Current.Game;
        try
        {
            if (pawn?.Spawned != true || pawn.Map != Find.CurrentMap || !Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn))
            {
                Refuse("Select a controlled pawn on the current map.");
                return false;
            }
            Multiplayer.RequestAction(action, Version, new object[] { pawn, pawn.Map.uniqueID, a.Id, a.def.defName },
                (status, result, reason) =>
                {
                    if (status == ActionStatus.Pending || Current.Game != game || !Multiplayer.InSession) return;
                    if (status != ActionStatus.Completed || result is not string response)
                        Refuse(string.IsNullOrWhiteSpace(reason) ? "The host did not accept the cast (" + status + ")." : reason);
                    else if (response.Length != 0) Refuse(response);
                });
        }
        catch (Exception e) { Refuse("Unable to submit the cast. " + e.Message); }
        return false;
    }

    private static void Refuse(string reason)
    {
        Messages.Message("Spirit ability: " + reason, MessageTypeDefOf.RejectInput, historical: false);
    }

    private static Ability Resolve(IEnumerable<Ability> granted, Pawn pawn, int id, string name)
    {
        if (id < 0 || pawn == null || granted == null || !Supported(name)) return null;
        Ability found = null;
        foreach (var a in granted)
        {
            if (a == null || a.Id != id) continue;
            if (found != null || a.pawn != pawn || a.def?.defName != name) return null;
            found = a;
        }
        return found;
    }

    // Only CT supplies the acting slot. Never accept a client command, callback or target.
    private static string CastSpiritSelf(Pawn pawn, int mapId, int id, string name)
    {
        if (string.IsNullOrEmpty(action) || !UnityData.IsInMainThread || !Multiplayer.InSession || !Multiplayer.IsHost || Current.ProgramState != ProgramState.Playing
            || Scribe.mode != LoadSaveMode.Inactive || !Supported(name) || pawn?.Spawned != true
            || pawn.Destroyed || pawn.Dead || pawn.Downed || pawn.Map.uniqueID != mapId || pawn.Faction?.def?.isPlayer != true
            || !Multiplayer.CanControl(Multiplayer.CurrentPlayer, pawn))
            return "The pawn is unavailable, has changed maps or is outside your control.";

        using var scope = Multiplayer.ColonyScope(pawn.Faction);
        if (Faction.OfPlayer != pawn.Faction) return "The caster’s faction is unavailable.";
        var a = Resolve(pawn.abilities?.AllAbilitiesForReading, pawn, id, name);
        if (!Matches(a) || !a.GizmosVisible() || (!pawn.Drafted && !a.def.displayGizmoWhileUndrafted))
            return "The pawn no longer offers this ability.";
        var command = pawn.abilities.GetGizmos().OfType<Command_Ability>()
            .FirstOrDefault(c => c.GetType() == typeof(Command_Ability) && c.Ability == a);
        if (command == null) return "This ability is hidden.";
        if (command.Disabled) return string.IsNullOrWhiteSpace(command.disabledReason) ? "This ability is disabled." : command.disabledReason;
        if (a.Casting || !a.CanQueueCast || !a.CanApplyOn((LocalTargetInfo)pawn))
            return "The pawn cannot cast this ability on itself right now.";

        // RimWorld 1.7 QueueCastingJob delegates this exact self-cast branch to
        // TryStartCastOn. Preserve its boolean here so a rejected start is visible.
        return a.verb.TryStartCastOn(pawn) ? "" : "The host could not start the self-cast.";
    }
}
