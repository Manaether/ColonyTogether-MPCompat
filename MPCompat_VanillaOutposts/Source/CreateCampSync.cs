using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_VanillaOutposts
{
    internal static class CreateCampSync
    {
        private readonly struct DisplayState
        {
            public readonly Window Dialog;
            public readonly WorldObjectDef OutpostDef;

            public DisplayState(Window dialog, WorldObjectDef outpostDef)
            {
                Dialog = dialog;
                OutpostDef = outpostDef;
            }
        }

        [ThreadStatic]
        private static Window activeCreateDialog;

        [ThreadStatic]
        private static WorldObjectDef activeOutpostDef;

        private static readonly ConditionalWeakTable<Command_Action, Caravan> createGizmoCaravans =
            new ConditionalWeakTable<Command_Action, Caravan>();

        // The native dialog caches validity when opened, not when Create is clicked.
        private sealed class Proposal
        {
            internal readonly PlanetTile Tile;
            internal readonly string Members;

            internal Proposal(Caravan caravan)
            {
                Tile = caravan.Tile;
                Members = MemberIds(caravan);
            }
        }

        private static readonly ConditionalWeakTable<Window, Proposal> proposals = new();
        private static string MemberIds(Caravan caravan) =>
            string.Join(",", caravan.PawnsListForReading.Select(p => p.thingIDNumber).OrderBy(id => id));

        private static string createOutpostActionId;
        private static Type outpostType;
        private static Type outpostExtensionType;
        private static ConstructorInfo dialogCreateCampCtor;
        private static FieldInfo dialogCreatorField;
        private static FieldInfo dialogValidityField;
        private static FieldInfo outpostsListField;
        private static FieldInfo outpostNameField;
        private static MethodInfo addPawnMethod;
        private static MethodInfo humanColonistsMethod;
        private static MethodInfo canSpawnOnWithExtMethod;
        private static Func<object, string> pairFirstGetter;
        private static string createLabel;

        public static string Install(Harmony harmony, Type resolvedOutpostType)
        {
            outpostType = resolvedOutpostType;

            Type dialogType = AccessTools.TypeByName("Outposts.Dialog_CreateCamp");
            Type harmonyPatchesType = AccessTools.TypeByName("Outposts.HarmonyPatches");
            Type outpostsModType = AccessTools.TypeByName("Outposts.OutpostsMod");
            Type utilsType = AccessTools.TypeByName("Outposts.Utils");
            outpostExtensionType = AccessTools.TypeByName("Outposts.OutpostExtension");

            if (dialogType == null || harmonyPatchesType == null || outpostsModType == null
                || utilsType == null || outpostExtensionType == null)
            {
                Log.Warning("[MPCompat_VanillaOutposts] CreateCampSync skipped: Outposts types not found.");
                return "createCampSync=skipped";
            }

            dialogCreateCampCtor = AccessTools.Constructor(dialogType, new[] { typeof(Caravan) });
            dialogCreatorField = AccessTools.Field(dialogType, "creator");
            dialogValidityField = AccessTools.Field(dialogType, "validity");
            MethodInfo doOutpostDisplayMethod = AccessTools.DeclaredMethod(
                dialogType,
                "DoOutpostDisplay",
                new[] { typeof(Rect).MakeByRefType(), typeof(WorldObjectDef) });
            MethodInfo addCaravanGizmosMethod = AccessTools.Method(
                harmonyPatchesType,
                "AddCaravanGizmos",
                new[] { typeof(IEnumerable<Gizmo>), typeof(Caravan) });
            outpostsListField = AccessTools.Field(outpostsModType, "Outposts");
            outpostNameField = AccessTools.Field(outpostType, "Name");
            addPawnMethod = AccessTools.Method(outpostType, "AddPawn", new[] { typeof(Pawn) });
            humanColonistsMethod = AccessTools.Method(utilsType, "HumanColonists", new[] { typeof(Caravan) });
            canSpawnOnWithExtMethod = AccessTools.Method(
                utilsType,
                "CanSpawnOnWithExt",
                new[] { outpostExtensionType, typeof(PlanetTile), typeof(IEnumerable<Pawn>) });
            MethodInfo processInputMethod = AccessTools.Method(
                typeof(Command_Action),
                nameof(Command_Action.ProcessInput),
                new[] { typeof(Event) });
            MethodInfo buttonTextMethod = AccessTools.Method(
                typeof(Widgets),
                nameof(Widgets.ButtonText),
                new[] { typeof(Rect), typeof(string), typeof(bool), typeof(bool), typeof(bool), typeof(TextAnchor?) });

            if (dialogCreateCampCtor == null || dialogCreatorField == null || dialogValidityField == null
                || doOutpostDisplayMethod == null || addCaravanGizmosMethod == null || outpostsListField == null
                || outpostNameField == null || addPawnMethod == null || humanColonistsMethod == null
                || canSpawnOnWithExtMethod == null || processInputMethod == null || buttonTextMethod == null)
            {
                Log.Warning("[MPCompat_VanillaOutposts] CreateCampSync skipped: expected members not found.");
                return "createCampSync=skipped";
            }

            Type pairType = typeof(Pair<string, string>);
            PropertyInfo firstProp = AccessTools.Property(pairType, "First");
            if (firstProp != null && firstProp.GetGetMethod() != null)
            {
                pairFirstGetter = obj => (string)firstProp.GetValue(obj, null);
            }
            else
            {
                FieldInfo firstField = AccessTools.Field(pairType, "first") ?? AccessTools.Field(pairType, "First");
                if (firstField != null)
                    pairFirstGetter = obj => (string)firstField.GetValue(obj);
            }

            if (pairFirstGetter == null)
            {
                Log.Warning("[MPCompat_VanillaOutposts] CreateCampSync skipped: Pair<string,string>.First accessor not found.");
                return "createCampSync=skipped";
            }

            if (Multiplayer.Supports(nameof(Multiplayer.RegisterWindowRule)))
            {
                Multiplayer.RegisterWindowRule(dialogType, "local");
            }

            createOutpostActionId = Multiplayer.RegisterAction(
                typeof(CreateCampSync),
                nameof(CreateOutpostAction),
                version: 3,
                policy: ActionPolicy.CancelNullArguments);

            if (string.IsNullOrEmpty(createOutpostActionId))
            {
                Log.Error("[MPCompat_VanillaOutposts] Failed to register CreateOutpostAction.");
                return "createCampSync=failed";
            }

            createLabel = Translator.Translate("Outposts.Commands.Create.Label").Resolve();

            harmony.Patch(dialogCreateCampCtor,
                postfix: new HarmonyMethod(typeof(CreateCampSync), nameof(DialogCreated_Postfix)));
            harmony.Patch(
                addCaravanGizmosMethod,
                postfix: new HarmonyMethod(typeof(CreateCampSync), nameof(AddCaravanGizmos_Postfix)));
            harmony.Patch(
                processInputMethod,
                prefix: new HarmonyMethod(typeof(CreateCampSync), nameof(CommandAction_ProcessInput_Prefix)) { priority = 900 });
            harmony.Patch(
                doOutpostDisplayMethod,
                prefix: new HarmonyMethod(typeof(CreateCampSync), nameof(DoOutpostDisplay_Prefix)),
                finalizer: new HarmonyMethod(typeof(CreateCampSync), nameof(DoOutpostDisplay_Finalizer)));
            harmony.Patch(
                buttonTextMethod,
                postfix: new HarmonyMethod(typeof(CreateCampSync), nameof(ButtonText_Postfix)));

            return "createCampSync=ok";
        }

        private static void DialogCreated_Postfix(Window __instance, Caravan __0)
        {
            if (Multiplayer.InSession && !Multiplayer.IsHost && __0 != null)
                proposals.Add(__instance, new Proposal(__0));
        }

        // AddCaravanGizmos is static. Its second argument is the caravan.
        private static void AddCaravanGizmos_Postfix(ref IEnumerable<Gizmo> __result, Caravan __1)
        {
            if (__result != null && __1 != null)
                __result = TagCreateGizmos(__result, __1);
        }

        private static IEnumerable<Gizmo> TagCreateGizmos(IEnumerable<Gizmo> gizmos, Caravan caravan)
        {
            foreach (Gizmo gizmo in gizmos)
            {
                if (gizmo is Command_Action cmd && !cmd.Disabled && cmd.action != null
                    && string.Equals(cmd.defaultLabel, createLabel, StringComparison.Ordinal))
                {
                    createGizmoCaravans.Remove(cmd);
                    createGizmoCaravans.Add(cmd, caravan);
                }

                yield return gizmo;
            }
        }

        private static bool CommandAction_ProcessInput_Prefix(Command_Action __instance)
        {
            if (!Multiplayer.InSession || Multiplayer.IsHost || __instance == null || __instance.Disabled)
                return true;

            if (!createGizmoCaravans.TryGetValue(__instance, out Caravan caravan))
                return true;

            if (caravan == null || caravan.Destroyed)
                return false;

            using (Multiplayer.LocalScope())
            {
                Window dialog = (Window)dialogCreateCampCtor.Invoke(new object[] { caravan });
                Find.WindowStack.Add(dialog);
            }

            return false;
        }

        private static void DoOutpostDisplay_Prefix(Window __instance, WorldObjectDef outpostDef, out DisplayState __state)
        {
            __state = new DisplayState(activeCreateDialog, activeOutpostDef);
            if (Multiplayer.InSession && !Multiplayer.IsHost)
            {
                activeCreateDialog = __instance;
                activeOutpostDef = outpostDef;
            }
        }

        private static void DoOutpostDisplay_Finalizer(DisplayState __state)
        {
            activeCreateDialog = __state.Dialog;
            activeOutpostDef = __state.OutpostDef;
        }

        private static void ButtonText_Postfix(ref bool __result)
        {
            if (!__result || activeCreateDialog == null)
                return;

            Window dialog = activeCreateDialog;
            WorldObjectDef outpostDef = activeOutpostDef;
            __result = false;

            if (outpostDef == null)
                return;

            string localReason = GetValidityReason(dialog, outpostDef);
            if (!GenText.NullOrEmpty(localReason))
            {
                using (Multiplayer.LocalScope())
                {
                    Messages.Message(localReason, MessageTypeDefOf.RejectInput, false);
                }
                return;
            }

            Caravan creator = dialogCreatorField.GetValue(dialog) as Caravan;
            if (creator == null || creator.Destroyed)
            {
                using (Multiplayer.LocalScope())
                {
                    dialog.Close(true);
                }
                return;
            }

            if (!proposals.TryGetValue(dialog, out var proposal) || creator.Tile != proposal.Tile
                || MemberIds(creator) != proposal.Members)
            {
                using (Multiplayer.LocalScope())
                {
                    Messages.Message("Caravan moved or changed. Reopen the outpost dialog.", MessageTypeDefOf.RejectInput, false);
                    dialog.Close(true);
                }
                return;
            }

            Multiplayer.RequestAction(
                createOutpostActionId,
                3,
                new object[] { creator.ID, outpostDef.defName, proposal.Tile, proposal.Members },
                (status, result, reason) =>
                {
                    string refusal = null;
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted)
                    {
                        refusal = string.IsNullOrEmpty(reason) ? "Could not create outpost." : reason;
                    }
                    else if (result is string s && s.StartsWith("refused|", StringComparison.Ordinal))
                    {
                        refusal = s.Substring("refused|".Length);
                    }

                    if (!string.IsNullOrEmpty(refusal))
                    {
                        using (Multiplayer.LocalScope())
                        {
                            Messages.Message(refusal, MessageTypeDefOf.RejectInput, false);
                        }
                    }
                });

            using (Multiplayer.LocalScope())
            {
                dialog.Close(true);
            }
        }

        private static string GetValidityReason(Window dialog, WorldObjectDef outpostDef)
        {
            IDictionary validity = dialogValidityField.GetValue(dialog) as IDictionary;
            if (validity == null || !validity.Contains(outpostDef))
                return null;

            object pair = validity[outpostDef];
            return pair == null ? null : pairFirstGetter(pair);
        }

        private static string CreateOutpostAction(int caravanId, string outpostDefName, PlanetTile tile, string members)
        {
            int player = Multiplayer.CurrentPlayer;
            if (Startup.IsSpectator(player))
                return "refused|Spectators cannot create outposts.";

            Caravan caravan = Find.WorldObjects.Caravans.FirstOrDefault(c => c != null && c.ID == caravanId);
            if (caravan == null || caravan.Destroyed || caravan.Faction == null || !caravan.Faction.IsPlayer)
                return "refused|Caravan not found.";

            if (caravan.Tile != tile || MemberIds(caravan) != members)
                return "refused|Caravan moved or changed. Reopen the outpost dialog.";

            List<Pawn> freeColonists = caravan.PawnsListForReading
                .Where(p => p != null && p.IsFreeColonist)
                .ToList();
            if (freeColonists.Count == 0)
                return "refused|Caravan has no free colonists.";

            foreach (Pawn pawn in freeColonists)
            {
                string refusal = Multiplayer.ControlRefusal(player, pawn);
                if (!string.IsNullOrEmpty(refusal))
                    return "refused|" + refusal;
            }

            WorldObjectDef outpostDef = DefDatabase<WorldObjectDef>.GetNamedSilentFail(outpostDefName);
            List<WorldObjectDef> knownOutposts = outpostsListField.GetValue(null) as List<WorldObjectDef>;
            if (outpostDef == null || knownOutposts == null || !knownOutposts.Contains(outpostDef))
                return "refused|Invalid outpost type.";

            using (Multiplayer.ColonyScope(caravan.Faction))
            using (Multiplayer.MessagesFor(player))
            {
                if (Find.WorldObjects.AnySettlementBaseAtOrAdjacent(caravan.Tile)
                    || Find.WorldObjects.AllWorldObjects.Any(wo =>
                        outpostType.IsInstanceOfType(wo)
                        && Find.WorldGrid.IsNeighborOrSame(caravan.Tile, wo.Tile)))
                {
                    return "refused|" + Translator.Translate("Outposts.TooClose").Resolve();
                }

                string spawnReason = CheckCanSpawn(outpostDef, caravan);
                if (!GenText.NullOrEmpty(spawnReason))
                    return "refused|" + spawnReason;

                WorldObject outpost = WorldObjectMaker.MakeWorldObject(outpostDef);
                List<string> existingNames = Find.WorldObjects.AllWorldObjects
                    .Where(o => outpostType.IsInstanceOfType(o))
                    .Select(o => outpostNameField.GetValue(o) as string)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .ToList();

                string generatedName = NameGenerator.GenerateName(
                    caravan.Faction.def.settlementNameMaker,
                    existingNames,
                    false,
                    null);
                outpostNameField.SetValue(outpost, generatedName);
                outpost.Tile = caravan.Tile;
                outpost.SetFaction(caravan.Faction);
                Find.WorldObjects.Add(outpost);

                foreach (Pawn pawn in caravan.PawnsListForReading.ListFullCopy())
                {
                    addPawnMethod.Invoke(outpost, new object[] { pawn });
                }

                return "ok";
            }
        }

        private static string CheckCanSpawn(WorldObjectDef outpostDef, Caravan caravan)
        {
            List<Pawn> colonists = humanColonistsMethod.Invoke(null, new object[] { caravan }) as List<Pawn>;
            if (colonists == null)
                return "Could not read caravan colonists.";

            DefModExtension ext = outpostDef.modExtensions?.FirstOrDefault(m => outpostExtensionType.IsInstanceOfType(m));
            if (ext != null)
            {
                // Upstream checks the first player caravan on the tile, but AddPawn
                // consumes this caravan's goods. Never borrow another party's eligibility.
                if (AccessTools.Field(outpostExtensionType, "CostToMake")?.GetValue(ext) is List<ThingDefCountClass> costs)
                {
                    foreach (var group in costs.GroupBy(cost => cost.thingDef))
                        if (!CaravanInventoryUtility.HasThings(caravan, group.Key, group.Sum(cost => cost.count)))
                            return "The selected caravan lacks the materials to build this outpost.";
                }

                string reason = canSpawnOnWithExtMethod.Invoke(null, new object[] { ext, caravan.Tile, colonists }) as string;
                if (reason != null)
                    return reason;
            }

            MethodInfo staticCanSpawn = outpostDef.worldObjectClass?.GetMethod(
                "CanSpawnOnWith",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(PlanetTile), typeof(List<Pawn>) },
                null);
            return staticCanSpawn?.Invoke(null, new object[] { caravan.Tile, colonists }) as string;
        }
    }
}
