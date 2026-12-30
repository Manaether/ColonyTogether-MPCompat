using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsInspectorTabs
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string HarmonyId = "mpcompat.lfs.inspectortabs";
        private const string TargetPackageId = "LazyFridayStudio.UIRethemed.InspectorTabs";

        private const int OpOrder = 1;
        private const int OpCancel = 2;
        private const int OpOrderItem = 3;
        private const int OpCancelItem = 4;

        private static readonly string[] HealthFoldLocalFields = { "pawns", "pawnKeys", "pawnValues" };
        private static readonly string[] HealthPawnFoldsLocalFields = { "parts", "partKeys", "partValues" };
        private static readonly string[] HealthPartFoldLocalFields = { "seen" };

        private static string gearStripActionId;

        [ThreadStatic]
        private static bool executingHostAction;

        [ThreadStatic]
        private static Pawn activeFoodMenuPawn;

        [ThreadStatic]
        private static FoodPolicy activeFoodMenuCurrent;

        private static readonly MethodInfo AllFoodRestrictionsGetter =
            AccessTools.PropertyGetter(typeof(FoodRestrictionDatabase), nameof(FoodRestrictionDatabase.AllFoodRestrictions));

        private static readonly MethodInfo VisibleFoodPoliciesMethod =
            AccessTools.Method(typeof(Startup), nameof(VisibleFoodPolicies), new[] { typeof(FoodRestrictionDatabase) });

        private static Type gearStripItemsType;
        private static Type gearStripKindType;

        private static MethodInfo stripOrderMethod;
        private static MethodInfo stripCancelMethod;
        private static MethodInfo stripOrderItemMethod;
        private static MethodInfo stripCancelItemMethod;
        private static MethodInfo stripTargetOfMethod;
        private static MethodInfo stripPawnOfMethod;
        private static MethodInfo stripGearMethod;
        private static MethodInfo stripWhyNotMethod;
        private static MethodInfo stripTakesMethod;
        private static object everythingKind;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 5)
                return;

            Type healthFoldsType = AccessTools.TypeByName("UIRethemed.InspectorTabs.HealthFolds");
            Type healthPawnFoldsType = AccessTools.TypeByName("UIRethemed.InspectorTabs.HealthFolds+PawnFolds");
            Type healthPartFoldType = AccessTools.TypeByName("UIRethemed.InspectorTabs.HealthFolds+PartFold");
            Type healthTabType = AccessTools.TypeByName("UIRethemed.InspectorTabs.HealthTab");
            Type gearTabType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearTab");
            Type bioTabType = AccessTools.TypeByName("UIRethemed.InspectorTabs.BioTab");
            Type socialTabType = AccessTools.TypeByName("UIRethemed.InspectorTabs.SocialTab");
            Type careChoiceDefType = AccessTools.TypeByName("UIRethemed.InspectorTabs.CareChoiceDef");
            Type careChoiceType = AccessTools.TypeByName("UIRethemed.InspectorTabs.CareChoice");
            Type policyReadingType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearTab+PolicyReading");
            Type gearStripType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearStrip");
            gearStripItemsType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearStripItems");
            gearStripKindType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearStripKind");
            Type gearCompareWindowType = AccessTools.TypeByName("UIRethemed.InspectorTabs.GearCompareWindow");

            if (healthFoldsType == null && gearStripType == null && healthTabType == null)
                return;

            Multiplayer.RegisterCompatibilityFor(typeof(Startup), TargetPackageId);

            RegisterLocalFields(healthFoldsType, HealthFoldLocalFields);
            RegisterLocalFields(healthPawnFoldsType, HealthPawnFoldsLocalFields);
            RegisterLocalFields(healthPartFoldType, HealthPartFoldLocalFields);

            if (healthTabType != null)
            {
                RegisterLocalMethod(healthTabType, "OpenOperationsMenu", new[] { typeof(Pawn), typeof(Thing) });
                RegisterLocalMethod(healthTabType, "OpenFoodMenu", new[] { typeof(Pawn), typeof(FoodPolicy) });
                RegisterLocalMethod(healthTabType, "OpenMedicineMenu", new[] { typeof(Pawn) });
                RegisterLocalMethod(healthTabType, "OpenCareMenu", new[] { typeof(Pawn), typeof(List<Hediff>) });
                if (careChoiceDefType != null && careChoiceType != null)
                {
                    RegisterLocalMethod(healthTabType, "OpenCareChoiceMenu", new[] { typeof(Pawn), careChoiceDefType, careChoiceType });
                }
            }

            if (gearTabType != null)
            {
                if (policyReadingType != null)
                {
                    RegisterLocalMethod(gearTabType, "OpenPolicyMenu", new[] { typeof(Pawn), policyReadingType });
                }
                RegisterLocalMethod(gearTabType, "OpenSlotMenu", new[] { typeof(Pawn), typeof(int) });
                RegisterLocalMethod(gearTabType, "OpenPawnActions", new[] { typeof(Pawn) });
            }

            if (bioTabType != null)
            {
                RegisterLocalMethod(bioTabType, "OpenRenounceTitleMenu", new[] { typeof(Pawn) });
                RegisterLocalMethod(bioTabType, "BuildChips", new[] { typeof(Pawn) });
            }

            if (socialTabType != null)
            {
                RegisterLocalMethod(socialTabType, "OpenRoleRitual", new[] { typeof(Precept_Ritual), typeof(TargetInfo), typeof(Pawn), typeof(Precept_Role) });
            }

            if (gearCompareWindowType != null && !gearCompareWindowType.IsAbstract && typeof(Window).IsAssignableFrom(gearCompareWindowType))
            {
                string res = Multiplayer.RegisterWindowRule(gearCompareWindowType, "local");
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning($"[MPCompat_LfsInspectorTabs] Failed to register GearCompareWindow as local: {res}");
                }
            }

            if (gearStripType == null || gearStripItemsType == null || gearStripKindType == null)
            {
                Log.Warning("[MPCompat_LfsInspectorTabs] GearStrip types missing; strip relay was not installed.");
                return;
            }

            stripOrderMethod = AccessTools.Method(gearStripType, "Order", new[] { typeof(Thing), gearStripKindType });
            stripCancelMethod = AccessTools.Method(gearStripType, "Cancel", new[] { typeof(Thing), gearStripKindType });
            stripOrderItemMethod = AccessTools.Method(gearStripType, "OrderItem", new[] { typeof(Pawn), typeof(Thing) });
            stripCancelItemMethod = AccessTools.Method(gearStripType, "CancelItem", new[] { typeof(Pawn), typeof(Thing) });
            stripTargetOfMethod = AccessTools.Method(gearStripType, "TargetOf", new[] { typeof(Pawn) });
            stripPawnOfMethod = AccessTools.Method(gearStripType, "PawnOf", new[] { typeof(Thing) });
            stripGearMethod = AccessTools.Method(gearStripType, "Gear", new[] { typeof(Pawn) });

            stripWhyNotMethod = AccessTools.Method(gearStripType, "WhyNot", new[] { typeof(Pawn) });
            stripTakesMethod = AccessTools.Method(gearStripType, "Takes", new[] { typeof(Pawn), typeof(Thing), gearStripKindType });
            if (Enum.IsDefined(gearStripKindType, "Everything"))
                everythingKind = Enum.Parse(gearStripKindType, "Everything");

            if (stripOrderMethod == null || stripCancelMethod == null || stripOrderItemMethod == null
                || stripCancelItemMethod == null || stripTargetOfMethod == null || stripPawnOfMethod == null
                || stripGearMethod == null || stripWhyNotMethod == null || stripTakesMethod == null || everythingKind == null)
            {
                Log.Warning("[MPCompat_LfsInspectorTabs] Expected GearStrip methods missing; strip relay was not installed.");
                return;
            }

            gearStripActionId = Multiplayer.RegisterAction(
                typeof(Startup),
                nameof(GearStripAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(gearStripActionId))
            {
                Log.Error("[MPCompat_LfsInspectorTabs] Failed to register GearStripAction.");
                return;
            }

            var harmony = new Harmony(HarmonyId);

            harmony.Patch(
                stripOrderMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(Order_Prefix)) { priority = Priority.First });
            harmony.Patch(
                stripCancelMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(Cancel_Prefix)) { priority = Priority.First });
            harmony.Patch(
                stripOrderItemMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(OrderItem_Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(Startup), nameof(HostItemChanged_Postfix)));
            harmony.Patch(
                stripCancelItemMethod,
                prefix: new HarmonyMethod(typeof(Startup), nameof(CancelItem_Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(Startup), nameof(HostItemChanged_Postfix)));

            PolicyBridge.Init();
            if (PolicyBridge.HasBridge && AllFoodRestrictionsGetter != null && VisibleFoodPoliciesMethod != null)
            {
                MethodInfo openFoodMenu = healthTabType != null
                    ? AccessTools.Method(healthTabType, "OpenFoodMenu", new[] { typeof(Pawn), typeof(FoodPolicy) })
                    : null;
                if (openFoodMenu != null)
                {
                    harmony.Patch(
                        openFoodMenu,
                        prefix: new HarmonyMethod(typeof(Startup), nameof(OpenFoodMenu_Prefix)),
                        finalizer: new HarmonyMethod(typeof(Startup), nameof(OpenFoodMenu_Finalizer)),
                        transpiler: new HarmonyMethod(typeof(Startup), nameof(OpenFoodMenu_Transpiler)));
                }
            }

            Log.Message("[MPCompat_LfsInspectorTabs] Local HealthFolds, local menu methods, window rule, GearStrip relay, and food policy filter installed.");
        }

        private static void RegisterLocalFields(Type type, string[] fieldNames)
        {
            if (type == null || fieldNames == null)
                return;

            foreach (string fieldName in fieldNames)
            {
                string res = Multiplayer.RegisterLocalField(type, fieldName);
                if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warning($"[MPCompat_LfsInspectorTabs] Could not mark {type.Name}.{fieldName} local: {res}");
                }
            }
        }

        private static void RegisterLocalMethod(Type type, string methodName, Type[] parameterTypes)
        {
            if (type == null || string.IsNullOrEmpty(methodName))
                return;

            MethodInfo method = AccessTools.Method(type, methodName, parameterTypes);
            if (method == null)
            {
                Log.Warning($"[MPCompat_LfsInspectorTabs] Method not found for local registration: {type.FullName}.{methodName}");
                return;
            }

            string res = Multiplayer.RegisterLocalMethod(method);
            if (!string.IsNullOrEmpty(res) && res.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning($"[MPCompat_LfsInspectorTabs] Could not mark {type.Name}.{methodName} local: {res}");
            }
        }

        private static Faction ResolveCallerColony(int playerSlot)
        {
            MpPlayer caller = Multiplayer.Player(playerSlot);
            if (caller == null || caller.IsSpectator)
                throw new InvalidOperationException("A participating player is required to modify strip orders.");

            // ColonyTogether has already entered the acting player's faction.
            return Faction.OfPlayerSilentFail
                ?? throw new InvalidOperationException("No colony for the strip order.");
        }

        private static void SendStripItemsNow()
        {
            if (Current.Game == null || gearStripItemsType == null)
                return;

            GameComponent comp = Current.Game.GetComponent(gearStripItemsType);
            if (comp != null)
            {
                Multiplayer.SendNow(comp);
            }
        }

        private static void GearStripAction(int op, Thing target, int itemId, int kindInt)
        {
            Faction colony = ResolveCallerColony(Multiplayer.CurrentPlayer);
            if (target == null || target.Destroyed || target.MapHeld == null)
                throw new InvalidOperationException("Strip target is no longer on a map.");

            Faction mapOwner = target.MapHeld.ParentFaction;
            if (mapOwner != null && mapOwner.IsPlayer && mapOwner != colony)
                throw new InvalidOperationException("Cannot change strip orders on another colony's map.");

            bool previous = executingHostAction;
            executingHostAction = true;
            try
            {
                using (Multiplayer.ColonyScope(colony))
                {
                    var pawn = stripPawnOfMethod.Invoke(null, new object[] { target }) as Pawn;
                    if (pawn == null || !ReferenceEquals(target, stripTargetOfMethod.Invoke(null, new object[] { pawn })))
                        throw new InvalidOperationException("Strip target has changed.");

                    // A carried target still has MapHeld. Only new orders need a spawned target.
                    if (op == OpOrder || op == OpOrderItem)
                    {
                        if (!target.Spawned || target.Map == null)
                            throw new InvalidOperationException("Strip target is no longer spawned.");
                        if (stripWhyNotMethod.Invoke(null, new object[] { pawn }) is string refusal)
                            throw new InvalidOperationException(refusal);
                    }

                    if (op == OpOrder || op == OpCancel)
                    {
                        if (!Enum.IsDefined(gearStripKindType, kindInt))
                            throw new InvalidOperationException("Invalid strip kind.");

                        object kind = Enum.ToObject(gearStripKindType, kindInt);
                        if (op == OpOrder)
                        {
                            var currentGear = stripGearMethod.Invoke(null, new object[] { pawn }) as IEnumerable<Thing>;
                            if (kind.ToString() == "Items" || currentGear == null || !currentGear.Any(t =>
                                t != null && !t.Destroyed && (bool)stripTakesMethod.Invoke(null, new[] { pawn, t, kind })))
                                throw new InvalidOperationException("No eligible gear remains for this order.");
                        }
                        MethodInfo method = op == OpOrder ? stripOrderMethod : stripCancelMethod;
                        method.Invoke(null, new[] { target, kind });
                        return;
                    }

                    if (op == OpOrderItem || op == OpCancelItem)
                    {
                        var gear = stripGearMethod.Invoke(null, new object[] { pawn }) as IEnumerable<Thing>;
                        Thing item = gear?.FirstOrDefault(t => t != null && t.thingIDNumber == itemId);
                        if (item == null || item.Destroyed)
                            throw new InvalidOperationException("Target gear item could not be found.");
                        if (op == OpOrderItem && !(bool)stripTakesMethod.Invoke(null, new[] { pawn, item, everythingKind }))
                            throw new InvalidOperationException("This item can no longer be stripped.");

                        MethodInfo method = op == OpOrderItem ? stripOrderItemMethod : stripCancelItemMethod;
                        method.Invoke(null, new object[] { pawn, item });
                        SendStripItemsNow();
                        return;
                    }

                    throw new InvalidOperationException("Unknown GearStrip operation.");
                }
            }
            finally
            {
                executingHostAction = previous;
            }
        }

        private static void SendRequest(int op, Thing target, int itemId, int kindInt)
        {
            Multiplayer.RequestAction(
                gearStripActionId,
                1,
                new object[] { op, target, itemId, kindInt },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        Log.Warning("[MPCompat_LfsInspectorTabs] GearStrip action refused: " + reason);
                    }
                });
        }

        private static bool Order_Prefix(Thing target, object kind)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            if (target != null && target.Spawned)
            {
                SendRequest(OpOrder, target, -1, Convert.ToInt32(kind));
            }
            return false;
        }

        private static bool Cancel_Prefix(Thing target, object kind)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            if (target != null && target.MapHeld != null)
            {
                SendRequest(OpCancel, target, -1, Convert.ToInt32(kind));
            }
            return false;
        }

        private static bool OrderItem_Prefix(Pawn pawn, Thing item)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            if (pawn != null && item != null)
            {
                var target = stripTargetOfMethod.Invoke(null, new object[] { pawn }) as Thing;
                if (target != null && target.Spawned)
                {
                    SendRequest(OpOrderItem, target, item.thingIDNumber, 0);
                }
            }
            return false;
        }

        private static bool CancelItem_Prefix(Pawn pawn, Thing item)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || executingHostAction)
                return true;

            if (pawn != null && item != null)
            {
                var target = stripTargetOfMethod.Invoke(null, new object[] { pawn }) as Thing;
                if (target != null && target.MapHeld != null)
                {
                    SendRequest(OpCancelItem, target, item.thingIDNumber, 0);
                }
            }
            return false;
        }

        private static void HostItemChanged_Postfix()
        {
            if (Multiplayer.InSession && Multiplayer.IsHost && !executingHostAction)
            {
                SendStripItemsNow();
            }
        }

        private static void OpenFoodMenu_Prefix(Pawn pawn, FoodPolicy current, out (Pawn, FoodPolicy) __state)
        {
            __state = (activeFoodMenuPawn, activeFoodMenuCurrent);
            activeFoodMenuPawn = pawn;
            activeFoodMenuCurrent = current;
        }

        private static void OpenFoodMenu_Finalizer((Pawn, FoodPolicy) __state)
        {
            activeFoodMenuPawn = __state.Item1;
            activeFoodMenuCurrent = __state.Item2;
        }

        public static List<FoodPolicy> VisibleFoodPolicies(FoodRestrictionDatabase db)
        {
            if (db == null)
                return new List<FoodPolicy>();

            List<FoodPolicy> all = db.AllFoodRestrictions;
            return PolicyBridge.IsFilteringActive
                ? PolicyBridge.FilterPolicies(all, "food", activeFoodMenuPawn, activeFoodMenuCurrent)
                : all;
        }

        private static IEnumerable<CodeInstruction> OpenFoodMenu_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt)
                    && MPCompat.Shared.LfsPolicyLists.IsFoodSource(ins.operand, AllFoodRestrictionsGetter))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = VisibleFoodPoliciesMethod;
                    replaced++;
                }
                yield return ins;
            }

            if (replaced == 0)
            {
                Log.Warning("[MPCompat_LfsInspectorTabs] No AllFoodRestrictions calls found in HealthTab.OpenFoodMenu.");
            }
        }
    }
}
