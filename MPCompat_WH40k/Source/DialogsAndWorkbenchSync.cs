using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MPCompat_WH40k
{
    internal static class DialogsAndWorkbenchSync
    {
        private const int MaxBills = 15;

        private const int FlagPrimary = 1;
        private const int FlagSecondary = 2;
        private const int FlagHasAcc1 = 4;
        private const int FlagHasAcc2 = 8;
        private const int FlagAccChanged = 16;
        private const int FlagIsBody = 32;
        private const int FlagClearAll = 64;

        private static string addBillsActionId;
        private static string applyPaintActionId;
        private static string requisitionActionId;
        private static volatile bool requisitionReady;

        private static FieldInfo billBuildingField;
        private static FieldInfo billSelectedItemsField;
        private static MethodInfo billCanAddMoreMethod;

        private static Type colorDialogType;
        private static FieldInfo paintPawnField;
        private static FieldInfo paintColorChangerField;
        private static FieldInfo paintTrackedItemsField;
        private static FieldInfo paintItemPaintsField;
        private static FieldInfo paintAppliedField;
        private static MethodInfo paintCommitLiveEditMethod;
        private static MethodInfo paintCanEditItemMethod;
        private static MethodInfo paintIsBodyMethod;
        private static MethodInfo paintNeedsDyeMethod;

        private static Type equipPaintType;
        private static Type bodyPaintType;
        private static MethodInfo tryMakeDyeJobMethod;
        private static MethodInfo canUseStationMethod;
        private static MethodInfo canOrderPaintMethod;
        private static MethodInfo tryMakePaintJobMethod;

        private static Type reqUtilityType;
        private static MethodInfo reqRequestMethod;
        private static FieldInfo reqEntriesField;

        [ThreadStatic]
        private static bool runningHostRequisition;

        public static string Install(Harmony harmony)
        {
            bool billsOk = InstallBillConfiguratorSync(harmony);
            bool paintOk = InstallPaintCustomizerSync(harmony);
            bool reqOk = InstallRequisitionSync(harmony);
            return $"bills={billsOk}, paint={paintOk}, requisition={reqOk}, scopedRequisitionCooldowns={RequisitionCooldownSync.Installed}";
        }

        private static bool InstallBillConfiguratorSync(Harmony harmony)
        {
            Type billDialogType = AccessTools.TypeByName("MIM40kFactions.Dialog_BillConfigurator");
            if (billDialogType == null)
                return false;

            billBuildingField = AccessTools.Field(billDialogType, "building");
            billSelectedItemsField = AccessTools.Field(billDialogType, "selectedItems");
            billCanAddMoreMethod = AccessTools.Method(billDialogType, "CanAddMoreBills", Type.EmptyTypes);
            MethodInfo confirmMethod = AccessTools.Method(billDialogType, "ConfirmSelection", Type.EmptyTypes);

            if (billBuildingField == null || billSelectedItemsField == null || billCanAddMoreMethod == null || confirmMethod == null)
                return false;

            addBillsActionId = Multiplayer.RegisterAction(
                typeof(DialogsAndWorkbenchSync),
                nameof(Wh40kAddBillsAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrEmpty(addBillsActionId))
                return false;

            harmony.Patch(confirmMethod,
                prefix: new HarmonyMethod(typeof(DialogsAndWorkbenchSync), nameof(BillConfirm_Prefix)));
            return true;
        }

        private static bool BillConfirm_Prefix(Window __instance)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            if (!(bool)billCanAddMoreMethod.Invoke(__instance, null))
                return true;

            var building = billBuildingField.GetValue(__instance) as Building;
            var selected = billSelectedItemsField.GetValue(__instance) as List<ThingDef>;
            if (building == null || selected == null || selected.Count == 0)
                return true;

            Multiplayer.RequestAction(
                addBillsActionId,
                1,
                new object[] { building, selected.ToList() },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Add bills rejected: " + reason);
                });

            __instance.Close(true);
            return false;
        }

        private static bool Wh40kAddBillsAction(Building building, List<ThingDef> selectedItems)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || building == null || selectedItems == null || selectedItems.Count == 0)
                return false;

            if (Multiplayer.ControlRefusal(player, building).Length > 0)
                return false;

            if (!(building is Building_WorkTable bench) || !bench.Spawned
                || bench.BillStack == null || selectedItems.Count > MaxBills - bench.BillStack.Count)
                return false;

            using (Multiplayer.ColonyScope(building.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                List<RecipeDef> recipes = building.def?.AllRecipes;
                if (recipes == null)
                    return false;

                bool addedAny = false;
                for (int i = 0; i < selectedItems.Count && bench.BillStack.Count < MaxBills; i++)
                {
                    ThingDef product = selectedItems[i];
                    if (product == null)
                        continue;

                    RecipeDef recipe = recipes.FirstOrDefault(r => r?.products?.Any(p => p?.thingDef == product) == true
                        && r.AvailableNow && r.AvailableOnNow(bench));
                    if (recipe == null)
                        continue;

                    var bill = (Bill_Production)BillUtility.MakeNewBill(recipe);
                    bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
                    bill.repeatCount = 1;
                    bench.BillStack.AddBill(bill);
                    addedAny = true;
                }

                return addedAny;
            }
        }

        private static bool InstallPaintCustomizerSync(Harmony harmony)
        {
            colorDialogType = AccessTools.TypeByName("MIM40kFactions.Dialog_ApparelColorCustomizer");
            Type compCustomizerType = AccessTools.TypeByName("MIM40kFactions.CompApparelColorCustomizer");
            equipPaintType = AccessTools.TypeByName("MIM40kFactions.CompEquipmentPaint");
            bodyPaintType = AccessTools.TypeByName("MIM40kFactions.Marking.CompPawnBodyPaint");
            Type dyeUtilType = AccessTools.TypeByName("MIM40kFactions.ApparelDyeingUtility");

            Type bodyUtilType = AccessTools.TypeByName("MIM40kFactions.Marking.PawnBodyPaintUtility");
            if (colorDialogType == null || equipPaintType == null || bodyPaintType == null
                || dyeUtilType == null || bodyUtilType == null)
                return false;

            paintPawnField = AccessTools.Field(colorDialogType, "pawn");
            paintColorChangerField = AccessTools.Field(colorDialogType, "colorChanger");
            paintTrackedItemsField = AccessTools.Field(colorDialogType, "trackedItems");
            paintItemPaintsField = AccessTools.Field(colorDialogType, "itemPaints");
            paintAppliedField = AccessTools.Field(colorDialogType, "applied");
            paintCommitLiveEditMethod = AccessTools.Method(colorDialogType, "CommitLiveEdit", Type.EmptyTypes);
            paintCanEditItemMethod = AccessTools.Method(colorDialogType, "CanEditItem");
            paintIsBodyMethod = AccessTools.Method(colorDialogType, "IsBody");
            paintNeedsDyeMethod = AccessTools.Method(colorDialogType, "NeedsDye");
            MethodInfo applyPaintsMethod = AccessTools.Method(colorDialogType, "ApplyPaints", Type.EmptyTypes);

            canUseStationMethod = AccessTools.Method(dyeUtilType, "CanUseStation", new[] { typeof(Pawn), typeof(Thing) });
            tryMakeDyeJobMethod = AccessTools.Method(dyeUtilType, "TryMakeDyeJob",
                new[] { typeof(Pawn), typeof(Thing), typeof(int).MakeByRefType() });
            canOrderPaintMethod = AccessTools.Method(bodyUtilType, "CanOrderPaint", new[] { typeof(Pawn), typeof(Pawn) });
            tryMakePaintJobMethod = AccessTools.Method(bodyUtilType, "TryMakePaintJob",
                new[] { typeof(Pawn), typeof(Pawn), typeof(string).MakeByRefType() });

            if (paintPawnField == null || paintColorChangerField == null || paintTrackedItemsField == null || paintItemPaintsField == null
                || canUseStationMethod == null || tryMakeDyeJobMethod == null || canOrderPaintMethod == null || tryMakePaintJobMethod == null
                || paintAppliedField == null || paintCanEditItemMethod == null || paintIsBodyMethod == null
                || paintNeedsDyeMethod == null || applyPaintsMethod == null)
            {
                return false;
            }

            applyPaintActionId = Multiplayer.RegisterAction(
                typeof(DialogsAndWorkbenchSync),
                nameof(Wh40kApplyPaintAction),
                version: 1,
                policy: ActionPolicy.None); // ForBody opens without a dye station.
            if (string.IsNullOrEmpty(applyPaintActionId))
                return false;

            harmony.Patch(applyPaintsMethod,
                prefix: new HarmonyMethod(typeof(DialogsAndWorkbenchSync), nameof(ApplyPaints_Prefix)));

            MethodInfo floatMenuOptions = compCustomizerType != null
                ? AccessTools.Method(compCustomizerType, "CompFloatMenuOptions", new[] { typeof(Pawn) })
                : null;
            if (floatMenuOptions != null)
            {
                harmony.Patch(floatMenuOptions,
                    postfix: new HarmonyMethod(typeof(DialogsAndWorkbenchSync), nameof(PaintCustomizerMenu_Postfix)));
            }

            return true;
        }

        private static void PaintCustomizerMenu_Postfix(ThingComp __instance, Pawn pawn, ref IEnumerable<FloatMenuOption> __result)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance?.parent == null || pawn == null || __result == null)
                return;

            string customizeLabel = "EMWH_ApparelColorCustomizer_CustomizePaint".Translate();
            var list = new List<FloatMenuOption>();
            foreach (FloatMenuOption opt in __result)
            {
                if (opt != null && !opt.Disabled && opt.Label == customizeLabel)
                {
                    Thing changer = __instance.parent;
                    opt.action = () =>
                    {
                        var dialog = (Window)Activator.CreateInstance(colorDialogType, pawn, changer);
                        Find.WindowStack.Add(dialog);
                    };
                }
                list.Add(opt);
            }

            __result = list;
        }

        private static bool ApplyPaints_Prefix(Window __instance)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null)
                return true;

            paintCommitLiveEditMethod?.Invoke(__instance, null);

            var pawn = paintPawnField.GetValue(__instance) as Pawn;
            var changer = paintColorChangerField?.GetValue(__instance) as Thing;
            var tracked = paintTrackedItemsField.GetValue(__instance) as IList;
            var itemPaints = paintItemPaintsField.GetValue(__instance) as IDictionary;
            if (pawn == null || tracked == null || itemPaints == null)
                return true;

            var items = new List<Thing>();
            var p1 = new List<int>();
            var p2 = new List<int>();
            var a1 = new List<int>();
            var a2 = new List<int>();
            var flags = new List<int>();

            for (int i = 0; i < tracked.Count; i++)
            {
                if (!(tracked[i] is ThingWithComps item))
                    continue;
                if (!(bool)paintCanEditItemMethod.Invoke(__instance, new object[] { item }))
                    continue;

                object paint = itemPaints[item];
                if (paint == null)
                    continue;

                object[] dyeArgs = new object[] { item, false, false, false };
                bool needsDye = (bool)paintNeedsDyeMethod.Invoke(__instance, dyeArgs);
                bool primaryChanged = (bool)dyeArgs[1];
                bool secondaryChanged = (bool)dyeArgs[2];
                bool accessoryChanged = (bool)dyeArgs[3];
                bool isBody = (bool)paintIsBodyMethod.Invoke(null, new object[] { item });

                int mask = isBody ? FlagIsBody : 0;
                if (!needsDye)
                {
                    mask |= FlagClearAll;
                }
                else
                {
                    if (primaryChanged) mask |= FlagPrimary;
                    if (secondaryChanged) mask |= FlagSecondary;
                    if (accessoryChanged) mask |= FlagAccChanged;
                }

                Type pt = paint.GetType();
                var primary = (Color)(pt.GetField("Primary")?.GetValue(paint) ?? Color.white);
                var secondary = (Color)(pt.GetField("Secondary")?.GetValue(paint) ?? Color.white);
                var acc1 = pt.GetField("AccessoryPrimary")?.GetValue(paint) as Color?;
                var acc2 = pt.GetField("AccessorySecondary")?.GetValue(paint) as Color?;
                if (acc1.HasValue) mask |= FlagHasAcc1;
                if (acc2.HasValue) mask |= FlagHasAcc2;

                items.Add(item);
                p1.Add(PackColor(primary));
                p2.Add(PackColor(secondary));
                a1.Add(acc1.HasValue ? PackColor(acc1.Value) : 0);
                a2.Add(acc2.HasValue ? PackColor(acc2.Value) : 0);
                flags.Add(mask);
            }

            if (items.Count > 0)
            {
                Multiplayer.RequestAction(
                    applyPaintActionId,
                    1,
                    new object[] { pawn, changer, items, p1, p2, a1, a2, flags },
                    (status, _, reason) =>
                    {
                        if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                            Log.Warning("[MPCompat_WH40k] Paint apply rejected: " + reason);
                    });
            }

            paintAppliedField.SetValue(__instance, true);
            return false;
        }

        private static bool Wh40kApplyPaintAction(
            Pawn pawn,
            Thing colorChanger,
            List<Thing> items,
            List<int> primaryRgba,
            List<int> secondaryRgba,
            List<int> acc1Rgba,
            List<int> acc2Rgba,
            List<int> flags)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player) || pawn == null || !pawn.Spawned || items == null || items.Count == 0
                || primaryRgba == null || secondaryRgba == null || acc1Rgba == null || acc2Rgba == null || flags == null)
                return false;

            if (Multiplayer.ControlRefusal(player, pawn).Length > 0)
                return false;

            int count = items.Count;
            if (primaryRgba.Count != count || secondaryRgba.Count != count || acc1Rgba.Count != count || acc2Rgba.Count != count || flags.Count != count)
                return false;

            using (Multiplayer.ColonyScope(pawn.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                bool anyNeedsDye = false;
                var bodies = new List<Pawn>();
                for (int i = 0; i < count; i++)
                {
                    if (!(items[i] is ThingWithComps item) || item.Destroyed)
                        continue;

                    int mask = flags[i];
                    bool isBody = (mask & FlagIsBody) != 0;
                    bool clearAll = (mask & FlagClearAll) != 0;
                    bool pChanged = (mask & FlagPrimary) != 0;
                    bool sChanged = (mask & FlagSecondary) != 0;
                    bool aChanged = (mask & FlagAccChanged) != 0;

                    Color? c1 = pChanged ? (Color?)UnpackColor(primaryRgba[i]) : null;
                    Color? c2 = sChanged ? (Color?)UnpackColor(secondaryRgba[i]) : null;
                    Color? ac1 = (mask & FlagHasAcc1) != 0 ? (Color?)UnpackColor(acc1Rgba[i]) : null;
                    Color? ac2 = (mask & FlagHasAcc2) != 0 ? (Color?)UnpackColor(acc2Rgba[i]) : null;

                    if (isBody)
                    {
                        if (!(item is Pawn body) || body == pawn || body.Faction != pawn.Faction
                            || !Multiplayer.CanControl(player, body)
                            || !((AcceptanceReport)canOrderPaintMethod.Invoke(null, new object[] { pawn, body })).Accepted)
                            continue;

                        if (ApplyBodyPaint(body, clearAll, c1, c2))
                            bodies.Add(body);
                    }
                    else if (BelongsToPawn(item, pawn))
                    {
                        anyNeedsDye |= ApplyEquipmentPaint(item, clearAll, c1, c2, aChanged, ac1, ac2);
                    }
                }

                pawn.mindState?.Notify_OutfitChanged();
                bool queue = false;
                if (anyNeedsDye && colorChanger != null
                    && ((AcceptanceReport)canUseStationMethod.Invoke(null, new object[] { pawn, colorChanger })).Accepted
                    && tryMakeDyeJobMethod.Invoke(null, new object[] { pawn, colorChanger, null }) is Job dyeJob)
                {
                    queue = pawn.jobs.TryTakeOrderedJob(dyeJob, JobTag.Misc);
                }

                foreach (Pawn body in bodies)
                {
                    object[] args = { pawn, body, null };
                    if (tryMakePaintJobMethod.Invoke(null, args) is Job paintJob)
                        queue |= pawn.jobs.TryTakeOrderedJob(paintJob, JobTag.Misc, queue);
                    else
                        Messages.Message("EMWH_ApparelColorCustomizer_BodyPaintWaits".Translate(
                            body.Named("TARGET"), (args[2] as string ?? "").TrimEnd('.').Named("REASON")),
                            body, MessageTypeDefOf.CautionInput, historical: false);
                }
            }

            return true;
        }

        private static bool BelongsToPawn(ThingWithComps item, Pawn pawn)
        {
            if (item is Apparel apparel && apparel.Wearer == pawn)
                return true;

            return pawn.equipment?.AllEquipmentListForReading != null
                && pawn.equipment.AllEquipmentListForReading.Contains(item);
        }

        private static bool ApplyBodyPaint(ThingWithComps item, bool clearAll, Color? c1, Color? c2)
        {
            ThingComp comp = item.AllComps?.FirstOrDefault(c => c != null && bodyPaintType.IsInstanceOfType(c));
            if (comp == null)
                return false;

            MethodInfo setDesired = AccessTools.Method(bodyPaintType, "SetDesiredColors", new[] { typeof(Color?), typeof(Color?) });
            if (setDesired == null)
                return false;

            if (clearAll)
            {
                setDesired.Invoke(comp, new object[] { null, null });
                return false;
            }

            setDesired.Invoke(comp, new object[] { c1, c2 });
            return c1.HasValue || c2.HasValue;
        }

        private static bool ApplyEquipmentPaint(ThingWithComps item, bool clearAll, Color? c1, Color? c2, bool accChanged, Color? ac1, Color? ac2)
        {
            CompColorable colorable = item.GetComp<CompColorable>();
            ThingComp eqPaint = item.AllComps?.FirstOrDefault(c => c != null && equipPaintType.IsInstanceOfType(c));
            if (eqPaint == null)
                return false;

            PropertyInfo desiredTwoProp = AccessTools.Property(equipPaintType, "DesiredColorTwo");
            MethodInfo clearAcc = AccessTools.Method(equipPaintType, "ClearDesiredAccessoryColors", Type.EmptyTypes);
            MethodInfo setAcc = AccessTools.Method(equipPaintType, "SetDesiredAccessoryColors", new[] { typeof(Color?), typeof(Color?) });

            if (clearAll)
            {
                if (colorable != null) colorable.DesiredColor = null;
                desiredTwoProp?.SetValue(eqPaint, null);
                clearAcc?.Invoke(eqPaint, null);
                return false;
            }

            if (colorable != null) colorable.DesiredColor = c1;
            desiredTwoProp?.SetValue(eqPaint, c2);
            if (accChanged)
                setAcc?.Invoke(eqPaint, new object[] { ac1, ac2 });
            else
                clearAcc?.Invoke(eqPaint, null);

            return c1.HasValue || c2.HasValue || accChanged;
        }

        private static bool InstallRequisitionSync(Harmony harmony)
        {
            reqUtilityType = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionUtility");
            Type catalogType = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionCatalogDef");
            Type entryType = AccessTools.TypeByName("MIM40kFactions.Logistics.RequisitionEntry");
            if (reqUtilityType == null || catalogType == null || entryType == null)
                return false;

            reqEntriesField = AccessTools.Field(catalogType, "entries");
            reqRequestMethod = AccessTools.Method(reqUtilityType, "Request", new[] { typeof(Pawn), catalogType, entryType });
            if (reqEntriesField == null || reqRequestMethod == null)
                return false;

            // Block local guest execution even if CT rejects the registration.
            harmony.Patch(reqRequestMethod,
                prefix: new HarmonyMethod(typeof(DialogsAndWorkbenchSync), nameof(RequisitionRequest_Prefix)));
            requisitionActionId = Multiplayer.RegisterAction(
                typeof(DialogsAndWorkbenchSync),
                nameof(Wh40kRequisitionAction),
                version: 1,
                policy: ActionPolicy.CancelNullArguments);
            if (string.IsNullOrWhiteSpace(requisitionActionId) || Startup.IsRefused(requisitionActionId))
                return false;

            RequisitionCooldownSync.Install();
            requisitionReady = true;
            return true;
        }

        private static bool RequisitionRequest_Prefix(Pawn pawn, Def catalog, object entry)
        {
            if (!Multiplayer.InSession)
                return true;
            if (!requisitionReady || pawn == null || catalog == null || entry == null ||
                !reqEntriesField.DeclaringType.IsInstanceOfType(catalog) || !RequisitionCooldownSync.CanRequest(pawn))
                return false;
            if (runningHostRequisition)
                return Multiplayer.IsHost;
            if (Multiplayer.IsHost)
                return !Startup.IsSpectator(Multiplayer.LocalPlayer) && Multiplayer.CanControl(Multiplayer.LocalPlayer, pawn);
            // Guests never execute the native drop/currency/cooldown path locally,
            // including malformed or stale UI selections.
            if (!(reqEntriesField.GetValue(catalog) is IList entries))
                return false;

            int index = entries.IndexOf(entry);
            if (index < 0)
                return false;

            Multiplayer.RequestAction(
                requisitionActionId,
                1,
                new object[] { pawn, catalog, index },
                (status, _, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                        Log.Warning("[MPCompat_WH40k] Requisition rejected: " + reason);
                });
            return false;
        }

        private static bool Wh40kRequisitionAction(Pawn pawn, Def catalogDef, int entryIndex)
        {
            if (!requisitionReady || !Multiplayer.InSession || !Multiplayer.IsHost) return false;
            int player = Multiplayer.CurrentPlayer;
            if (Multiplayer.Player(player) == null || Startup.IsSpectator(player) || pawn == null || catalogDef == null || entryIndex < 0
                || !reqEntriesField.DeclaringType.IsInstanceOfType(catalogDef) || !RequisitionCooldownSync.CanRequest(pawn))
                return false;

            if (Multiplayer.ControlRefusal(player, pawn).Length > 0)
                return false;

            if (!(reqEntriesField.GetValue(catalogDef) is IList entries) || entryIndex >= entries.Count)
                return false;

            object entry = entries[entryIndex];
            if (entry == null)
                return false;

            using (Multiplayer.ColonyScope(pawn.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                runningHostRequisition = true;
                try
                {
                    reqRequestMethod.Invoke(null, new[] { pawn, catalogDef, entry });
                }
                finally
                {
                    runningHostRequisition = false;
                }
            }

            return true;
        }

        private static int PackColor(Color color)
        {
            Color32 c = color;
            return (c.r << 24) | (c.g << 16) | (c.b << 8) | c.a;
        }

        private static Color UnpackColor(int rgba)
        {
            byte r = (byte)((rgba >> 24) & 0xFF);
            byte g = (byte)((rgba >> 16) & 0xFF);
            byte b = (byte)((rgba >> 8) & 0xFF);
            byte a = (byte)(rgba & 0xFF);
            return new Color32(r, g, b, a);
        }
    }
}
