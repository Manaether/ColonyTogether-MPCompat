using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MPCompat.Shared;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsWildlife
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const long OptimisticTtlMs = 5000L;

        private sealed class OptimisticMark
        {
            public bool Active;
            public long ExpiresAtMs;
            public LfsPreviewScope Scope;
        }

        private static readonly Dictionary<(int PawnId, DesignationDef Def), OptimisticMark> optimistic =
            new Dictionary<(int, DesignationDef), OptimisticMark>();

        private static FieldInfo animalHuntingField;
        private static FieldInfo animalTamingField;
        private static Action wildlifeSetDirty;
        private static Func<Pawn, bool> canHuntFunc;
        private static Func<Pawn, bool> canTameFunc;
        private static string setMarkActionId;

        private static readonly MethodInfo TargetDesignationOn = AccessTools.Method(
            typeof(DesignationManager), nameof(DesignationManager.DesignationOn), new[] { typeof(Thing), typeof(DesignationDef) });
        private static readonly MethodInfo TargetTryRemoveDesignationOn = AccessTools.Method(
            typeof(DesignationManager), nameof(DesignationManager.TryRemoveDesignationOn), new[] { typeof(Thing), typeof(DesignationDef) });
        private static readonly MethodInfo TargetAddDesignation = AccessTools.Method(
            typeof(DesignationManager), nameof(DesignationManager.AddDesignation), new[] { typeof(Designation) });
        private static readonly MethodInfo TargetRemoveDesignation = AccessTools.Method(
            typeof(DesignationManager), nameof(DesignationManager.RemoveDesignation), new[] { typeof(Designation) });

        private static readonly MethodInfo EffectiveDesignationOnMethod = AccessTools.Method(
            typeof(Startup), nameof(EffectiveDesignationOn), new[] { typeof(DesignationManager), typeof(Thing), typeof(DesignationDef) });
        private static readonly MethodInfo EffectiveTryRemoveDesignationOnMethod = AccessTools.Method(
            typeof(Startup), nameof(EffectiveTryRemoveDesignationOn), new[] { typeof(DesignationManager), typeof(Thing), typeof(DesignationDef) });
        private static readonly MethodInfo RelayAddDesignationMethod = AccessTools.Method(
            typeof(Startup), nameof(RelayAddDesignation), new[] { typeof(DesignationManager), typeof(Designation) });
        private static readonly MethodInfo RelayRemoveDesignationMethod = AccessTools.Method(
            typeof(Startup), nameof(RelayRemoveDesignation), new[] { typeof(DesignationManager), typeof(Designation) });

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            Type wildlifeDataType = AccessTools.TypeByName("UIRethemed.Wildlife.WildlifeData");
            Type wildlifeActionsType = AccessTools.TypeByName("UIRethemed.Wildlife.WildlifeActions");
            Type animalType = AccessTools.TypeByName("UIRethemed.Wildlife.Animal");
            if (wildlifeDataType == null || wildlifeActionsType == null || animalType == null)
                return;

            MethodInfo readMethod = AccessTools.Method(wildlifeDataType, "Read", new[] { typeof(Pawn) });
            MethodInfo setDirtyMethod = AccessTools.Method(wildlifeDataType, "SetDirty", Type.EmptyTypes);
            MethodInfo canHuntMethod = AccessTools.Method(wildlifeActionsType, "CanHunt", new[] { typeof(Pawn) });
            MethodInfo canTameMethod = AccessTools.Method(wildlifeActionsType, "CanTame", new[] { typeof(Pawn) });
            MethodInfo markMethod = FindMarkMethod(wildlifeActionsType);
            animalHuntingField = AccessTools.Field(animalType, "hunting");
            animalTamingField = AccessTools.Field(animalType, "taming");

            if (readMethod == null || setDirtyMethod == null || markMethod == null
                || canHuntMethod == null || canTameMethod == null
                || animalHuntingField == null || animalTamingField == null
                || TargetDesignationOn == null || TargetTryRemoveDesignationOn == null
                || TargetAddDesignation == null || TargetRemoveDesignation == null)
            {
                Log.Error("[MPCompat_LfsWildlife] Expected UIRethemed.Wildlife members are missing; hooks were not installed.");
                return;
            }

            setMarkActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(SetWildlifeMarkAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(setMarkActionId))
            {
                Log.Error("[MPCompat_LfsWildlife] Failed to register SetWildlifeMarkAction.");
                return;
            }

            wildlifeSetDirty = (Action)Delegate.CreateDelegate(typeof(Action), setDirtyMethod);
            canHuntFunc = (Func<Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, bool>), canHuntMethod);
            canTameFunc = (Func<Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, bool>), canTameMethod);

            var harmony = new Harmony("mpcompat.lfs.wildlife");

            harmony.Patch(readMethod, postfix: new HarmonyMethod(typeof(Startup), nameof(Read_Postfix)));
            harmony.Patch(markMethod, transpiler: new HarmonyMethod(typeof(Startup), nameof(Mark_Transpiler)));
            harmony.Patch(TargetAddDesignation, postfix: new HarmonyMethod(typeof(Startup), nameof(AddDesignation_Postfix)));
            harmony.Patch(TargetRemoveDesignation, postfix: new HarmonyMethod(typeof(Startup), nameof(RemoveDesignation_Postfix)));

            Log.Message("[MPCompat_LfsWildlife] Public RimworldMultiplayer.Api wildlife designation hooks installed.");
        }

        private static MethodInfo FindMarkMethod(Type type)
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == "Mark" && method.GetParameters().Length == 4)
                    return method;
            }
            return null;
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
            private static readonly MethodInfo TargetRule = AccessTools.Method("ColonyTogether.OwnershipRule:MayMark");

            internal static bool Allowed(Map map, MpPlayer player, Pawn pawn, DesignationDef def)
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
                    if (owner != acting && !Shared(data, actor, owner, def == DesignationDefOf.Hunt ? "Hunting" : "AnimalHandling"))
                        return false;
                }
                else if (actor > 0 && !HasPresence(map, acting))
                {
                    return false;
                }

                if (actor <= 0)
                    return true;
                return data != null && TargetRule?.Invoke(null, new object[]
                    { data, actor, def.defName, map, pawn.PositionHeld })?.ToString() == "None";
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

        private static void SetWildlifeMarkAction(Pawn pawn, DesignationDef def, bool on)
        {
            int slot = Multiplayer.CurrentPlayer;
            MpPlayer player = Multiplayer.Player(slot);
            if (player != null && player.IsSpectator)
                throw new InvalidOperationException("Spectators cannot mark wildlife.");

            if (def != DesignationDefOf.Hunt && def != DesignationDefOf.Tame)
                throw new InvalidOperationException("Unsupported wildlife designation.");

            Map map = pawn?.MapHeld;
            if (map == null || !pawn.SpawnedOrAnyParentSpawned || pawn.Dead || pawn.Destroyed || pawn.Faction?.def?.isPlayer == true)
                throw new InvalidOperationException("Target animal is unavailable.");

            if (!Ownership.Allowed(map, player, pawn, def))
                throw new InvalidOperationException("This map belongs to another colony.");

            DesignationManager dm = map.designationManager;
            if (!on)
            {
                dm.TryRemoveDesignationOn(pawn, def);
                return;
            }

            bool isHunt = def == DesignationDefOf.Hunt;
            if (!(isHunt ? canHuntFunc(pawn) : canTameFunc(pawn)))
                throw new InvalidOperationException(isHunt ? "Animal cannot be hunted." : "Animal cannot be tamed.");

            DesignationDef opposite = isHunt ? DesignationDefOf.Tame : DesignationDefOf.Hunt;
            if (dm.DesignationOn(pawn, opposite) != null && !Ownership.Allowed(map, player, pawn, opposite))
                throw new InvalidOperationException("Cannot replace another colony's wildlife designation.");
            dm.TryRemoveDesignationOn(pawn, opposite);
            if (dm.DesignationOn(pawn, def) == null)
            {
                dm.AddDesignation(new Designation(pawn, def));
            }
        }

        private static bool TryGetOptimistic(Thing thing, DesignationDef def, out bool active)
        {
            active = false;
            if (optimistic.Count == 0 || !Multiplayer.InSession || Multiplayer.IsHost || thing == null || def == null)
                return false;

            var key = (thing.thingIDNumber, def);
            if (!optimistic.TryGetValue(key, out OptimisticMark entry))
                return false;
            if (Environment.TickCount64 > entry.ExpiresAtMs || !entry.Scope.IsCurrent())
            {
                optimistic.Remove(key);
                return false;
            }

            DesignationManager mgr = thing.MapHeld?.designationManager;
            bool real = mgr != null && mgr.DesignationOn(thing, def) != null;
            if (real == entry.Active)
            {
                optimistic.Remove(key);
                return false;
            }

            active = entry.Active;
            return true;
        }

        private static void Read_Postfix(Pawn pawn, object __result)
        {
            if (pawn == null || __result == null)
                return;

            if (TryGetOptimistic(pawn, DesignationDefOf.Hunt, out bool huntActive))
                animalHuntingField.SetValue(__result, huntActive);

            if (TryGetOptimistic(pawn, DesignationDefOf.Tame, out bool tameActive))
                animalTamingField.SetValue(__result, tameActive);
        }

        private static Designation EffectiveDesignationOn(DesignationManager mgr, Thing thing, DesignationDef def)
        {
            Designation actual = mgr.DesignationOn(thing, def);
            if (TryGetOptimistic(thing, def, out bool active))
                return active ? (actual ?? new Designation(thing, def)) : null;
            return actual;
        }

        private static void EffectiveTryRemoveDesignationOn(DesignationManager mgr, Thing thing, DesignationDef def)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
            {
                mgr.TryRemoveDesignationOn(thing, def);
                return;
            }

            if (thing != null && (def == DesignationDefOf.Hunt || def == DesignationDefOf.Tame))
            {
                var scope = LfsPreviewScope.Capture();
                if (!scope.HasValue)
                    return;
                var key = (thing.thingIDNumber, def);
                optimistic[key] = new OptimisticMark
                {
                    Active = false,
                    ExpiresAtMs = Environment.TickCount64 + OptimisticTtlMs,
                    Scope = scope.Value
                };
            }
        }

        private static void DispatchMark(Pawn pawn, DesignationDef def, bool on)
        {
            if (pawn == null || (def != DesignationDefOf.Hunt && def != DesignationDefOf.Tame))
                return;
            var scope = LfsPreviewScope.Capture();
            if (!scope.HasValue)
                return;

            long expiresAt = Environment.TickCount64 + OptimisticTtlMs;
            var key = (pawn.thingIDNumber, def);
            var pending = new OptimisticMark { Active = on, ExpiresAtMs = expiresAt, Scope = scope.Value };
            optimistic[key] = pending;

            DesignationDef opposite = def == DesignationDefOf.Hunt ? DesignationDefOf.Tame : DesignationDefOf.Hunt;
            var oppositeKey = (pawn.thingIDNumber, opposite);
            OptimisticMark oppositePending = null;
            if (on)
            {
                oppositePending = new OptimisticMark { Active = false, ExpiresAtMs = expiresAt, Scope = scope.Value };
                optimistic[oppositeKey] = oppositePending;
            }

            Multiplayer.RequestAction(
                setMarkActionId,
                1,
                new object[] { pawn, def, on },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        if (optimistic.TryGetValue(key, out OptimisticMark cur) && cur == pending)
                            optimistic.Remove(key);
                        if (oppositePending != null && optimistic.TryGetValue(oppositeKey, out var oppositeCurrent)
                            && oppositeCurrent == oppositePending)
                            optimistic.Remove(oppositeKey);
                        wildlifeSetDirty?.Invoke();
                        Log.Warning("[MPCompat_LfsWildlife] Wildlife designation refused: " + reason);
                    }
                });
        }

        private static void RelayAddDesignation(DesignationManager mgr, Designation des)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
            {
                mgr.AddDesignation(des);
                return;
            }

            if (des?.target.Thing is Pawn pawn && (des.def == DesignationDefOf.Hunt || des.def == DesignationDefOf.Tame))
            {
                DispatchMark(pawn, des.def, true);
            }
        }

        private static void RelayRemoveDesignation(DesignationManager mgr, Designation des)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost)
            {
                mgr.RemoveDesignation(des);
                return;
            }

            if (des?.target.Thing is Pawn pawn && (des.def == DesignationDefOf.Hunt || des.def == DesignationDefOf.Tame))
            {
                DispatchMark(pawn, des.def, false);
            }
        }

        private static IEnumerable<CodeInstruction> Mark_Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int replaced = 0;
            var list = new List<CodeInstruction>(instructions);

            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ins = list[i];
                if (ins.opcode != OpCodes.Callvirt && ins.opcode != OpCodes.Call)
                    continue;

                if (Equals(ins.operand, TargetDesignationOn))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = EffectiveDesignationOnMethod;
                    replaced++;
                }
                else if (Equals(ins.operand, TargetTryRemoveDesignationOn))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = EffectiveTryRemoveDesignationOnMethod;
                    replaced++;
                }
                else if (Equals(ins.operand, TargetAddDesignation))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = RelayAddDesignationMethod;
                    replaced++;
                }
                else if (Equals(ins.operand, TargetRemoveDesignation))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = RelayRemoveDesignationMethod;
                    replaced++;
                }
            }

            if (replaced == 0)
            {
                Log.Warning($"[MPCompat_LfsWildlife] Transpiler found no DesignationManager calls in {original?.DeclaringType?.FullName}.{original?.Name}.");
            }

            return list;
        }

        private static void AddDesignation_Postfix(Designation newDes)
        {
            if (newDes != null && (newDes.def == DesignationDefOf.Hunt || newDes.def == DesignationDefOf.Tame))
                wildlifeSetDirty?.Invoke();
        }

        private static void RemoveDesignation_Postfix(Designation des)
        {
            if (des != null && (des.def == DesignationDefOf.Hunt || des.def == DesignationDefOf.Tame))
                wildlifeSetDirty?.Invoke();
        }
    }
}
