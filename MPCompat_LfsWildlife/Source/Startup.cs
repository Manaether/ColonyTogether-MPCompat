using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsWildlife
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const long OptimisticTtlMs = 5000L;

        private struct OptimisticMark
        {
            public bool Active;
            public long ExpiresAtMs;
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

        private static bool IsMapAllowedForPlayer(Map map, MpPlayer player)
        {
            if (map == null || player == null || player.IsHost || player.Colony <= 0)
                return true;

            bool sawOther = false;
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
            {
                int colony = Multiplayer.ThingColony(pawn);
                if (colony == player.Colony || colony == 0)
                    return true;
                if (colony > 0)
                    sawOther = true;
            }

            if (!sawOther && map.listerBuildings != null)
            {
                foreach (Building building in map.listerBuildings.allBuildingsColonist)
                {
                    int colony = Multiplayer.ThingColony(building);
                    if (colony == player.Colony || colony == 0)
                        return true;
                    if (colony > 0)
                        sawOther = true;
                }
            }

            return !sawOther;
        }

        private static void SetWildlifeMarkAction(Pawn pawn, DesignationDef def, bool on)
        {
            int slot = Multiplayer.CurrentPlayer;
            MpPlayer player = Multiplayer.Player(slot);
            if (player != null && player.IsSpectator)
                throw new InvalidOperationException("Spectators cannot mark wildlife.");

            if (def != DesignationDefOf.Hunt && def != DesignationDefOf.Tame)
                throw new InvalidOperationException("Unsupported wildlife designation.");

            Map map = pawn.MapHeld;
            if (map == null || pawn.Dead || pawn.Destroyed)
                throw new InvalidOperationException("Target animal is unavailable.");

            if (!IsMapAllowedForPlayer(map, player))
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

            DesignationManager mgr = thing.MapHeld?.designationManager;
            bool real = mgr != null && mgr.DesignationOn(thing, def) != null;
            if (real == entry.Active || Environment.TickCount64 > entry.ExpiresAtMs)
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
                var key = (thing.thingIDNumber, def);
                optimistic[key] = new OptimisticMark
                {
                    Active = false,
                    ExpiresAtMs = Environment.TickCount64 + OptimisticTtlMs
                };
            }
        }

        private static void DispatchMark(Pawn pawn, DesignationDef def, bool on)
        {
            if (pawn == null || (def != DesignationDefOf.Hunt && def != DesignationDefOf.Tame))
                return;

            long expiresAt = Environment.TickCount64 + OptimisticTtlMs;
            var key = (pawn.thingIDNumber, def);
            optimistic[key] = new OptimisticMark { Active = on, ExpiresAtMs = expiresAt };

            if (on)
            {
                DesignationDef opposite = def == DesignationDefOf.Hunt ? DesignationDefOf.Tame : DesignationDefOf.Hunt;
                optimistic[(pawn.thingIDNumber, opposite)] = new OptimisticMark { Active = false, ExpiresAtMs = expiresAt };
            }

            Multiplayer.RequestAction(
                setMarkActionId,
                1,
                new object[] { pawn, def, on },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        if (optimistic.TryGetValue(key, out OptimisticMark cur)
                            && cur.Active == on && cur.ExpiresAtMs == expiresAt)
                        {
                            optimistic.Remove(key);
                        }
                        if (on)
                        {
                            DesignationDef opposite = def == DesignationDefOf.Hunt ? DesignationDefOf.Tame : DesignationDefOf.Hunt;
                            var oppKey = (pawn.thingIDNumber, opposite);
                            if (optimistic.TryGetValue(oppKey, out OptimisticMark oppCur)
                                && !oppCur.Active && oppCur.ExpiresAtMs == expiresAt)
                            {
                                optimistic.Remove(oppKey);
                            }
                        }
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
