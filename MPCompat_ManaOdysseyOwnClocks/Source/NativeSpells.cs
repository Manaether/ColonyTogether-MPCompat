using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimworldMultiplayer.Api;

[assembly: InternalsVisibleTo("Probe")]

namespace MPCompat_ManaOdysseyOwnClocks;

// The bundled installer predates Mana Odyssey 1.0.5.1. Reuse its native handlers
// only on the two inspected binaries. Leave all other builds to ColonyTogether.
internal static class NativeSpells
{
    private const string Owner = "mpcompat.manaodyssey.ownclocks.native";
    private static readonly Guid ManaBuild = new("ca784967-abe1-4e9d-83fb-dab8aff53e28");
    private static readonly Guid BridgeBuild = new("b4628a27-5ab5-4f2c-8941-7c5b196620b5");
    private static object bindings;
    private static string action;
    private static bool attempted;

    internal static bool Install(Assembly mana)
    {
        if (attempted || mana.ManifestModule.ModuleVersionId != ManaBuild ||
            !Multiplayer.Available || Multiplayer.HostApiVersion < 11) return false;
        var official = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a =>
            a.GetName().Name == "ManaOdysseyMultiplayer" && a.ManifestModule.ModuleVersionId == BridgeBuild);
        if (official == null) return false;
        Type Part(string name) => official.GetType("ManaOdysseyMultiplayer." + name, throwOnError: true);
        var orders = Part("SpellOrders");
        RuntimeHelpers.RunClassConstructor(orders.TypeHandle);
        if (AccessTools.DeclaredField(orders, "Native").GetValue(null) != null ||
            AccessTools.DeclaredField(orders, "ActionId").GetValue(null) != null) return false;
        var order = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.ManaAim", true), "Order");
        if (Harmony.GetPatchInfo(order)?.Prefixes.Any(p =>
            p.PatchMethod.DeclaringType == orders || p.owner == "mpcompat.manaodyssey.ownclocks.orders") == true)
            return false;

        attempted = true;
        bindings = AccessTools.DeclaredMethod(Part("SpellOrders+Bindings"), "From").Invoke(null, new object[] { mana });
        if (bindings == null) throw new InvalidOperationException("Native spell API did not match.");
        var harmony = new Harmony(Owner);
        try
        {
            // CT's static initializer already returned on this build. Redirect only the
            // skipped readonly binding reads. The actual sender, CastSpell validation,
            // order execution and held-spell ownership checks stay inside CT.
            var wire = new HarmonyMethod(typeof(NativeSpells), nameof(UseBindings));
            foreach (string method in new[] { "SendPlayerOrder", "CastSpell", "IsLearned", "Knows" })
                harmony.Patch(AccessTools.DeclaredMethod(orders, method), transpiler: wire);
            action = Multiplayer.RegisterAction(orders, "CastSpell", 3, ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("CT refused native CastSpell v3.");
            harmony.Patch(order, prefix: new HarmonyMethod(orders, "SendPlayerOrder"));

            object Binding(string name) => AccessTools.Property(bindings.GetType(), name).GetValue(bindings);
            AccessTools.DeclaredMethod(Part("HeldSpells"), "Install").Invoke(null, new object[] {
                mana, harmony, Binding("SpellType"), Binding("ContextFor"), Binding("CanAim") });

            // Narrow the version change to the visual installer. CT shares its
            // original list with Council code, which is outside this fix.
            var visuals = Part("SpellVisuals");
            var install = AccessTools.DeclaredMethod(visuals, "Install");
            harmony.Patch(install, transpiler: new HarmonyMethod(typeof(NativeSpells), nameof(VisualBuild)));
            try { install.Invoke(null, new object[] { mana, harmony }); }
            finally { harmony.Unpatch(install, HarmonyPatchType.Transpiler, Owner); }

            var renderer = mana.GetType("ManaOdyssey.Vfx.MapComponent_Vfx", true);
            bool Patched(Type type, string name, Type installer) =>
                Harmony.GetPatchInfo(AccessTools.DeclaredMethod(type, name))?.Postfixes
                    .Any(p => p.owner == Owner && p.PatchMethod.DeclaringType == installer) == true;
            if (!Patched(renderer, "Add", visuals) ||
                !Patched(mana.GetType("ManaOdyssey.SpellRun", true), "Release", Part("HeldSpellPresentation")))
                throw new InvalidOperationException("Missing native visual hooks.");
            var auras = Part("HediffAuras");
            AccessTools.DeclaredMethod(auras, "Install").Invoke(null, new object[] { mana, harmony });
            if (!Patched(mana.GetType("ManaOdyssey.Vfx.VfxPlayer", true), "PlayAttached", auras))
                throw new InvalidOperationException("Missing native aura sync.");
            AlliedCare.Install(mana);
            InstallSummons(mana, Part("SummonSpells"), (Type)Binding("SpellType"));
            return true;
        }
        catch
        {
            harmony.UnpatchAll(Owner);
            throw;
        }
    }

