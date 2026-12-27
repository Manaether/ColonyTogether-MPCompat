using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MPCompat_VisualProgression
{
    // ColonyTogether creates individual Factions that can share the same FactionDef.
    // The optional companion tech module owns effective per-faction tech calculation.
    // Redirect VP's actual faction-to-age reads, preserving all native style rules.
    public static class TechLook
    {
        public const string HarmonyId = "mpcompat.visualprogression.tech";
        private static Func<Faction, TechLevel> effective;
        private static readonly FieldInfo FactionDefField = AccessTools.Field(typeof(Faction), "def");
        private static readonly FieldInfo TechLevelField = AccessTools.Field(typeof(FactionDef), "techLevel");
        private static readonly MethodInfo Effective = AccessTools.Method(typeof(TechLook), nameof(EffectiveLevel));

        public static TechLevel EffectiveLevel(Faction faction)
        {
            if (effective != null) return effective(faction);
            return faction?.def?.techLevel ?? TechLevel.Undefined;
        }

        private static bool Pair(IList<CodeInstruction> code, int i) =>
            i + 1 < code.Count && code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, FactionDefField) &&
            code[i+1].opcode == OpCodes.Ldfld && Equals(code[i+1].operand, TechLevelField) &&
            code[i+1].labels.Count == 0;

        public static IEnumerable<CodeInstruction> ScopedAgeReads(IEnumerable<CodeInstruction> src)
        {
            var code = src.ToList();
            for (int i=0; i+1<code.Count; i++)
            {
                if (!Pair(code,i)) continue;
                // Keep both instruction positions and all metadata. The first
                // no longer consumes the Faction; the call receives it directly.
                code[i].opcode=OpCodes.Nop; code[i].operand=null;
                code[i+1].opcode=OpCodes.Call; code[i+1].operand=Effective;
            }
            return code;
        }

        private static bool Matches(MethodInfo m, int expected)
        {
            if (m == null) return false;
            var code=PatchProcessor.GetOriginalInstructions(m);
            return Enumerable.Range(0,code.Count).Count(i=>Pair(code,i))==expected &&
                code.Count(i=>i.opcode==OpCodes.Ldfld&&Equals(i.operand, TechLevelField))==expected;
        }

        public static bool Install(Assembly visual)
        {
            var bridgeType = AccessTools.TypeByName("MPCompat_TechAdvancing.ScopedTech");
            var bridge = bridgeType == null ? null : AccessTools.Method(bridgeType, "EffectiveLevel", new[] {typeof(Faction)});
            if (bridge == null || !bridge.IsStatic || bridge.ReturnType != typeof(TechLevel))
                return false;
            var props=visual.GetType("VisualProgression.CompProperties_AgeLook",true);
            var byFaction=AccessTools.Method(props,"LookFor",new[]{typeof(Faction)});
            var byAge=AccessTools.Method(props,"LookFor",new[]{typeof(TechLevel)});
            var placing=AccessTools.Method(visual.GetType("VisualProgression.BuildingPreviewLookHooks+PlacingLook",true),"Postfix");
            var blueprint=AccessTools.Method(visual.GetType("VisualProgression.BuildingPreviewLookHooks+BlueprintLook",true),"Postfix");
            var compCaller=AccessTools.Method(visual.GetType("VisualProgression.CompAgeLook",true),"ApplyLookForFactionAge");
            var tradeCaller=AccessTools.Method(visual.GetType("VisualProgression.TradeSilverRowLookHook",true),"Prefix");
            if (byAge==null || byFaction==null || byAge.IsStatic || byFaction.IsStatic ||
                byFaction.ReturnType!=typeof(ThingStyleDef)||byAge.ReturnType!=typeof(ThingStyleDef)||
                !Matches(byFaction,2)||!Matches(placing,1)||!Matches(blueprint,2)||
                compCaller==null||tradeCaller==null||
                !PatchProcessor.GetOriginalInstructions(compCaller).Any(i=>i.Calls(byFaction))||
                !PatchProcessor.GetOriginalInstructions(tradeCaller).Any(i=>i.Calls(byFaction)))
                throw new InvalidOperationException("VP effective tech read sites changed.");

            effective=(Func<Faction,TechLevel>)bridge.CreateDelegate(typeof(Func<Faction,TechLevel>));
            var harmony=new Harmony(HarmonyId);
            var wrappers=Harmony.GetAllPatchedMethods().Where(original=>
            {
                var info=Harmony.GetPatchInfo(original);
                return info!=null&&info.Prefixes.Concat(info.Postfixes).Any(p=>
                    p.PatchMethod==placing||p.PatchMethod==blueprint||p.PatchMethod==tradeCaller);
            }).ToArray();
            var installed=new List<MethodBase>();
            void Patch(MethodBase m, Type type, string name)
            {
                installed.Add(m);
                harmony.Patch(m,transpiler:new HarmonyMethod(type,name));
            }
            try
            {
                foreach(var m in new[]{byFaction,placing,blueprint}) Patch(m,typeof(TechLook),nameof(ScopedAgeReads));
                // Re-emit precompiled callers and already registered Harmony wrappers;
                // callers can otherwise retain an inlined raw FactionDef read.
                foreach(var m in new[]{compCaller,tradeCaller}) Patch(m,typeof(ProductionIsolation),nameof(ProductionIsolation.RefreshWrapper));
                foreach(var m in wrappers) Patch(m,typeof(ProductionIsolation),nameof(ProductionIsolation.RefreshWrapper));
                return true;
            }
            catch
            {
                effective=null;
                // Remove in installation order so callers are rebuilt after helpers.
                foreach(var m in installed)harmony.Unpatch(m,HarmonyPatchType.Transpiler,HarmonyId);
                throw;
            }
        }
    }
}