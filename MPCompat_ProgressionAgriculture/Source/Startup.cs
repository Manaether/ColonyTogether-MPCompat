using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;

namespace MPCompat_ProgressionAgriculture
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string Package = "ferny.progressionagriculture";
        private static FieldInfo tracked;
        private static FieldInfo cropDef;
        private static MethodInfo rulesGetter, activeGetter, settingsOwner, cellOwner, colonyOfMap;
        [ThreadStatic] private static int? scopedGroup;
        [ThreadStatic] private static int[] selectedGroups;
        [ThreadStatic] private static Pawn openingPawn;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11)
                return;
            if (!Bind())
            {
                Log.Error("[MPCompat_ProgressionAgriculture] Native crop/ownership bindings changed; scoped crop patch not installed.");
                return;
            }

            var component = AccessTools.TypeByName("ProgressionAgriculture.GameComponent_UnlockedCrops");
            var comp = AccessTools.TypeByName("ProgressionAgriculture.CompUnlockCrop");
            var driver = AccessTools.TypeByName("ProgressionAgriculture.JobDriver_UnlockCrop");

            var sow = AccessTools.Method(typeof(PlantUtility), nameof(PlantUtility.CanSowOnGrower), new[] { typeof(ThingDef), typeof(object) });
            var available = AccessTools.Method(typeof(Command_SetPlantToGrow), nameof(Command_SetPlantToGrow.IsPlantAvailable), new[] { typeof(ThingDef), typeof(Map) });
            var recipe = AccessTools.Method(typeof(RecipeDef), "AvailableOnNow", new[] { typeof(Thing), typeof(BodyPartRecord) });
            var getUnlock = AccessTools.Method(component, "IsCropUnlocked", new[] { typeof(ThingDef) });
            var unlockDirect = AccessTools.Method(component, "UnlockCrop", new[] { typeof(ThingDef) });
            var unlockAll = AccessTools.Method(component, "UnlockAllCrops", Type.EmptyTypes);
            var open = AccessTools.Method(comp, "Unlock", Type.EmptyTypes);
            var toils = AccessTools.DeclaredMethod(driver, "MakeNewToils", Type.EmptyTypes);
            var validList = AccessTools.Method(typeof(PlantUtility), nameof(PlantUtility.ValidPlantTypesForGrowers), new[] { typeof(List<IPlantToGrowSettable>) });
            var floatMenu = AccessTools.DeclaredMethod(comp, "CompFloatMenuOptions", new[] { typeof(Pawn) });
            if (new[] { sow, available, recipe, getUnlock, unlockDirect, unlockAll, open, toils, validList, floatMenu }.Any(m => m == null))
            {
                Log.Error("[MPCompat_ProgressionAgriculture] Crop target methods changed; scoped crop patch not installed.");
                return;
            }

            // Match the native agriculture add-on's list of GetPlantDefToGrow targets.
            var growers = GenTypes.AllTypes.Where(t => t != typeof(IPlantToGrowSettable)
                    && typeof(IPlantToGrowSettable).IsAssignableFrom(t))
                .Select(t => AccessTools.DeclaredMethod(t, "GetPlantDefToGrow", Type.EmptyTypes))
                .Where(m => m != null && !m.IsStatic && !m.IsAbstract && m.ReturnType == typeof(ThingDef))
                .Distinct().ToList();
            if (growers.Count == 0)
            {
                Log.Error("[MPCompat_ProgressionAgriculture] No native grower methods found; scoped crop patch not installed.");
                return;
            }

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), Package);
            foreach (string field in new[] { "gate", "pending", "tickCountdown", "groupKeys", "groupValues" })
                Multiplayer.RegisterLocalField(typeof(CropUnlockStore), field);
            var harmony = new Harmony("mpcompat.progressionagriculture");
            try
            {
                harmony.Patch(getUnlock, prefix: Hook(nameof(IsCropUnlockedPrefix)));
                harmony.Patch(unlockDirect, prefix: Hook(nameof(DirectUnlockPrefix)));
                harmony.Patch(unlockAll, prefix: Hook(nameof(UnlockAllPrefix)));
                harmony.Patch(open, prefix: Hook(nameof(BundleUnlockPrefix)));
                harmony.Patch(toils, postfix: Hook(nameof(UnlockToilsPostfix)));
                harmony.Patch(sow, prefix: Hook(nameof(CanSowPrefix)), finalizer: Hook(nameof(RestoreScope)));
                harmony.Patch(available, prefix: Hook(nameof(IsPlantAvailablePrefix)), finalizer: Hook(nameof(RestoreScope)));
                harmony.Patch(recipe, prefix: Hook(nameof(RecipeAvailablePrefix)), finalizer: Hook(nameof(RestoreScope)));
                // Native agriculture returns a lazy filter. Scope every MoveNext
                // to the intersection of selected growers, leaving nested
                // CanSowOnGrower checks free to use their particular owner.
                harmony.Patch(validList, postfix: new HarmonyMethod(AccessTools.Method(typeof(Startup), nameof(ValidListPostfix))) { priority = Priority.Last });
                harmony.Patch(floatMenu, postfix: Hook(nameof(FloatMenuPostfix)));
                foreach (var m in growers)
                    harmony.Patch(m, prefix: Hook(nameof(GrowerPrefix)), finalizer: Hook(nameof(RestoreScope)));
                Log.Message("[MPCompat_ProgressionAgriculture] Colony group unlock hooks installed (" + growers.Count + " grower bindings).");
            }
            catch (Exception ex)
            {
                harmony.UnpatchAll("mpcompat.progressionagriculture");
                Log.Error("[MPCompat_ProgressionAgriculture] Installation rolled back: " + ex.Message);
            }
        }

        private static HarmonyMethod Hook(string name) =>
            new HarmonyMethod(AccessTools.Method(typeof(Startup), name)) { priority = Priority.First };

        private static bool Bind()
        {
            tracked = AccessTools.Field(AccessTools.TypeByName("ProgressionAgriculture.DefGenerator_GenerateImpliedDefs_PreResolve_Patch"), "sowableCrops");
            cropDef = AccessTools.Field(AccessTools.TypeByName("ProgressionAgriculture.CompProperties_UnlockCrop"), "cropDef");
            rulesGetter = AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Rules");
            var data = AccessTools.TypeByName("ColonyTogether.SettlementData");
            activeGetter = AccessTools.PropertyGetter(data, "Active");
            settingsOwner = AccessTools.Method(data, "SettingsOwner", new[] { typeof(string), typeof(int), typeof(int) });
            cellOwner = AccessTools.Method(data, "CellOwner", new[] { typeof(Map), typeof(IntVec3) });
            colonyOfMap = AccessTools.Method("ColonyTogether.ColonyFactions:ColonyOfMap", new[] { data, typeof(Map) });
            return tracked?.FieldType == typeof(HashSet<ThingDef>) && cropDef?.FieldType == typeof(ThingDef)
                && rulesGetter != null && activeGetter != null && settingsOwner != null && cellOwner != null && colonyOfMap != null;
        }

        // If a session is joining and ownership data has not arrived, do not
        // accidentally expose the old global unlocks. Normal MP without separate
        // settlements, and single player, retain the original behavior.
        internal static bool SeparateMode
        {
            get
            {
                if (!Multiplayer.InSession) return false;
                object rules = rulesGetter?.Invoke(null, null);
                return rules == null || activeGetter?.Invoke(rules, null) is not false;
            }
        }

        private static int ActingGroup()
        {
            var player = Multiplayer.Player(Multiplayer.CurrentPlayer);
            return player != null && !player.IsSpectator ? Math.Max(0, player.Colony) : 0;
        }

        private static int MapGroup(Map map)
        {
            object rules = rulesGetter?.Invoke(null, null);
            return map != null && rules != null && colonyOfMap.Invoke(null, new object[] { rules, map }) is int id && id > 0
                ? id : 0;
        }

        internal static int GrowerGroup(object grower)
        {
            if (grower is Thing thing)
                return Math.Max(0, Multiplayer.ThingColony(thing));

            if (grower is not IPlantToGrowSettable settable || settable.Map == null)
                return 0;
            object rules = rulesGetter.Invoke(null, null);
            if (rules == null) return 0;

            if (grower is Zone zone &&
                settingsOwner.Invoke(rules, new object[] { "zone", zone.Map.uniqueID, zone.ID }) is int owned && owned > 0)
                return owned;

            // Prefer a whole-map owner only when ColonyTogether recognizes one.
            int mapGroup = MapGroup(settable.Map);
            if (mapGroup > 0) return mapGroup;

            // A zone on a map shared by several groups must be uniformly within
            // one owner's cells. Mixed/unclaimed zones never inherit the host's seeds.
            int group = 0;
            foreach (IntVec3 cell in settable.Cells)
            {
                if (cellOwner.Invoke(rules, new object[] { settable.Map, cell }) is not int cellGroup || cellGroup <= 0)
                    return 0;
                if (group > 0 && group != cellGroup) return 0;
                group = cellGroup;
            }
            return group;
        }

        private static void SetScope(int group, out int? previous)
        {
            previous = scopedGroup;
            scopedGroup = group;
        }

        private static void CanSowPrefix(object obj, out int? __state)
        {
            __state = scopedGroup;
            if (SeparateMode) SetScope(GrowerGroup(obj), out __state);
        }
        private static void GrowerPrefix(object __instance, out int? __state)
        {
            __state = scopedGroup;
            if (SeparateMode) SetScope(GrowerGroup(__instance), out __state);
        }
        private static void IsPlantAvailablePrefix(Map map, out int? __state)
        {
            __state = scopedGroup;
            if (SeparateMode && !scopedGroup.HasValue)
            {
                int group = MapGroup(map);
                SetScope(group > 0 ? group : ActingGroup(), out __state);
            }
        }
        private static void RecipeAvailablePrefix(Thing thing, out int? __state)
        {
            __state = scopedGroup;
            if (SeparateMode) SetScope(thing == null ? 0 : Math.Max(0, Multiplayer.ThingColony(thing)), out __state);
        }
        private static void RestoreScope(int? __state) => scopedGroup = __state;

        private static bool IsCropUnlockedPrefix(ThingDef cropDef, ref bool __result)
        {
            if (!SeparateMode) return true;
            if (tracked.GetValue(null) is HashSet<ThingDef> plants && !plants.Contains(cropDef))
                __result = true;
            else if (!scopedGroup.HasValue && selectedGroups != null)
                __result = selectedGroups.Length > 0 && selectedGroups.All(group => CropUnlockStore.Of?.Has(group, cropDef) == true);
            else
                __result = CropUnlockStore.Of?.Has(scopedGroup ?? ActingGroup(), cropDef) == true;
            return false;
        }

        private static void ValidListPostfix(List<IPlantToGrowSettable> sel, ref IEnumerable<ThingDef> __result)
        {
            if (SeparateMode && __result != null)
                __result = WrapList(__result, sel?.Select(GrowerGroup).Distinct().ToArray() ?? Array.Empty<int>());
        }

        private static IEnumerable<ThingDef> WrapList(IEnumerable<ThingDef> source, int[] groups)
        {
            using var enumerator = source.GetEnumerator();
            while (true)
            {
                int[] previous = selectedGroups;
                bool more;
                ThingDef value;
                try
                {
                    selectedGroups = groups;
                    more = enumerator.MoveNext();
                    value = more ? enumerator.Current : null;
                }
                finally { selectedGroups = previous; }
                if (!more) yield break;
                yield return value;
            }
        }

        private static void FloatMenuPostfix(Pawn pawn, ref IEnumerable<FloatMenuOption> __result)
        {
            if (SeparateMode && __result != null)
                __result = WrapMenu(__result, pawn == null ? 0 : Math.Max(0, Multiplayer.ThingColony(pawn)));
        }

        private static IEnumerable<FloatMenuOption> WrapMenu(IEnumerable<FloatMenuOption> source, int group)
        {
            using var enumerator = source.GetEnumerator();
            while (true)
            {
                int? previous = scopedGroup;
                bool more;
                FloatMenuOption option;
                try
                {
                    scopedGroup = group;
                    more = enumerator.MoveNext();
                    option = more ? enumerator.Current : null;
                }
                finally { scopedGroup = previous; }
                if (!more) yield break;
                yield return option;
            }
        }

        private static bool UnlockAllPrefix() => !SeparateMode;
        // Only the validated bundle job commits an unlock in scoped multiplayer.
        private static bool DirectUnlockPrefix() => !SeparateMode;

        private static void UnlockToilsPostfix(JobDriver __instance, ref IEnumerable<Toil> __result)
        {
            if (__result != null)
                __result = WrapToils(__instance, __result);
        }

        private static IEnumerable<Toil> WrapToils(JobDriver driver, IEnumerable<Toil> original)
        {
            foreach (Toil toil in original)
            {
                Action execute = toil?.initAction;
                if (execute != null)
                {
                    toil.initAction = () =>
                    {
                        Pawn previous = openingPawn;
                        openingPawn = driver.pawn;
                        try { execute(); }
                        finally { openingPawn = previous; }
                    };
                }
                yield return toil;
            }
        }

        private static bool BundleUnlockPrefix(ThingComp __instance)
        {
            if (!SeparateMode) return true;
            // Host owns the simulation. Never destroy a seed bundle on a replica
            // or grant it to whichever player happens to be viewing the map.
            if (!Multiplayer.IsHost || openingPawn == null || __instance?.parent == null)
                return false;
            Thing bundle = __instance.parent;
            if (bundle.Destroyed || bundle.MapHeld == null || openingPawn.MapHeld != bundle.MapHeld
                || openingPawn.CurJob?.GetTarget(TargetIndex.A).Thing != bundle)
                return false;

            int group = Multiplayer.ThingColony(openingPawn);
            int bundleGroup = Multiplayer.ThingColony(bundle);
            if (group <= 0 || (bundleGroup > 0 && bundleGroup != group))
                return false;
            ThingDef crop = cropDef.GetValue(__instance.props) as ThingDef;
            var store = CropUnlockStore.Of;
            if (crop == null || store == null || tracked.GetValue(null) is not HashSet<ThingDef> plants
                || !plants.Contains(crop))
                return false;

            // Duplicate concurrent openings are handled atomically; the second
            // bundle remains in the world and can be traded or used later.
            if (store.RecordUnlock(group, crop))
            {
                bundle.Destroy();
                Log.Message("[MPCompat_ProgressionAgriculture] Unlocked crop " + crop.defName + " for colony group " + group + ".");
            }
            return false;
        }
    }
}
