using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_ManaOdysseyOwnClocks;

// Mana Odyssey keeps the casting context in CompManaCast, outside the serialized
// job. Make the native order on the host so the request and job share a load ID.
internal static class CastRelay
{
    private const string Id = "mpcompat.manaodyssey.ownclocks.orders";
    private const int Version = 1;
    private static readonly Guid VerifiedBuild = new("ca784967-abe1-4e9d-83fb-dab8aff53e28");
    private static string action;
    private static Type spellType, coreType, manaType;
    private static FieldInfo caster, spell, cast, aim, commandPawn, commandSpell, preview;
    private static MethodInfo begin, order, level, artefact, canCast, context, canAim, lineFits, clamp;

    internal static bool Install(Assembly mana)
    {
        if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11 ||
            mana.ManifestModule.ModuleVersionId != VerifiedBuild || action != null) return false;

        // Give the bundled handler first refusal if a newer CT supports this release.
        var official = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("ManaOdysseyMultiplayer.SpellOrders")).FirstOrDefault(t => t != null);
        if (official != null) RuntimeHelpers.RunClassConstructor(official.TypeHandle);

        Type Native(string name) => mana.GetType("ManaOdyssey." + name, throwOnError: true);
        spellType = Native("SpellDef");
        coreType = Native("Core.CompManaCore");
        manaType = Native("CompManaCast");
        var ctx = Native("SpellContext");
        var targeting = Native("ManaAim");
        var utility = Native("ManaCastUtility");
        var command = Native("Command_Spell");
        var pawn = typeof(Pawn);
        var target = typeof(LocalTargetInfo);
        var cell = typeof(IntVec3);
        order = AccessTools.DeclaredMethod(targeting, "Order", new[] { ctx, target, target });
        if (order == null || Harmony.GetPatchInfo(order)?.Prefixes.Any(p =>
                p.owner == "rimworldmultiplayer.manaodyssey" || p.PatchMethod.DeclaringType == official) == true)
            return false;

        caster = AccessTools.DeclaredField(ctx, "caster");
        spell = AccessTools.DeclaredField(ctx, "spell");
        cast = AccessTools.DeclaredField(spellType, "cast");
        aim = AccessTools.DeclaredField(cast.FieldType, "aim");
        commandPawn = AccessTools.DeclaredField(command, "pawn");
        commandSpell = AccessTools.DeclaredField(command, "spell");
        preview = AccessTools.DeclaredField(command, "looksOnly");
        var process = AccessTools.DeclaredMethod(command, "ProcessInput", new[] { typeof(UnityEngine.Event) });
        begin = AccessTools.DeclaredMethod(targeting, "Begin", new[] { pawn, spellType });
        level = AccessTools.DeclaredMethod(coreType, "LevelOf", new[] { spellType });
        artefact = AccessTools.DeclaredMethod(Native("Artefacts.Artefact"), "For", new[] { pawn, spellType });
        canCast = AccessTools.DeclaredMethod(utility, "CanCast", new[] { pawn, spellType, typeof(string).MakeByRefType() });
        context = AccessTools.DeclaredMethod(utility, "ContextFor", new[] { pawn, spellType });
        canAim = AccessTools.DeclaredMethod(targeting, "CanAim", new[] { ctx, target });
        lineFits = AccessTools.DeclaredMethod(targeting, "LineFits", new[] { ctx, cell, target });
        clamp = AccessTools.DeclaredMethod(targeting, "ClampLine", new[] { ctx, cell, cell });
        if (caster?.FieldType != pawn || spell?.FieldType != spellType || aim == null ||
            commandPawn?.FieldType != pawn || commandSpell?.FieldType != spellType || preview == null ||
            process == null || begin == null || level == null || artefact == null || canCast == null ||
            context == null || canAim == null || lineFits == null || clamp == null) return false;

        var hooks = new Harmony(Id);
        try
        {
            action = Multiplayer.RegisterAction(typeof(CastRelay), nameof(Cast), Version, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                action = null;
                return false;
            }
            hooks.Patch(order, prefix: new HarmonyMethod(typeof(CastRelay), nameof(Send)));
            hooks.Patch(process, prefix: new HarmonyMethod(typeof(CastRelay), nameof(Choose)) { priority = Priority.First });
            return true;
        }
        catch
        {
            action = null;
            hooks.UnpatchAll(Id);
            throw;
        }
    }

    private static bool Supported(Def def) => def != null && def.GetType() == spellType &&
        def.defName is { Length: > 0 and <= 128 } && !def.defName.StartsWith("MO_Forged_", StringComparison.Ordinal) &&
        cast.GetValue(def) != null;

    // ManaCastUtility gives an equipped artefact precedence over a learned spell.
    private static int Source(Pawn pawn, Def def)
    {
        if (artefact.Invoke(null, new object[] { pawn, def }) is ThingComp art)
            return art.parent is { Destroyed: false, thingIDNumber: > 0 } item ? item.thingIDNumber : -1;
        var core = pawn.AllComps.FirstOrDefault(coreType.IsInstanceOfType);
        return core != null && level.Invoke(core, new object[] { def }) is int rank && rank > 0 ? 0 : -1;
    }

    // Only the native aiming UI runs locally. Self and deferred clicks meet at Send.
    private static bool Choose(Command __instance)
    {
        if (!ClockBridge.IsClient || Multiplayer.CurrentPlayer != Multiplayer.LocalPlayer ||
            Scribe.mode != LoadSaveMode.Inactive || preview.GetValue(__instance) != null ||
            commandSpell.GetValue(__instance) is not Def def || !Supported(def)) return true;
        if (__instance.Disabled || commandPawn.GetValue(__instance) is not Pawn pawn || !pawn.Spawned ||
            !Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn)) return Reject(-1);
        begin.Invoke(null, new object[] { pawn, def });
        return false;
    }

    private static bool Send(object __0, LocalTargetInfo __1, LocalTargetInfo __2)
    {
        if (!ClockBridge.IsClient || spell.GetValue(__0) is not Def def || !Supported(def)) return true;
        if (caster.GetValue(__0) is not Pawn pawn || !pawn.Spawned ||
            !Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn)) return Reject(-1);
        int source = Source(pawn, def);
        if (source < 0) return Reject(-2);
        var game = Current.Game;
        Multiplayer.RequestAction(action, Version, new object[] { pawn, pawn.Map, def.defName, source, __1, __2 },
            (status, result, reason) =>
            {
                if (game != Current.Game || !Multiplayer.InSession || status == ActionStatus.Pending) return;
                if (status != ActionStatus.Completed || result is not int code) Reject(-5);
                else if (code != 1) Reject(code);
            });
        return false;
    }

    private static bool Reject(int reason)
    {
        bool fr = LanguageDatabase.activeLanguage?.folderName?.StartsWith("French", StringComparison.OrdinalIgnoreCase) == true;
        string message = reason switch
        {
            -1 => fr ? "Vérifiez le contrôle du lanceur et sa carte." : "Check the caster’s map and control permissions.",
            -2 => fr ? "Sort inconnu ou artefact modifié." : "The spell is unknown or its equipped artefact changed.",
            -3 => fr ? "Sort indisponible. Vérifiez le mana et le délai de recharge." : "Cannot cast now. Check mana and cooldown.",
            -4 => fr ? "Cible hors de portée ou invalide." : "The spell target is invalid or out of range.",
            _ => fr ? "Le serveur n’a pas confirmé le sort." : "The server did not confirm the spell order."
        };
        Messages.Message(message, MessageTypeDefOf.RejectInput, historical: false);
        return false;
    }

    internal static bool ValidAim(string aim, Pawn pawn, Map map, LocalTargetInfo target, LocalTargetInfo end)
    {
        if (pawn == null || map == null || !target.IsValid || (aim != "Line" && end.IsValid)) return false;
        bool Cell(LocalTargetInfo t) => t.IsValid && !t.HasThing && t.Cell.y == 0 && t.Cell.InBounds(map);
        return aim switch
        {
            "Self" => target.Thing == pawn,
            "Thing" => target.Thing is { Spawned: true, Destroyed: false } thing && thing.Map == map,
            "Point" or "Direction" => Cell(target),
            "Line" => Cell(target) && Cell(end),
            _ => false
        };
    }

    internal static int Cast(Pawn pawn, Map map, string name, int sourceId, LocalTargetInfo target, LocalTargetInfo end)
    {
        if (action == null || !Multiplayer.InSession || !Multiplayer.IsHost || !UnityData.IsInMainThread ||
            Scribe.mode != LoadSaveMode.Inactive || map == null || map.Disposed || pawn?.Spawned != true ||
            pawn.Map != map || pawn.Dead || pawn.Downed || pawn.Faction?.def?.isPlayer != true ||
            !Multiplayer.CanControl(Multiplayer.CurrentPlayer, pawn)) return -1;
        if (sourceId < 0 || name is not { Length: > 0 and <= 128 }) return -2;

        using var scope = Multiplayer.ColonyScope(pawn.Faction);
        if (Faction.OfPlayer != pawn.Faction || !pawn.IsColonistPlayerControlled) return -1;
        var def = GenDefDatabase.GetDefSilentFail(spellType, name);
        if (!Supported(def) || Source(pawn, def) != sourceId) return -2;
        if (!pawn.AllComps.Any(manaType.IsInstanceOfType) ||
            canCast.Invoke(null, new object[] { pawn, def, null }) is not true) return -3;
        string mode = aim.GetValue(cast.GetValue(def))?.ToString();
        if (!ValidAim(mode, pawn, map, target, end)) return -4;
        var live = context.Invoke(null, new object[] { pawn, def });
        if (live == null || (mode != "Self" && canAim.Invoke(null, new object[] { live, target }) is not true)) return -4;
        if (mode == "Line")
        {
            if (lineFits.Invoke(null, new object[] { live, target.Cell, end }) is not true) return -4;
            end = new LocalTargetInfo((IntVec3)clamp.Invoke(null, new object[] { live, target.Cell, end.Cell }));
        }
        else end = LocalTargetInfo.Invalid;
        using var messages = Multiplayer.MessagesFor(Multiplayer.CurrentPlayer);
        order.Invoke(null, new object[] { live, target, end });
        return 1;
    }
}
