using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MPCompat.Shared;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_LfsPlants
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const int MaxBatchSize = 128; // ModActionValues list limit
        private const long OptimisticTtlMs = 5000L;

        private sealed class OptimisticPlant
        {
            public ThingDef Plant;
            public long ExpiresAtMs;
            public LfsPreviewScope Scope;
        }

        private static readonly Dictionary<IPlantToGrowSettable, OptimisticPlant> optimisticPlants =
            new Dictionary<IPlantToGrowSettable, OptimisticPlant>(ReferenceEqualityComparer.Instance);

        private static Func<bool> getPlantPickerOn;
        private static ConstructorInfo plantPickerCtor;
        private static FieldInfo settablesField;
        private static MethodInfo getPlantListPriorityMethod;

        private static string setPlantForZonesActionId;
        private static string setPlantForThingsActionId;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 7)
                return;

            Type plantPickerType = AccessTools.TypeByName("UIRethemed.Plants.PlantPicker");
            if (plantPickerType == null)
                return;

            MethodInfo onGetter = AccessTools.PropertyGetter(plantPickerType, "On");
            plantPickerCtor = AccessTools.Constructor(
                plantPickerType,
                new[] { typeof(List<IPlantToGrowSettable>), typeof(List<FloatMenuOption>), typeof(string) });
            settablesField = AccessTools.Field(typeof(Command_SetPlantToGrow), "settables");
            getPlantListPriorityMethod = AccessTools.Method(typeof(Command_SetPlantToGrow), "GetPlantListPriority", new[] { typeof(ThingDef) });

            MethodInfo processInputMethod = AccessTools.Method(typeof(Command_SetPlantToGrow), nameof(Command_SetPlantToGrow.ProcessInput));

            if (onGetter == null || plantPickerCtor == null || processInputMethod == null)
            {
                Log.Error("[MPCompat_LfsPlants] Expected UIRethemed.Plants members are missing; hooks were not installed.");
                return;
            }

            if (Multiplayer.Supports(nameof(Multiplayer.RegisterWindowRule)))
            {
                Multiplayer.RegisterWindowRule(plantPickerType, "local");
            }

            setPlantForZonesActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetPlantForZonesAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            setPlantForThingsActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetPlantForThingsAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setPlantForZonesActionId) || string.IsNullOrEmpty(setPlantForThingsActionId))
            {
                Log.Error("[MPCompat_LfsPlants] Failed to register host plant actions.");
                return;
            }

            getPlantPickerOn = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), onGetter);

            MethodInfo requestMethod = AccessTools.Method(typeof(Startup), nameof(RequestSetPlant));
            if (requestMethod != null)
                Multiplayer.RegisterLocalMethod(requestMethod);

            var harmony = new Harmony("mpcompat.lfs.plants");

            var processInputPrefix = new HarmonyMethod(typeof(Startup), nameof(ProcessInput_Prefix)) { priority = 900 };
            harmony.Patch(processInputMethod, prefix: processInputPrefix);

            foreach (Type subclass in GenTypes.AllSubclasses(typeof(Command_SetPlantToGrow)))
            {
                if (subclass == null || subclass.IsAbstract || subclass.IsGenericTypeDefinition)
                    continue;

                MethodInfo overrideMethod = AccessTools.DeclaredMethod(
                    subclass,
                    nameof(Command_SetPlantToGrow.ProcessInput),
                    new[] { typeof(Event) });
                if (overrideMethod != null && !overrideMethod.IsAbstract)
                {
                    harmony.Patch(overrideMethod, prefix: processInputPrefix);
                }
            }

            var getPlantPostfix = new HarmonyMethod(typeof(Startup), nameof(GetPlantDefToGrow_Postfix))
            {
                priority = 300
            };
            Type settableInterface = typeof(IPlantToGrowSettable);
            foreach (Type type in GenTypes.AllTypes)
            {
                if (type == null || type.IsInterface || type.IsGenericTypeDefinition || type == settableInterface
                    || !settableInterface.IsAssignableFrom(type))
                    continue;

                MethodInfo getPlantMethod = AccessTools.DeclaredMethod(type, nameof(IPlantToGrowSettable.GetPlantDefToGrow), Type.EmptyTypes);
                if (getPlantMethod != null && !getPlantMethod.IsAbstract && getPlantMethod.ReturnType == typeof(ThingDef))
                {
                    harmony.Patch(getPlantMethod, postfix: getPlantPostfix);
                }
            }

            Log.Message("[MPCompat_LfsPlants] Public RimworldMultiplayer.Api PlantPicker hooks installed.");
        }

        // API v11 has no zone or land permission query. Ask the same rules as native settings
        // and designations on the host. A missing bridge never grants access to a foreign map.
        private static class Ownership
        {
            private static readonly MethodInfo GetData = AccessTools.PropertyGetter("ColonyTogether.ColonyProgression:Data");
            private static readonly MethodInfo Active = AccessTools.PropertyGetter("ColonyTogether.SettlementData:Active");
            private static readonly MethodInfo MapFaction = AccessTools.Method("ColonyTogether.ColonyFactions:MapFaction");
            private static readonly MethodInfo ColonyOf = AccessTools.Method("ColonyTogether.ColonyFactions:ColonyOf");
            private static readonly MethodInfo Allows = AccessTools.Method("ColonyTogether.SettlementData:Allows");
            private static readonly MethodInfo Permits = AccessTools.Method("ColonyTogether.OwnershipRule:Permits");
            private static readonly MethodInfo TargetRule = AccessTools.Method("ColonyTogether.OwnershipRule:MaySet");

            internal static bool Allowed(Map map, MpPlayer player, Zone zone)
            {
                if (map == null || player == null || player.IsSpectator || !Find.Maps.Contains(map))
                    return false;

                // ColonyTogether enters the acting player's faction before invoking the action.
                Faction acting = Faction.OfPlayerSilentFail;
                if (acting == null)
                    return false;

                Faction owner = MapFaction?.Invoke(null, new object[] { map }) as Faction ?? map.ParentFaction;
                int actor = player.Colony;
                object data = GetData?.Invoke(null, null);
                // A zero settlement slot is normal only when separate settlements are disabled.
                if (actor <= 0 && data != null && Active?.Invoke(data, null) is true)
                    return false;
                if (owner?.def?.isPlayer == true)
                {
                    if (owner != acting && !Shared(data, actor, owner, "Zones"))
                        return false;
                }
                else if (actor > 0 && !HasPresence(map, acting))
                {
                    return false;
                }

                // Thing growers have already passed ControlRefusal.
                if (zone == null || actor <= 0)
                    return true;
                return data != null && TargetRule?.Invoke(null, new object[]
                    { data, actor, "zone", map.uniqueID, zone.ID })?.ToString() == "None";
            }

            private static bool HasPresence(Map map, Faction acting)
            {
                foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
                    if (pawn.Faction == acting)
                        return true;
                foreach (Building building in map.listerBuildings.allBuildingsColonist)
                    if (building.Faction == acting)
                        return true;
                return false;
            }

            private static bool Shared(object data, int actor, Faction owner, string grant)
            {
                if (data == null || actor <= 0 ||
                    ColonyOf?.Invoke(null, new object[] { data, owner }) is not int other || other <= 0)
                    return false;

                if (Allows?.Invoke(data, new object[] { actor, other }) is true)
                    return true;

                if (Permits?.GetParameters() is not { Length: 4 } parameters)
                    return false;
                Type flags = parameters[3].ParameterType;
                return flags?.IsEnum == true && Enum.TryParse(flags, grant, out object right)
                    && Permits.Invoke(null, new object[] { data, actor, other, right }) is true;
            }
        }

        private static void CheckRoofWarning(IPlantToGrowSettable settable, ThingDef plantDef, ref bool warnedRoof)
        {
            if (warnedRoof || plantDef.plant == null || !plantDef.plant.interferesWithRoof || settable.Map == null)
                return;

            foreach (IntVec3 cell in settable.Cells)
            {
                if (cell.Roofed(settable.Map))
                {
                    Messages.Message(
                        "MessagePlantIncompatibleWithRoof".Translate(Find.ActiveLanguageWorker.Pluralize(plantDef.LabelCap)),
                        MessageTypeDefOf.CautionInput,
                        historical: false);
                    warnedRoof = true;
                    break;
                }
            }
        }

        private static void SetPlantForZonesAction(List<Zone> zones, ThingDef plantDef)
        {
            int slot = Multiplayer.CurrentPlayer;
            MpPlayer player = Multiplayer.Player(slot);
            if (player == null || player.IsSpectator)
                throw new InvalidOperationException("Spectators cannot change growing zone crops.");

            if (plantDef?.plant == null)
                throw new InvalidOperationException("Invalid plant definition.");

            if (zones == null || zones.Count == 0 || zones.Count > MaxBatchSize)
                throw new InvalidOperationException("Invalid growing zone batch.");

            foreach (Zone zone in zones)
            {
                if (zone is not IPlantToGrowSettable settable || zone.Map == null
                    || !zone.Map.zoneManager.AllZones.Contains(zone))
                    throw new InvalidOperationException("Growing zone is no longer available.");

                if (!Ownership.Allowed(zone.Map, player, zone))
                    throw new InvalidOperationException("This growing zone belongs to another colony.");

                ValidateCrop(settable, plantDef);
            }

            ApplyCrop(zones, plantDef, slot);
        }

        private static void SetPlantForThingsAction(List<Thing> things, ThingDef plantDef)
        {
            int slot = Multiplayer.CurrentPlayer;
            MpPlayer player = Multiplayer.Player(slot);
            if (player == null || player.IsSpectator)
                throw new InvalidOperationException("Spectators cannot change plant grower crops.");

            if (plantDef?.plant == null)
                throw new InvalidOperationException("Invalid plant definition.");

            if (things == null || things.Count == 0 || things.Count > MaxBatchSize)
                throw new InvalidOperationException("Invalid plant grower batch.");

            foreach (Thing thing in things)
            {
                if (thing is not IPlantToGrowSettable settable || !thing.Spawned || thing.Map == null)
                    throw new InvalidOperationException("Plant grower is no longer available.");

                string refusal = Multiplayer.ControlRefusal(slot, thing);
                if (refusal.Length != 0)
                    throw new InvalidOperationException(refusal);

                if (!Ownership.Allowed(thing.Map, player, null))
                    throw new InvalidOperationException("This grower belongs to another colony.");

                ValidateCrop(settable, plantDef);
            }

            ApplyCrop(things, plantDef, slot);
        }

        private static void ValidateCrop(IPlantToGrowSettable settable, ThingDef plantDef)
        {
            if (!PlantUtility.CanSowOnGrower(plantDef, settable)
                || !Command_SetPlantToGrow.IsPlantAvailable(plantDef, settable.Map))
                throw new InvalidOperationException("This crop cannot be grown here.");
        }

        private static void ApplyCrop<T>(List<T> batch, ThingDef plantDef, int slot)
        {
            // Validate every member first so a rejected batch has no partial changes to roll back.
            bool warnedRoof = false;
            foreach (T item in batch)
            {
                var settable = (IPlantToGrowSettable)(object)item;
                settable.SetPlantDefToGrow(plantDef);
                Multiplayer.AsPlayer(slot, () => CheckRoofWarning(settable, plantDef, ref warnedRoof));
            }
        }

        private static bool ProcessInput_Prefix(Command_SetPlantToGrow __instance)
        {
            if (__instance == null || !Multiplayer.InSession || Multiplayer.IsHost)
                return true;

            try
            {
                if (!getPlantPickerOn())
                    return true;

                var settables = new List<IPlantToGrowSettable>();
                if (settablesField?.GetValue(__instance) is List<IPlantToGrowSettable> existing)
                {
                    foreach (IPlantToGrowSettable item in existing)
                    {
                        if (item != null && !settables.Contains(item))
                            settables.Add(item);
                    }
                }

                if (__instance.settable != null && !settables.Contains(__instance.settable))
                    settables.Add(__instance.settable);

                if (settables.Count == 0 || settables[0].Map == null)
                    return false;

                using (Multiplayer.LocalScope())
                {
                    Map map = settables[0].Map;
                    var available = new List<ThingDef>();
                    foreach (ThingDef plantDef in PlantUtility.ValidPlantTypesForGrowers(settables))
                    {
                        if (plantDef != null && Command_SetPlantToGrow.IsPlantAvailable(plantDef, map))
                            available.Add(plantDef);
                    }

                    if (available.Count == 0)
                    {
                        string emptyMsg = settables[0].GetPlantDefToGrow() != null
                            ? "No other plants are available to grow here."
                            : "No available plants to grow here.";
                        Messages.Message(emptyMsg, MessageTypeDefOf.RejectInput, historical: false);
                        return false;
                    }

                    available.SortBy(x => -PriorityOf(__instance, x), x => x.label);

                    string tutorTag = __instance.tutorTag;
                    var options = new List<FloatMenuOption>(available.Count);
                    for (int i = 0; i < available.Count; i++)
                    {
                        ThingDef plantDef = available[i];
                        string label = plantDef.LabelCap;
                        if (plantDef.plant.sowMinSkill > 0)
                            label = label + " (" + "MinSkill".Translate() + ": " + plantDef.plant.sowMinSkill + ")";

                        var option = new FloatMenuOption(
                            label,
                            () => RequestSetPlant(settables, plantDef, tutorTag),
                            plantDef,
                            null,
                            false,
                            MenuOptionPriority.Default,
                            null,
                            null,
                            29f,
                            rect => Widgets.InfoCardButton(rect.x + 5f, rect.y + (rect.height - 24f) / 2f, plantDef));

                        options.Add(option);
                    }

                    var picker = (Window)plantPickerCtor.Invoke(new object[] { settables, options, null });
                    Find.WindowStack.Add(picker);
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"[MPCompat_LfsPlants] Failed opening local PlantPicker; falling back to default menu: {ex}", 0x4C465001);
                return true;
            }
        }

        private static float PriorityOf(Command_SetPlantToGrow command, ThingDef plantDef)
        {
            if (getPlantListPriorityMethod == null || command == null || plantDef == null)
                return 0f;

            try
            {
                return (float)getPlantListPriorityMethod.Invoke(command, new object[] { plantDef });
            }
            catch
            {
                return 0f;
            }
        }

        private static void RequestSetPlant(List<IPlantToGrowSettable> settables, ThingDef plantDef, string tutorTag)
        {
            if (settables == null || settables.Count == 0 || plantDef == null)
                return;
            var scope = LfsPreviewScope.Capture();
            if (!scope.HasValue)
                return;

            string eventKey = string.IsNullOrEmpty(tutorTag) ? null : tutorTag + "-" + plantDef.defName;
            if (eventKey != null && !TutorSystem.AllowAction(eventKey))
                return;

            var zones = new List<Zone>();
            var things = new List<Thing>();
            long now = Environment.TickCount64;
            long expiresAt = now + OptimisticTtlMs;

            if (optimisticPlants.Count > 32)
            {
                var expired = new List<IPlantToGrowSettable>();
                foreach (var kv in optimisticPlants)
                {
                    if (now > kv.Value.ExpiresAtMs)
                        expired.Add(kv.Key);
                }
                for (int i = 0; i < expired.Count; i++)
                    optimisticPlants.Remove(expired[i]);
            }

            var pending = new OptimisticPlant { Plant = plantDef, ExpiresAtMs = expiresAt, Scope = scope.Value };
            foreach (IPlantToGrowSettable settable in settables)
            {
                if (settable is Zone z)
                    zones.Add(z);
                else if (settable is Thing t)
                    things.Add(t);
                else
                    continue;
                optimisticPlants[settable] = pending;
            }

            foreach (List<Zone> batch in Batches(zones))
            {
                Multiplayer.RequestAction(
                    setPlantForZonesActionId,
                    1,
                    new object[] { batch, plantDef },
                    (status, _, reason) =>
                    {
                        if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        {
                            ClearOptimistic(batch, pending);
                            Log.Warning("[MPCompat_LfsPlants] Zone plant change refused: " + reason);
                        }
                    });
            }

            foreach (List<Thing> batch in Batches(things))
            {
                Multiplayer.RequestAction(
                    setPlantForThingsActionId,
                    1,
                    new object[] { batch, plantDef },
                    (status, _, reason) =>
                    {
                        if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        {
                            ClearOptimistic(batch, pending);
                            Log.Warning("[MPCompat_LfsPlants] Grower plant change refused: " + reason);
                        }
                    });
            }

            PlayerKnowledgeDatabase.KnowledgeDemonstrated(ConceptDefOf.SetGrowingZonePlant, KnowledgeAmount.Total);
            if (eventKey != null)
                TutorSystem.Notify_Event(eventKey);
        }

        private static IEnumerable<List<T>> Batches<T>(List<T> items)
        {
            for (int i = 0; i < items.Count; i += MaxBatchSize)
                yield return items.GetRange(i, Math.Min(items.Count - i, MaxBatchSize));
        }

        private static void ClearOptimistic<T>(List<T> items, OptimisticPlant pending)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is IPlantToGrowSettable settable
                    && optimisticPlants.TryGetValue(settable, out OptimisticPlant cur)
                    && ReferenceEquals(cur, pending))
                {
                    optimisticPlants.Remove(settable);
                }
            }
        }

        private static void GetPlantDefToGrow_Postfix(object __instance, ref ThingDef __result)
        {
            if (optimisticPlants.Count == 0 || Scribe.mode != LoadSaveMode.Inactive
                || !Multiplayer.InSession || Multiplayer.IsHost)
                return;

            if (__instance is IPlantToGrowSettable settable && optimisticPlants.TryGetValue(settable, out OptimisticPlant entry))
            {
                if (__result == entry.Plant || Environment.TickCount64 > entry.ExpiresAtMs ||
                    !entry.Scope.IsCurrent())
                {
                    optimisticPlants.Remove(settable);
                    return;
                }
                __result = entry.Plant;
            }
        }
    }
}
