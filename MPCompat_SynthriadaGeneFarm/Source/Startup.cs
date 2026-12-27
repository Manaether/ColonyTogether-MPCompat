using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

namespace MPCompat_SynthriadaGeneFarm
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const string Id = "mpcompat.synthriadagenefarm";
        private static Type farmType, selectionType;
        private static MethodInfo theft, strip, copy, mutate, rebuild, abort, busy, packs, occupants, storedGenes, connectedPods;
        private static FieldInfo selectionPack, selectionWhole, selectionGenes;
        private static MethodInfo rules, active;
        private static string action;
        private static volatile bool installed;
        [ThreadStatic] private static Thing currentFarm;

        static Startup()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11)
                return;
            if (!Bind())
            {
                if (farmType != null)
                    Log.Warning("[MPCompat_SynthriadaGeneFarm] Expected gene-farm or ownership binding changed; no hooks installed.");
                return;
            }

            var harmony = new Harmony(Id);
            try
            {
                var windows = new List<Type>();
                foreach (string name in new[] { "Window_DMSGeneOperation", "Window_DMSGeneRebuildSetup", "Window_DMSGeneVisualSelector" })
                {
                    Type window = AccessTools.TypeByName("DMSSR.Gene." + name);
                    if (window == null) throw new MissingMemberException(name);
                    windows.Add(window);
                    if (name != "Window_DMSGeneVisualSelector")
                    {
                        MethodInfo draw = AccessTools.DeclaredMethod(window, "DoWindowContents", new[] { typeof(Rect) });
                        if (draw == null || AccessTools.Field(window, "comp")?.FieldType != farmType)
                            throw new MissingMemberException(name, "comp/DoWindowContents");
                        harmony.Patch(draw, prefix: Hook(nameof(WindowScope)), finalizer: Hook(nameof(EndScope)));
                    }
                }
                foreach (var m in new[] { theft, strip, copy, mutate, rebuild })
                    harmony.Patch(m, prefix: Hook(nameof(StartPrefix)), finalizer: Hook(nameof(EndScope)));
                harmony.Patch(abort, prefix: Hook(nameof(AbortPrefix)));
                harmony.Patch(AccessTools.DeclaredMethod(farmType, "TryPayOperationCost"), prefix: Hook(nameof(FarmScope)), finalizer: Hook(nameof(EndScope)));
                harmony.Patch(AccessTools.DeclaredMethod(farmType, "CompTick"), prefix: Hook(nameof(TickScope)), finalizer: Hook(nameof(EndScope)));
                harmony.Patch(AccessTools.DeclaredMethod(AccessTools.TypeByName("DMSSR.Gene.GeneOperationCost"), "AvailableStacks"), postfix: Hook(nameof(StacksPostfix)));
                harmony.Patch(packs, postfix: Hook(nameof(PacksPostfix)));
                harmony.Patch(storedGenes, transpiler: Hook(nameof(StoredGenesTranspiler)));
                harmony.Patch(connectedPods, postfix: Hook(nameof(ConnectedPodsPostfix)));
                harmony.Patch(occupants, postfix: Hook(nameof(OccupantsPostfix)));
                foreach (string method in new[] { "IsSourcePackSelectionAvailable", "TryConsumePack" })
                    harmony.Patch(AccessTools.DeclaredMethod(farmType, method), prefix: Hook(nameof(PackOwnershipPrefix)));
                action = Multiplayer.RegisterAction(typeof(Startup), nameof(Operate), 1, ActionPolicy.CancelNullArguments);
                RequireRegistration(action, "Operate action");
                // These windows hold private delegates and selected data, and commit via the host action.
                foreach (Type window in windows)
                    RequireRegistration(Multiplayer.RegisterWindowRule(window, "local"), "Local rule for " + window.Name);
                RequireRegistration(Multiplayer.RegisterCompatibilityFor(typeof(Startup), "Cephalopod.DeadManSwitch.Synthriada"),
                    "Synthriada compatibility");

                Log.Message("[MPCompat_SynthriadaGeneFarm] Installed authenticated gene-farm operation relay and ownership guards.");
                installed = true;
            }
            catch (Exception ex)
            {
                action = null;
                try
                {
                    harmony.UnpatchAll(Id);
                }
                catch (Exception rollback)
                {
                    Log.Error("[MPCompat_SynthriadaGeneFarm] Hook cleanup failed: " + rollback.Message);
                }
                Log.Error("[MPCompat_SynthriadaGeneFarm] Hook installation failed: " + ex.Message);
            }
        }

        private static void RequireRegistration(string result, string registration)
        {
            if (string.IsNullOrWhiteSpace(result) || result.StartsWith("refused|", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(registration + " registration failed: " + (result ?? "no response"));
        }

        private static bool InActiveSession => installed && Multiplayer.InSession;

        internal static bool Bind()
        {
            farmType = AccessTools.TypeByName("DMSSR.Gene.Comp_DMSGeneFarmOperations");
            selectionType = AccessTools.TypeByName("DMSSR.Gene.DMSGeneSourceSelection");
            Type buildingType = AccessTools.TypeByName("DMSSR.Gene.Building_DMSGeneFarm");
            Type podType = AccessTools.TypeByName("DMSSR.Gene.Building_DMSGeneFittingPod");
            if (farmType == null || selectionType == null || buildingType == null || podType == null) return false;
            Type selectionList = typeof(List<>).MakeGenericType(selectionType);
            theft = AccessTools.DeclaredMethod(farmType, "TryStartGeneTheft", new[] { typeof(Pawn), typeof(List<GeneDef>) });
            strip = AccessTools.DeclaredMethod(farmType, "TryStartStrip", new[] { selectionList });
            copy = AccessTools.DeclaredMethod(farmType, "TryStartCopy", new[] { selectionList });
            mutate = AccessTools.DeclaredMethod(farmType, "TryStartMutate", new[] { selectionList, typeof(List<GeneDef>) });
            rebuild = AccessTools.DeclaredMethod(farmType, "TryStartRebuild", new[] { typeof(List<Genepack>), typeof(List<Pawn>) });
            abort = AccessTools.DeclaredMethod(farmType, "AbortOperation", Type.EmptyTypes);
            busy = AccessTools.PropertyGetter(farmType, "Busy");
            packs = AccessTools.DeclaredMethod(farmType, "GetUsableGenepacks", Type.EmptyTypes);
            occupants = AccessTools.DeclaredMethod(farmType, "GetConnectedOccupants", Type.EmptyTypes);
            storedGenes = AccessTools.DeclaredMethod(farmType, "GetStoredGenes", Type.EmptyTypes);
            connectedPods = AccessTools.DeclaredMethod(buildingType, "ConnectedPods", new[] { typeof(bool) });
            selectionPack = AccessTools.Field(selectionType, "sourcePack");
            selectionWhole = AccessTools.Field(selectionType, "wholePack");
            selectionGenes = AccessTools.Field(selectionType, "selectedGenes");
            rules = AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Rules");
            active = AccessTools.PropertyGetter(AccessTools.TypeByName("ColonyTogether.SettlementData"), "Active");
            var cost = AccessTools.TypeByName("DMSSR.Gene.GeneOperationCost");
            return new[] { theft, strip, copy, mutate, rebuild, abort, busy, packs, occupants, rules, active,
                AccessTools.DeclaredMethod(farmType, "TryPayOperationCost"),
                AccessTools.DeclaredMethod(farmType, "CompTick"),
                AccessTools.DeclaredMethod(farmType, "IsSourcePackSelectionAvailable", new[] { typeof(Genepack), typeof(GeneDef) }),
                AccessTools.DeclaredMethod(farmType, "TryConsumePack", new[] { typeof(Genepack) }),
                AccessTools.DeclaredMethod(cost, "AvailableStacks") }.All(m => m != null)
                && storedGenes?.ReturnType == typeof(List<GeneDef>)
                && connectedPods?.ReturnType == typeof(List<>).MakeGenericType(podType)
                && selectionPack?.FieldType == typeof(Genepack) && selectionWhole?.FieldType == typeof(bool)
                && selectionGenes?.FieldType == typeof(List<GeneDef>);
        }

        private static HarmonyMethod Hook(string name) =>
            new HarmonyMethod(AccessTools.Method(typeof(Startup), name)) { priority = Priority.First };

        private static bool Separate()
        {
            if (!Multiplayer.InSession) return false;
            object data = rules.Invoke(null, null);
            // Do not fall back to another colony while ownership data is arriving.
            return data == null || active.Invoke(data, null) is not false;
        }

        internal static bool SameGroup(int farm, int item, bool separate) => !separate || (farm > 0 && farm == item);

        private static bool Owns(Thing farm, Thing item)
        {
            if (farm == null || item == null || item.Destroyed) return false;
            return !Separate() || SameGroup(Multiplayer.ThingColony(farm), Multiplayer.ThingColony(item), true);
        }

        private static bool OwnsPack(Thing farm, Genepack pack)
        {
            if (farm == null || pack == null || pack.Destroyed) return false;
            if (!Separate()) return true;
            if (pack.ParentHolder is not CompGenepackContainer holder || !Owns(farm, holder.parent))
                return false;
            // A contained pack may be unregistered; its authoritative owner is
            // the container in that case, never a container of another colony.
            int packOwner = Multiplayer.ThingColony(pack);
            return packOwner <= 0 || SameGroup(Multiplayer.ThingColony(farm), packOwner, true);
        }

        private sealed class Scope : IDisposable
        {
            private readonly Thing previous;
            private readonly IDisposable factionScope;
            internal Scope(Thing farm)
            {
                previous = currentFarm;
                if (Multiplayer.InSession && farm?.Faction is Faction owner &&
                    (Separate() ? Multiplayer.ThingColony(farm) > 0 : owner.IsPlayer))
                    factionScope = Multiplayer.ColonyScope(owner);
                currentFarm = farm;
            }
            public void Dispose()
            {
                currentFarm = previous;
                factionScope?.Dispose();
            }
        }

        private static void FarmScope(ThingComp __instance, out Scope __state) =>
            __state = InActiveSession ? new Scope(__instance?.parent) : null;
        private static void WindowScope(object __instance, out Scope __state) =>
            __state = InActiveSession
                ? new Scope((AccessTools.Field(__instance.GetType(), "comp").GetValue(__instance) as ThingComp)?.parent)
                : null;
        private static void EndScope(Scope __state) => __state?.Dispose();

        // Completion consumes genes/materials and invokes RNG; only host runs it.
        // Leave the native Scribe state and visual inspection intact.
        private static bool TickScope(ThingComp __instance, out Scope __state)
        {
            __state = null;
            if (!InActiveSession) return true;
            if (!Multiplayer.IsHost) return false;
            __state = new Scope(__instance?.parent);
            return true;
        }

        private static void StacksPostfix(ref IEnumerable<Thing> __result)
        {
            Thing farm = currentFarm;
            if (InActiveSession && farm != null && Separate() && __result != null)
                __result = __result.Where(stack => Owns(farm, stack));
        }

        private static void PacksPostfix(ThingComp __instance, ref List<Genepack> __result)
        {
            if (InActiveSession && Separate() && __result != null)
                __result = __result.Where(p => OwnsPack(__instance.parent, p)).ToList();
        }

        private static IEnumerable<CodeInstruction> StoredGenesTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            // Keep the native powered-container selection, gene aggregation and scoring.
            var result = instructions.ToList();
            var getter = AccessTools.PropertyGetter(typeof(CompGenepackContainer), nameof(CompGenepackContainer.ContainedGenepacks));
            var reads = result.Where(instruction => instruction.Calls(getter)).ToList();
            if (reads.Count != 1)
                throw new InvalidOperationException("Expected a single genepack read in GetStoredGenes.");

            CodeInstruction read = reads[0];
            var loadFarm = new CodeInstruction(OpCodes.Ldarg_0);
            loadFarm.labels.AddRange(read.labels);
            read.labels.Clear();
            loadFarm.blocks.AddRange(read.blocks);
            read.blocks.Clear();
            result.Insert(result.IndexOf(read), loadFarm);
            read.opcode = OpCodes.Call;
            read.operand = AccessTools.Method(typeof(Startup), nameof(ReadStoredPacks));
            return result;
        }

        private static List<Genepack> ReadStoredPacks(CompGenepackContainer container, ThingComp farm)
        {
            if (!InActiveSession || !Separate())
                return container.ContainedGenepacks;
            if (!Owns(farm.parent, container.parent))
                return new List<Genepack>();
            return container.ContainedGenepacks
                .Where(pack => pack?.ParentHolder == container && OwnsPack(farm.parent, pack)).ToList();
        }

        private static void ConnectedPodsPostfix(Thing __instance, IList __result)
        {
            if (!InActiveSession || !Separate() || __result == null) return;
            // ConnectedPods produces a fresh list used by occupant lookup and complexity.
            for (int i = __result.Count - 1; i >= 0; i--)
            {
                if (!Owns(__instance, __result[i] as Thing))
                    __result.RemoveAt(i);
            }
        }

        private static void OccupantsPostfix(ThingComp __instance, ref List<Pawn> __result)
        {
            if (InActiveSession && Separate() && __result != null)
                __result = __result.Where(p => Owns(__instance.parent, p)).ToList();
        }

        private static bool PackOwnershipPrefix(ThingComp __instance, Genepack __0) =>
            !InActiveSession || !Separate() || OwnsPack(__instance?.parent, __0);

        private static bool Authorized(ThingComp comp)
        {
            if (comp == null || !farmType.IsInstanceOfType(comp) || comp.parent == null ||
                comp.parent.Destroyed || !comp.parent.Spawned || comp.parent.Faction == null)
                return false;
            int player = Multiplayer.IsHost ? Multiplayer.CurrentPlayer : Multiplayer.LocalPlayer;
            var info = Multiplayer.Player(player);
            return info != null && !info.IsSpectator && Multiplayer.CanControl(player, comp.parent)
                && (Separate() ? Multiplayer.ThingColony(comp.parent) > 0 : comp.parent.Faction.IsPlayer);
        }

        private static bool StartPrefix(ThingComp __instance, MethodBase __originalMethod, object[] __args,
            ref bool __result, out Scope __state)
        {
            __state = null;
            if (!InActiveSession) return true;
            string op = __originalMethod.Name;
            string[] input = Array.Empty<string>(), genes = Array.Empty<string>(), target = Array.Empty<string>();
            if (__originalMethod == theft)
            {
                input = Array.Empty<string>();
                genes = Names(__args[1] as IEnumerable<GeneDef>);
                target = Ids(new[] { __args[0] as Pawn });
            }
            else if (__originalMethod == rebuild)
            {
                input = Ids(__args[0] as IEnumerable<Genepack>);
                target = Ids(__args[1] as IEnumerable<Pawn>);
            }
            else
            {
                input = EncodeSelections(__args[0] as IEnumerable);
                if (__originalMethod == mutate) genes = Names(__args[1] as IEnumerable<GeneDef>);
            }
            if (!ValidVector(input) || !ValidVector(genes) || !ValidVector(target) ||
                !Authorized(__instance))
                return false;
            if (Multiplayer.IsHost)
            {
                __state = new Scope(__instance.parent);
                // Host UI and API dispatch both re-check the live references.
                if (!TryResolve(__instance, op, input, genes, target, out _))
                    return false;
                return true;
            }
            Submit(__instance, op, input, genes, target);
            __result = true; // Close the selection window; host confirmation is separate.
            return false;
        }

        private static bool AbortPrefix(ThingComp __instance)
        {
            if (!InActiveSession) return true;
            if (!Authorized(__instance)) return false;
            if (Multiplayer.IsHost) return true;
            Submit(__instance, "AbortOperation", Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
            return false;
        }

        private static void Submit(ThingComp comp, string op, string[] input, string[] genes, string[] target)
        {
            Multiplayer.RequestAction(action, 1, new object[] { comp, op, input, genes, target },
                (status, result, reason) =>
                {
                    if (status == ActionStatus.Rejected || status == ActionStatus.Faulted ||
                        (status == ActionStatus.Completed && result is false))
                        Messages.Message("[Synthriada MP] " + op + " refused. Reopen the gene farm. " + reason,
                            MessageTypeDefOf.RejectInput, false);
                });
        }

        // Uses native operation validation, payment, timing, outcome and Scribe
        // logic on live host objects, not a received comp state or arbitrary delegate.
        private static bool Operate(ThingComp comp, string op, string[] input, string[] genes, string[] targets)
        {
            if (!InActiveSession || !Multiplayer.IsHost || !Authorized(comp) ||
                !ValidVector(input) || !ValidVector(genes) || !ValidVector(targets)) return false;
            using (new Scope(comp.parent))
            using (Multiplayer.MessagesFor(Multiplayer.CurrentPlayer))
            {
                if (op == "AbortOperation")
                {
                    if (input.Length != 0 || genes.Length != 0 || targets.Length != 0 || busy.Invoke(comp, null) is not true)
                        return false;
                    abort.Invoke(comp, null);
                    return true;
                }
                if (!TryResolve(comp, op, input, genes, targets, out var args)) return false;
                MethodInfo method = op == theft.Name ? theft : op == rebuild.Name ? rebuild :
                    op == strip.Name ? strip : op == copy.Name ? copy : op == mutate.Name ? mutate : null;
                if (method == null) return false;
                return method.Invoke(comp, args) is true;
            }
        }

        internal static bool ValidVector(string[] values) =>
            values != null && values.Length <= 128 && values.All(v =>
                !string.IsNullOrEmpty(v) && v.Length <= 2048) &&
                values.Distinct(StringComparer.Ordinal).Count() == values.Length;

        private static string[] Names(IEnumerable<GeneDef> defs) => defs == null ? null :
            defs.Select(g => g?.defName).Distinct(StringComparer.Ordinal).ToArray();
        private static string[] Ids<T>(IEnumerable<T> things) where T : Thing => things == null ? null :
            things.Select(t => t?.ThingID).Distinct(StringComparer.Ordinal).ToArray();

        private static string[] EncodeSelections(IEnumerable list)
        {
            if (list == null) return null;
            var result = new List<string>();
            foreach (object selection in list)
            {
                if (selection == null || !selectionType.IsInstanceOfType(selection)) return null;
                Genepack pack = selectionPack.GetValue(selection) as Genepack;
                if (pack == null) return null;
                var names = Names(selectionGenes.GetValue(selection) as IEnumerable<GeneDef>);
                if (selectionWhole.GetValue(selection) is true)
                    result.Add(pack.ThingID + "|*");
                else if (names != null && names.Length > 0 && names.All(PlainToken))
                    result.Add(pack.ThingID + "|" + string.Join(",", names));
                else return null;
            }
            return result.ToArray();
        }

        private static bool PlainToken(string token) =>
            !string.IsNullOrEmpty(token) && token.IndexOfAny(new[] { '|', ',', '*' }) < 0;

        internal static bool ParseSelection(string encoded, out string pack, out string[] geneNames, out bool whole)
        {
            pack = null; geneNames = null; whole = false;
            var fields = encoded?.Split('|');
            if (fields?.Length != 2 || !PlainToken(fields[0])) return false;
            pack = fields[0];
            whole = fields[1] == "*";
            geneNames = whole ? Array.Empty<string>() : fields[1].Split(',');
            return ValidVector(geneNames) && geneNames.All(PlainToken);
        }

        private static bool DecodeGenes(string[] names, out List<GeneDef> defs)
        {
            defs = new List<GeneDef>();
            if (!ValidVector(names) || !names.All(PlainToken)) return false;
            foreach (string name in names)
            {
                var gene = DefDatabase<GeneDef>.GetNamedSilentFail(name);
                if (gene == null) return false;
                defs.Add(gene);
            }
            return true;
        }

        private static bool TryResolve(ThingComp comp, string op, string[] input, string[] genes, string[] targets, out object[] args)
        {
            args = null;
            if (!DecodeGenes(genes, out var geneDefs) || busy.Invoke(comp, null) is true) return false;
            var availableTargets = ((List<Pawn>)occupants.Invoke(comp, null)).Where(p => Owns(comp.parent, p)).ToList();
            List<Pawn> selectedTargets = targets.Select(id => availableTargets.Find(p => p.ThingID == id)).ToList();
            if (selectedTargets.Any(p => p == null)) return false;
            if (op == theft.Name)
            {
                if (input.Length != 0 || geneDefs.Count == 0 || selectedTargets.Count != 1) return false;
                args = new object[] { selectedTargets[0], geneDefs };
                return true;
            }

            var availablePacks = ((List<Genepack>)packs.Invoke(comp, null)).Where(p => OwnsPack(comp.parent, p)).ToList();
            if (op == rebuild.Name)
            {
                if (geneDefs.Count != 0 || selectedTargets.Count == 0 || input.Length == 0) return false;
                var selected = input.Select(id => availablePacks.Find(p => p.ThingID == id)).ToList();
                if (selected.Any(p => p == null)) return false;
                args = new object[] { selected, selectedTargets };
                return true;
            }

            if (targets.Length != 0 || input.Length == 0 ||
                (op == mutate.Name ? geneDefs.Count != 1 : geneDefs.Count != 0) ||
                (op != strip.Name && op != copy.Name && op != mutate.Name)) return false;
            IList selections = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(selectionType));
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string item in input)
            {
                if (!ParseSelection(item, out var id, out var selectedNames, out bool whole) || !seen.Add(id) ||
                    (!whole && selectedNames.Length == 0) || !DecodeGenes(selectedNames, out var selectedGenes)) return false;
                Genepack pack = availablePacks.Find(p => p.ThingID == id);
                if (pack == null || (!whole && selectedGenes.Any(g => !pack.GeneSet.GenesListForReading.Contains(g)))) return false;
                object selection = Activator.CreateInstance(selectionType);
                selectionPack.SetValue(selection, pack);
                selectionWhole.SetValue(selection, whole);
                selectionGenes.SetValue(selection, selectedGenes);
                selections.Add(selection);
            }
            args = op == mutate.Name ? new object[] { selections, geneDefs } : new object[] { selections };
            return true;
        }
    }
}
