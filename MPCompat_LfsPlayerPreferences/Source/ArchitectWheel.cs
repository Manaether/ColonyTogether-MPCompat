using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsPlayerPreferences;

// CT can replace the whole settings object before a join or during play. Route
// only LFS UI reads to a separate ordered list. XML and solo keep the native field.
internal static class ArchitectWheel
{
    internal static readonly string[] PersonalPaths = { "ModSettings/favourites" };
    private static FieldInfo field, count;
    private static MethodInfo dirty;
    private static List<string> current, displayed;
    private static Game loadedGame;
    private static readonly List<string> pending = new();

    internal static MethodInfo[] Install(Harmony h, FieldInfo favorites)
    {
        field = favorites;
        Type Native(string name) => field.DeclaringType.Assembly.GetType(field.DeclaringType.Namespace+"."+name, true);
        var filter = Native("ArchitectFilter");
        var editor = Native("FavouritesEditor");
        var page = Native("SettingsPage");
        count = AccessTools.Field(filter, "favouritesCount");
        dirty = AccessTools.Method(filter, "SetDirty");
        var owners = new[] { filter, editor, page, Native("CategoryList") }
            .Concat(page.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public));
        var reads = owners.SelectMany(t => AccessTools.GetDeclaredMethods(t))
            .Where(m => m.GetMethodBody()!=null && PatchProcessor.GetOriginalInstructions(m).Any(i => i.LoadsField(field)))
            .ToArray();
        var clear = reads.Single(m => m.DeclaringType.DeclaringType == page &&
            PatchProcessor.GetOriginalInstructions(m).Any(i => i.Calls(AccessTools.Method(typeof(List<string>),"Clear"))));
        var place = AccessTools.Method(editor, "Place");
        if (count==null || dirty==null || place==null || field.FieldType!=typeof(List<string>) ||
            !reads.Contains(AccessTools.PropertyGetter(editor,"Favourites")) ||
            !reads.Contains(AccessTools.Method(filter,"ToggleFavourite")) ||
            !reads.Contains(AccessTools.Method(filter,"MoveFavourite")) ||
            !reads.Contains(AccessTools.Method(filter,"SyncFavourites")))
            throw new InvalidOperationException("Unsupported LFS Architect favorites UI.");
        var route = AccessTools.Method(typeof(ArchitectWheel), nameof(RouteReads));
        var patched = new List<MethodInfo>();
        try
        {
            foreach (var method in reads)
            {
                h.Patch(method, transpiler:new HarmonyMethod(route));
                patched.Add(method);
            }
        }
        catch
        {
            foreach (var method in patched) h.Unpatch(method, route);
            throw;
        }
        return new[] { place, clear };
    }

    private static IEnumerable<CodeInstruction> RouteReads(IEnumerable<CodeInstruction> instructions)
    {
        var route = AccessTools.Method(typeof(ArchitectWheel), nameof(ForUi));
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (instruction.LoadsField(field))
                yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, route);
        }
    }

    private static List<string> ForUi(List<string> native)
    {
        var list = native;
        if (Multiplayer.InSession)
            list = ReferenceEquals(loadedGame, Current.Game) ? current ?? pending : pending;
        if (!ReferenceEquals(displayed, list)) Invalidate(list);
        return list;
    }

    private static void Invalidate(List<string> list)
    {
        displayed = list;
        count.SetValue(null, -1);
        dirty.Invoke(null,null);
    }

    internal static void Reset()
    {
        loadedGame = null;
        current = null;
        pending.Clear();
        Invalidate(null);
    }

    internal static void Restore(string payload)
    {
        current = payload==null ? new List<string>() :
            JsonSerializer.Deserialize<List<string>>(PreferenceCodec.Validate("favorites",payload));
        loadedGame = Current.Game;
        Invalidate(current);
    }

    internal static string Capture() => JsonSerializer.Serialize(current ??
        throw new InvalidOperationException("Favorites have not loaded."));
}
