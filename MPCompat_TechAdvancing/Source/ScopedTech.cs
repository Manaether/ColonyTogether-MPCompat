using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_TechAdvancing
{
    [StaticConstructorOnStartup]
    public static class ScopedTech
    {
        private const string Id = "mpcompat.techadvancing";
        private static bool installed;
        private static MethodInfo separateGetter, bankGetter, isColony, scenarioOf;
        private static FieldInfo primaryFaction, primary, colonies, scenarioFaction, colonyPeople;
        private static Type config;
        private static MethodInfo baseSetting;
        private static MethodInfo nativeTaPostfix, normalGravshipPostfix, vgeGravshipPostfix, gravshipProps;
        private static readonly List<(MethodBase Target, Patch Original)> removed = new();
        private static readonly Dictionary<FactionDef,TechLevel> originalDefs = new();
        private static readonly FieldInfo FactionDefField = AccessTools.Field(typeof(Faction), nameof(Faction.def));
        private static readonly FieldInfo TechField = AccessTools.Field(typeof(FactionDef), nameof(FactionDef.techLevel));

        static ScopedTech()
        {
            if (!Multiplayer.Available || Multiplayer.HostApiVersion < 11 ||
                !Multiplayer.Supports(nameof(Multiplayer.RegisterHostField)) ||
                !Multiplayer.Supports(nameof(Multiplayer.SendNow))) return;
            var harmony = new Harmony(Id);
            try
            {
                if (!Bind()) throw new InvalidOperationException("TA/CT API shape changed");
                foreach (var def in DefDatabase<FactionDef>.AllDefsListForReading)
                    if (def.isPlayer) originalDefs[def] = def.techLevel;

                var ta = AccessTools.TypeByName("TechAdvancing.TA_ResearchManager");
                nativeTaPostfix = AccessTools.Method(ta,"Postfix", Type.EmptyTypes);
                var recalc = AccessTools.Method(ta,"RecalculateTechlevel", new[]{typeof(bool)});
                var reapply = AccessTools.Method(typeof(ResearchManager),nameof(ResearchManager.ReapplyAllMods), Type.EmptyTypes);
                var cost = AccessTools.PropertyGetter(typeof(ResearchProjectDef), nameof(ResearchProjectDef.CostApparent));
                var progress = AccessTools.PropertyGetter(typeof(ResearchProjectDef), nameof(ResearchProjectDef.ProgressApparent));
                var performed = AccessTools.Method(typeof(ResearchManager), nameof(ResearchManager.ResearchPerformed), new[]{typeof(float),typeof(Pawn)});
                if (new[]{nativeTaPostfix,recalc,reapply,cost,progress,performed}.Any(m=>m==null))
                    throw new InvalidOperationException("research target missing");

                if(!AcceptedDeclaration(Multiplayer.RegisterHostField(typeof(TechState),"entries")))
                    throw new InvalidOperationException("CT refused authoritative tech entries");
                foreach(var field in new[]{"gate","keys","values","pending","countdown","sendPending","failed"})
                    if(!AcceptedDeclaration(Multiplayer.RegisterLocalField(typeof(TechState),field)))
                        throw new InvalidOperationException("CT refused local tech field "+field);

                // Patch only TA's own mutation entrypoints, letting other
                // ResearchManager.ReapplyAllMods patches continue untouched.
                // Ensure native static startup has registered its postfix before
                // replacing that exact entry; patching the postfix method itself
                // risks JIT inlining in Harmony's generated research wrapper.
                RuntimeHelpers.RunClassConstructor(AccessTools.TypeByName("TechAdvancing.TechAdvancingStartupClass").TypeHandle);
                ReplacePostfix(harmony,reapply,nativeTaPostfix,nameof(ResearchReapplied));
                harmony.Patch(recalc, prefix: Hook(nameof(SuppressGlobalMutation)));
                foreach (var method in new[]{cost,progress,performed})
                    harmony.Patch(method, transpiler: Hook(nameof(ReplaceFactionLevel)));

                // Wrap only Ferny's two specific postfixes. Keep the native
                // getter and every other storyteller patch unchanged.
                if (ModsConfig.IsActive("ferny.progressiongravship"))
                {
                    normalGravshipPostfix = AccessTools.Method("ProgressionGravship.StorytellerComp_ImportantQuest_BeenGivenQuest_Patch:Postfix");
                    var normal = AccessTools.PropertyGetter(typeof(StorytellerComp_ImportantQuest),"BeenGivenQuest");
                    gravshipProps = AccessTools.PropertyGetter(typeof(StorytellerComp_ImportantQuest),"Props");
                    if (normal == null || normalGravshipPostfix == null || gravshipProps==null)
                        throw new InvalidOperationException("Gravship normal gate missing");
                    ReplacePostfix(harmony,normal,normalGravshipPostfix,nameof(NormalGravshipGate));
                    if (ModsConfig.IsActive("vanillaexpanded.gravship"))
                    {
                        vgeGravshipPostfix = AccessTools.Method("ProgressionGravship.VanillaGravshipExpanded_StorytellerComp_ImportantQuestAfterResearch_BeenGivenQuest_Patch:Postfix");
                        var vge = AccessTools.PropertyGetter("VanillaGravshipExpanded.StorytellerComp_ImportantQuestAfterResearch:BeenGivenQuest");
                        if (vge == null || vgeGravshipPostfix == null)
                            throw new InvalidOperationException("Gravship VGE gate missing");
                        ReplacePostfix(harmony,vge,vgeGravshipPostfix,nameof(VgeGravshipGate));
                    }
                }
                Multiplayer.RegisterCompatibilityFor(typeof(ScopedTech), "ghxx.techadvancing");
                if (ModsConfig.IsActive("ferny.progressiongravship"))
                    Multiplayer.RegisterCompatibilityFor(typeof(ScopedTech), "ferny.progressiongravship");
                installed = true;
                SerializationLog.Install(harmony, ta.Assembly);
                Log.Message("[MPCompat_TechAdvancing] Scoped research levels and cost/Gravship gates installed.");
            }
            catch(Exception e)
            {
                harmony.UnpatchAll(Id);
                foreach(var item in removed)
                {
                    try { new Harmony(item.Original.owner).Patch(item.Target,postfix: OriginalHook(item.Original,item.Original.PatchMethod)); }
                    catch(Exception restore) { Log.Error("[MPCompat_TechAdvancing] Native postfix restore failed: "+restore.Message); }
                }
                installed = false;
                Log.Error("[MPCompat_TechAdvancing] Installation rolled back: "+e.Message);
            }
        }

        public static bool AcceptedDeclaration(string result) => !string.IsNullOrEmpty(result) &&
            !result.StartsWith("refused|",StringComparison.Ordinal);
        static HarmonyMethod OriginalHook(Patch original,MethodInfo method) =>
            new(method) {priority=original.priority,before=original.before,after=original.after,debug=original.debug};
        static void ReplacePostfix(Harmony harmony,MethodBase target,MethodInfo original,string wrapper)
        {
            var matches = Harmony.GetPatchInfo(target)?.Postfixes.Where(p=>p.PatchMethod==original).ToArray();
            if(matches?.Length != 1) throw new InvalidOperationException("Expected exact native postfix on "+target.Name);
            var patch = matches[0];
            harmony.Unpatch(target,original);
            removed.Add((target,patch));
            harmony.Patch(target,postfix: OriginalHook(patch,AccessTools.Method(typeof(ScopedTech),wrapper)));
        }
        static void ResearchReapplied()
        {
            if(SuppressGlobalMutation()) nativeTaPostfix.Invoke(null,null);
        }
        static void NormalGravshipGate(StorytellerComp_ImportantQuest __instance,ref bool __result)
        {
            if(!Separate)
            {
                object[] args={__instance,__result};
                normalGravshipPostfix.Invoke(null,args);
                __result=(bool)args[1];
                return;
            }
            if(gravshipProps.Invoke(__instance,null) is StorytellerCompProperties_ImportantQuest props &&
                props.questDef==QuestScriptDefOf.MechanoidSignal &&
                EffectiveLevel(Faction.OfPlayerSilentFail)<TechLevel.Spacer) __result=true;
        }
        static void VgeGravshipGate(ref bool __result)
        {
            if(!Separate)
            {
                object[] args={__result};
                vgeGravshipPostfix.Invoke(null,args);
                __result=(bool)args[0];
                return;
            }
            if(EffectiveLevel(Faction.OfPlayerSilentFail)<TechLevel.Spacer) __result=true;
        }

        static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(ScopedTech),name)) { priority = Priority.First };
        static bool Bind()
        {
            var research = AccessTools.TypeByName("ColonyTogether.ColonyResearch");
            var bank = AccessTools.TypeByName("ColonyTogether.ColonyResearchGame");
            separateGetter = AccessTools.PropertyGetter(research,"Separate");
            bankGetter = AccessTools.PropertyGetter(research,"Bank");
            primaryFaction = AccessTools.Field(bank,"PrimaryFaction");
            primary = AccessTools.Field(bank,"Primary");
            colonies = AccessTools.Field(bank,"Colonies");
            isColony = AccessTools.Method("ColonyTogether.ColonyFactions:IsColony",new[]{typeof(Faction)});
            scenarioOf = AccessTools.Method("ColonyTogether.ColonyScenarios:OfColony",new[]{typeof(Faction)});
            scenarioFaction = AccessTools.Field(typeof(ScenPart_PlayerFaction),"factionDef");
            config = AccessTools.TypeByName("TechAdvancing.TechAdvancing_Config_Tab");
            baseSetting = AccessTools.PropertyGetter(config,"BaseTechlvlCfg");
            colonyPeople = AccessTools.Field(AccessTools.TypeByName("TechAdvancing.MapCompSaveHandler"),"ColonyPeople");
            return separateGetter != null && bankGetter != null && primaryFaction?.FieldType == typeof(int) &&
                primary?.FieldType == typeof(ResearchManager) && colonies?.FieldType == typeof(Dictionary<int,ResearchManager>) &&
                isColony != null && scenarioOf != null && scenarioFaction?.FieldType == typeof(FactionDef) &&
                baseSetting != null && colonyPeople?.FieldType == typeof(Dictionary<Pawn,Faction>) &&
                new[]{"conditionvalue_A","conditionvalue_B","conditionvalue_B_s","b_configCheckboxNeedTechColonists",
                    "b_configCheckboxIgnoreNonMainTreeTechs","b_configCheckboxIgnoreResearchNeedingTechprints","b_configCheckboxIgnoreTechlevelUndefined"}
                    .All(n=>AccessTools.Field(config,n)!=null);
        }
        internal static bool Separate => installed && Multiplayer.InSession && separateGetter?.Invoke(null,null) is true;
        static bool SuppressGlobalMutation()
        {
            if (!Separate) return true;
            if (Multiplayer.IsHost) TechState.Of?.Dirty();
            return false;
        }

        // Stable cross-module contract. Never borrows a different colony's level.
        // For no session / native shared research, preserve original behavior.
        public static TechLevel EffectiveLevel(Faction faction)
        {
            if (faction?.def == null) return TechLevel.Undefined;
            if (!Separate || !faction.def.isPlayer) return faction.def.techLevel;
            var state = TechState.Of?.Read(faction.loadID);
            if (state != null) return state.Level;
            return Original(faction.def);
        }

        static TechLevel Original(FactionDef def) => def != null && originalDefs.TryGetValue(def,out var level)
            ? level : def?.techLevel ?? TechLevel.Undefined;

        static TechLevel StartingLevel(Faction faction, TechEntry previous)
        {
            var scenario = scenarioOf.Invoke(null,new object[]{faction}) as Scenario;
            var part = scenario?.AllParts.OfType<ScenPart_PlayerFaction>().FirstOrDefault();
            var def = part == null ? null : scenarioFaction.GetValue(part) as FactionDef;
            // CT can return no scenario pick. A known origin belongs to this
            // faction, while faction.def may be shared with a different start.
            if (def != null) return Original(def);
            return previous != null && previous.Original != TechLevel.Undefined
                ? previous.Original : Original(faction.def);
        }

        static bool Flag(string name) => AccessTools.Field(config,name).GetValue(null) is true;
        static int Value(string name) => (int)AccessTools.Field(config,name).GetValue(null);
        static bool HiTechPeople(Faction faction)
        {
            if (colonyPeople.GetValue(null) is not Dictionary<Pawn,Faction> people) return false;
            return people.Any(kv=>kv.Key?.Faction == faction && kv.Value?.def != null &&
                Original(kv.Value.def) >= TechLevel.Industrial);
        }

        internal static void Refresh(TechState state)
        {
            var bank = bankGetter.Invoke(null,null);
            if (bank == null || colonies.GetValue(bank) is not Dictionary<int,ResearchManager> others) return;
            var primaryId = (int)primaryFaction.GetValue(bank);
            var main = primary.GetValue(bank) as ResearchManager;
            var total = new int[8];
            var included = new List<ResearchProjectDef>();
            bool ignoreTabs=Flag("b_configCheckboxIgnoreNonMainTreeTechs");
            bool ignoreUndefined=Flag("b_configCheckboxIgnoreTechlevelUndefined");
            bool ignorePrints=Flag("b_configCheckboxIgnoreResearchNeedingTechprints");
            foreach (var p in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
            {
                int i = (int)p.techLevel;
                if (i < 0 || i > 7 || p.tags?.Any(t=>t?.defName=="ta-ignore") == true
                    || (ignoreTabs && p.tab != ResearchTabDefOf.Main)
                    || (ignoreUndefined && p.techLevel==TechLevel.Undefined)
                    || (ignorePrints && TechCalculation.NeedsTechprints(p,new())))
                    continue;
                included.Add(p);
                total[i]++;
            }
            int aOffset = Value("conditionvalue_A"), bOffset = Value("conditionvalue_B"), pct = Value("conditionvalue_B_s");
            bool needColonists = Flag("b_configCheckboxNeedTechColonists");
            int baseCfg = (int)baseSetting.Invoke(null,null);
            var managerFactions=Find.FactionManager?.AllFactionsListForReading;
            if(managerFactions==null)return;
            foreach (var faction in managerFactions)
            {
                if (isColony.Invoke(null,new object[]{faction}) is not true) continue;
                // Exact identity from CT's bank, not ColonyResearch.For's
                // transient primary fallback for an unadmitted guest.
                ResearchManager manager = faction.loadID == primaryId ? main :
                    others.TryGetValue(faction.loadID,out var known) ? known : null;
                if (manager == null) continue;
                var completed = new int[8];
                foreach (var project in included)
                    if (manager.GetProgress(project) >= project.Cost) completed[(int)project.techLevel]++;
                var initial = StartingLevel(faction,state.Read(faction.loadID));
                var baseline = TechCalculation.Base(initial,baseCfg);
                var a = TechCalculation.RuleA(total,completed,aOffset);
                var b = TechCalculation.RuleB(total,completed,bOffset,pct);
                var level = TechCalculation.Level(baseline,a,b,needColonists,!needColonists || HiTechPeople(faction));
                state.Record(faction.loadID,new TechEntry {Original=initial,Baseline=baseline,A=a,B=b,Level=level});
            }
        }

        // Replaces exact adjacent field-load pairs; never changes generic
        // FactionDef.techLevel access, relation checks, or NPC data.
        public static IEnumerable<CodeInstruction> ReplaceFactionLevel(IEnumerable<CodeInstruction> codes)
        {
            var list = codes.ToList();
            int found = 0;
            for(int i=0;i<list.Count-1;i++)
            {
                if (list[i].opcode != OpCodes.Ldfld || !Equals(list[i].operand,FactionDefField) ||
                    list[i+1].opcode != OpCodes.Ldfld || !Equals(list[i+1].operand,TechField)) continue;
                if(list[i+1].labels.Count != 0 || list[i+1].blocks.Count != 0)
                    throw new InvalidOperationException("Unsupported branch in tech-level field pair");
                list[i].opcode=OpCodes.Call;
                list[i].operand=AccessTools.Method(typeof(ScopedTech),nameof(EffectiveLevel),new[]{typeof(Faction)});
                list[i+1].opcode=OpCodes.Nop; list[i+1].operand=null;
                found++;
            }
            if(found != 1) throw new InvalidOperationException("Expected 1 precise faction-level read, found "+found);
            return list;
        }
    }
}