    // Manual orders on a summon use HediffComp_Summoned.CastAt, not ManaAim.Order.
    // Keep this optional installer isolated so a refused summon action cannot
    // remove working colonist orders, held spells or visual synchronization.
    private static void InstallSummons(Assembly mana, Type bridge, Type spellType)
    {
        const string owner = Owner + ".summons";
        var harmony = new Harmony(owner);
        try
        {
            var cast = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.HediffComp_Summoned", true), "CastAt");
            var gui = AccessTools.DeclaredMethod(mana.GetType("ManaOdyssey.Command_SummonSpell", true), "GizmoOnGUI");
            if (Harmony.GetPatchInfo(cast)?.Prefixes.Any(p => p.PatchMethod.DeclaringType == bridge) == true)
                return;
            AccessTools.DeclaredMethod(bridge, "Install").Invoke(null, new object[] { mana, harmony, spellType });
            bool Registered(string field) => AccessTools.DeclaredField(bridge, field).GetValue(null) is string id &&
                !string.IsNullOrEmpty(id) && !id.StartsWith("refused|", StringComparison.OrdinalIgnoreCase);
            bool Installed(Patch patch) => patch.owner == owner && patch.PatchMethod.DeclaringType == bridge;
            var click = Harmony.GetPatchInfo(gui);
            if (!Registered("CastAction") || !Registered("AutoAction") ||
                Harmony.GetPatchInfo(cast)?.Prefixes.Any(Installed) != true ||
                click?.Prefixes.Any(Installed) != true || !click.Postfixes.Any(Installed))
                throw new InvalidOperationException("Missing native summon actions or hooks.");
            Verse.Log.Message("[MPCompat_ManaOdysseyOwnClocks] Native ColonyTogether summon orders and auto-cast enabled.");
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(owner);
            Verse.Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Native summon integration unavailable: " + ex.GetBaseException().Message);
        }
    }

    private static IEnumerable<CodeInstruction> UseBindings(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var native = AccessTools.DeclaredField(original.DeclaringType, "Native");
        var id = AccessTools.DeclaredField(original.DeclaringType, "ActionId");
        int reads = 0, ids = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.LoadsField(native))
            {
                reads++;
                instruction.operand = AccessTools.Field(typeof(NativeSpells), nameof(bindings));
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Castclass, native.FieldType);
                continue;
            }
            if (instruction.LoadsField(id))
            {
                ids++;
                instruction.operand = AccessTools.Field(typeof(NativeSpells), nameof(action));
            }
            yield return instruction;
        }
        if (reads == 0 || ids != (original.Name == "SendPlayerOrder" ? 1 : 0))
            throw new InvalidOperationException("Unexpected spell binding in " + original.Name);
    }

    private static bool KnownVisualBuild(Assembly candidate) => candidate.ManifestModule.ModuleVersionId == ManaBuild;

    private static IEnumerable<CodeInstruction> VisualBuild(IEnumerable<CodeInstruction> instructions)
    {
        int calls = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Call && instruction.operand is MethodInfo method &&
                method.DeclaringType?.FullName == "ManaOdysseyMultiplayer.SpellOrders" && method.Name == "DrawsSameVisuals")
            {
                calls++;
                instruction.operand = AccessTools.Method(typeof(NativeSpells), nameof(KnownVisualBuild));
            }
            yield return instruction;
        }
        if (calls != 1) throw new InvalidOperationException("Unexpected native visual installer.");
    }
}
