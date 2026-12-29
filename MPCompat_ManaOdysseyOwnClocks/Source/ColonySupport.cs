using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ManaOdysseyOwnClocks;

// Scope this policy to Aetherion's automatic support decisions. Manual allied
// orders retain their native validation and their separate bilateral Care rules.
internal static class ColonySupport
{
    private static MethodInfo world, owner;
    private static FieldInfo caster;
    private const string Module = "Aetherion.ManaOdysseyColonyAutocast";

    internal static void Install(Assembly mana)
    {
        try
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies();
            var module = loaded.FirstOrDefault(a => a.GetName().Name == Module);
            if (module == null) return;
            var casting = module.GetType("Aetherion.ManaOdysseyRebalance.Colony.ColonyCasting", true);
            var setter = AccessTools.PropertySetter(casting, "SupportPolicy");
            if (setter != null)
                setter.Invoke(null, new object[] { (Func<Pawn, Pawn, bool>)Permitted });
            else if (module.GetName().Version == new Version(0, 2, 0, 0))
            {
                // Initial public release predates the policy callback.
                caster = AccessTools.Field(mana.GetType("ManaOdyssey.SpellContext", true), "caster");
                new Harmony("mpcompat.manaodyssey.ownclocks.colony").Patch(
                    AccessTools.DeclaredMethod(casting, "Evaluate"),
                    prefix: new HarmonyMethod(typeof(ColonySupport), nameof(LegacyCandidate)));
            }
            else throw new MissingMemberException("Missing Aetherion automatic support policy hook.");

            var ct = loaded.FirstOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype" &&
                a.ManifestModule.ModuleVersionId == new Guid("d7ff6516-be96-42a1-aa41-2d23a7f4eb62"));
            if (ct == null) throw new InvalidOperationException("Unsupported ColonyTogether build.");
            world = AccessTools.PropertyGetter(ct.GetType("ColonyTogether.OwnershipContext", true), "Data");
            owner = AccessTools.DeclaredMethod(ct.GetType("ColonyTogether.SettlementData", true),
                "Owner", new[] { typeof(Thing) });
            if (world == null || owner?.ReturnType != typeof(int))
                throw new MissingMemberException("Missing colony ownership information.");
            Log.Message("[MPCompat_ManaOdysseyOwnClocks] Aetherion automatic care restricted to host and own colony.");
        }
        catch (Exception ex)
        {
            owner = null;
            Log.Warning("[MPCompat_ManaOdysseyOwnClocks] Keep Colony Autocast disabled in multiplayer. "
                + ex.GetBaseException().Message);
        }
    }

    private static bool LegacyCandidate(object __0, Pawn __2) =>
        !Multiplayer.InSession || Permitted(caster?.GetValue(__0) as Pawn, __2);

    private static bool Permitted(Pawn mage, Pawn patient)
    {
        if (!Multiplayer.InSession) return true;
        if (!Multiplayer.IsHost || mage == null || patient == null || world == null || owner == null) return false;
        try
        {
            var data = world.Invoke(null, null);
            if (data == null) return false;
            int id = (int)owner.Invoke(data, new object[] { mage });
            return id > 0 && (mage == patient || id == (int)owner.Invoke(data, new object[] { patient }));
        }
        catch (Exception ex)
        {
            Log.ErrorOnce("[MPCompat_ManaOdysseyOwnClocks] Automatic care could not verify colony ownership. "
                + ex.GetBaseException().Message, 0x4D4F4303);
            return false;
        }
    }
}
