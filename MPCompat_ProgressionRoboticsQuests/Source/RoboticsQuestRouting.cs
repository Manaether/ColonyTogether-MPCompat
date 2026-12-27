using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ProgressionRoboticsQuests
{
    [StaticConstructorOnStartup]
    public static class RoboticsQuestRouting
    {
        const string Id="mpcompat.progressionrobotics.quests";
        static bool installed;
        static MethodInfo separateGetter, bankGetter, buildingGetter, pushedGetter, rulesGetter, mapTick, tagFor, tagOwner, hostGetter;
        static FieldInfo primaryFaction, primary, colonies, sites, siteFaction, siteMap, sitePending, siteRetired, questDef, hours;
        static FieldInfo giveQuest;
        static ConstructorInfo incidentScope;
        static Type extension;
        static MethodInfo nativePostfix;
        static int warning;
        static RoboticsQuestRouting()
        {
            if(!Multiplayer.Available||Multiplayer.HostApiVersion<11||
                !Multiplayer.Supports(nameof(Multiplayer.RegisterHostField))||
                !Multiplayer.Supports(nameof(Multiplayer.SendNow)))return;
            var harmony=new Harmony(Id);
            Patch removed=null;
            MethodBase finish=null;
            try
            {
                if(!Bind())throw new InvalidOperationException("CT/Robotics bindings changed");
                finish=AccessTools.Method(typeof(ResearchManager),nameof(ResearchManager.FinishProject),
                    new[]{typeof(ResearchProjectDef),typeof(bool),typeof(Pawn),typeof(bool)});
                nativePostfix=AccessTools.Method("ProgressionRobotics2.ResearchManager_FinishProject_Patch:Postfix",
                    new[]{typeof(ResearchProjectDef),typeof(Pawn)});
                var patches=Harmony.GetPatchInfo(finish)?.Postfixes.Where(p=>p.PatchMethod==nativePostfix).ToArray();
                if(finish==null||nativePostfix==null||patches?.Length!=1)
                    throw new InvalidOperationException("Expected native Robotics postfix");
                if(!AcceptedDeclaration(Multiplayer.RegisterHostField(typeof(ResearchQuestStore),"records")))
                    throw new InvalidOperationException("CT refused authoritative quest records");
                foreach(var field in new[]{"gate","pending","countdown"})
                    if(!AcceptedDeclaration(Multiplayer.RegisterLocalField(typeof(ResearchQuestStore),field)))
                        throw new InvalidOperationException("CT refused local quest field "+field);
                removed=patches[0];
                harmony.Unpatch(finish,nativePostfix);
                harmony.Patch(finish,postfix:new HarmonyMethod(AccessTools.Method(typeof(RoboticsQuestRouting),nameof(Finished)))
                    {priority=removed.priority,before=removed.before,after=removed.after,debug=removed.debug});
                Multiplayer.RegisterCompatibilityFor(typeof(RoboticsQuestRouting),"ferny.progressionrobotics2");
                installed=true;
                Log.Message("[MPCompat_ProgressionRoboticsQuests] Authoritative owned quest routing installed.");
            }
            catch(Exception e)
            {
                harmony.UnpatchAll(Id);
                if(removed!=null && finish!=null)
                {
                    try { new Harmony(removed.owner).Patch(finish,postfix:new HarmonyMethod(removed.PatchMethod)
                        {priority=removed.priority,before=removed.before,after=removed.after,debug=removed.debug}); }
                    catch(Exception restore) { Log.Error("[MPCompat_ProgressionRoboticsQuests] Native postfix restore failed: "+restore.Message); }
                }
                installed=false;
                Log.Error("[MPCompat_ProgressionRoboticsQuests] Installation rolled back: "+e.Message);
            }
        }
        public static bool AcceptedDeclaration(string result) => !string.IsNullOrEmpty(result) &&
            !result.StartsWith("refused|",StringComparison.Ordinal);
        static bool Bind()
        {
            var research=AccessTools.TypeByName("ColonyTogether.ColonyResearch");
            var bank=AccessTools.TypeByName("ColonyTogether.ColonyResearchGame");
            separateGetter=AccessTools.PropertyGetter(research,"Separate");
            bankGetter=AccessTools.PropertyGetter(research,"Bank");
            buildingGetter=AccessTools.PropertyGetter(research,"Building");
            pushedGetter=AccessTools.PropertyGetter("ColonyTogether.ColonyFactions:Pushed");
            hostGetter=AccessTools.PropertyGetter("ColonyTogether.ColonyFactions:Host");
            primaryFaction=AccessTools.Field(bank,"PrimaryFaction");
            primary=AccessTools.Field(bank,"Primary");
            colonies=AccessTools.Field(bank,"Colonies");
            rulesGetter=AccessTools.PropertyGetter("ColonyTogether.OwnershipContext:Rules");
            sites=AccessTools.Field(AccessTools.TypeByName("ColonyTogether.SettlementData"),"Sites");
            var site=AccessTools.TypeByName("ColonyTogether.SettlementRecord");
            siteFaction=AccessTools.Field(site,"FactionId");
            siteMap=AccessTools.Field(site,"MapId");
            sitePending=AccessTools.Field(site,"Pending");
            siteRetired=AccessTools.Field(site,"Retired");
            incidentScope=AccessTools.Constructor(AccessTools.TypeByName("ColonyTogether.ColonyIncidents+Scope"),
                new[]{typeof(Map),typeof(Faction),typeof(bool)});
            mapTick=AccessTools.Method("ColonyTogether.ColonyClocks:MapTick",new[]{typeof(Map)});
            tagFor=AccessTools.Method("ColonyTogether.ColonyIncidents:TagFor",new[]{typeof(IncidentParms),typeof(Faction)});
            tagOwner=AccessTools.Method("ColonyTogether.ColonyIncidents:Owner",new[]{typeof(IncidentParms)});
            extension=AccessTools.TypeByName("ProgressionRobotics2.QuestOnResearchExtension");
            questDef=AccessTools.Field(extension,"questDef");
            hours=AccessTools.Field(extension,"delayHours");
            giveQuest=AccessTools.Field(AccessTools.TypeByName("ProgressionRobotics2.DefsOf"),"GiveQuest_Random");
            return separateGetter!=null&&bankGetter!=null&&buildingGetter!=null&&pushedGetter?.ReturnType==typeof(Faction)&&
                hostGetter?.ReturnType==typeof(bool)&&primaryFaction?.FieldType==typeof(int)&&primary?.FieldType==typeof(ResearchManager)&&
                colonies?.FieldType==typeof(Dictionary<int,ResearchManager>)&&rulesGetter!=null&&sites!=null&&
                siteFaction?.FieldType==typeof(int)&&siteMap?.FieldType==typeof(int)&&
                sitePending?.FieldType==typeof(bool)&&siteRetired?.FieldType==typeof(bool)&&
                incidentScope!=null&&tagFor!=null&&tagOwner?.ReturnType==typeof(int)&&mapTick?.ReturnType==typeof(int)&&
                extension!=null&&questDef?.FieldType==typeof(QuestScriptDef)&&hours?.FieldType==typeof(float)&&
                giveQuest?.FieldType==typeof(IncidentDef);
        }
        internal static bool Separate=>installed&&Multiplayer.InSession&&separateGetter?.Invoke(null,null) is true;
        static void Warn(string message)
        {
            // Avoid repeated log spam if native state isn't ready yet.
            if(System.Threading.Interlocked.Exchange(ref warning,1)==0)
                Log.Warning("[MPCompat_ProgressionRoboticsQuests] "+message);
        }

        static void Finished(ResearchManager __instance,ResearchProjectDef proj,Pawn researcher)
        {
            if(!Separate)
            {
                nativePostfix.Invoke(null,new object[]{proj,researcher});
                return;
            }
            if(!Multiplayer.IsHost||proj==null)return;
            var ext=proj.modExtensions?.FirstOrDefault(e=>extension.IsInstanceOfType(e));
            if(ext==null||questDef.GetValue(ext) is not QuestScriptDef quest)return;

            var bank=bankGetter.Invoke(null,null);
            int id=-1;
            if(bank!=null)
            {
                if(ReferenceEquals(primary.GetValue(bank),__instance)) id=(int)primaryFaction.GetValue(bank);
                else if(colonies.GetValue(bank) is Dictionary<int,ResearchManager> managers)
                    id=ManagerOwner(managers,__instance);
            }
            // CT's baseline construction sets an acting faction before the
            // newly built manager is admitted to its bank.
            if(id<=0 && buildingGetter.Invoke(null,null) is true &&
                pushedGetter.Invoke(null,null) is Faction constructing && constructing.def?.isPlayer==true)
                id=constructing.loadID;

            if(id<=0 || (researcher?.Faction!=null && researcher.Faction.loadID!=id))
            {
                Warn("Research owner not proven; refused random-map quest routing.");
                return;
            }
            float delay=(float)hours.GetValue(ext);
            if(!float.IsFinite(delay)||delay<0||delay>int.MaxValue/2500f)
            {
                Warn("Invalid Robotics research quest delay.");return;
            }
            ResearchQuestStore.Of?.Add(id,researcher?.MapHeld?.uniqueID??-1,proj,quest,(int)Math.Min(int.MaxValue,(double)delay*2500));
        }

        public static int ManagerOwner(IReadOnlyDictionary<int,ResearchManager> entries,ResearchManager manager)
        {
            if(manager==null||entries==null)return -1;
            int id=-1;
            foreach(var entry in entries)
            {
                if(entry.Key<=0||!ReferenceEquals(entry.Value,manager))continue;
                if(id>0)return -1; // Not an exact unique owner.
                id=entry.Key;
            }
            return id;
        }

        public static int SelectMap(int preferred,IEnumerable<int> ownedLoadedMaps)
        {
            var available=ownedLoadedMaps.Where(id=>id>=0).Distinct().Order().ToArray();
            if(available.Contains(preferred))return preferred;
            return available.Length==0?-1:available[0];
        }

        static IEnumerable<int> OwnedMaps(int id)
        {
            var data=rulesGetter.Invoke(null,null);
            if(data==null||sites.GetValue(data) is not IEnumerable list)yield break;
            foreach(var site in list)
            {
                if(site==null||sitePending.GetValue(site) is true||siteRetired.GetValue(site) is true||
                    siteFaction.GetValue(site) is not int faction||faction!=id)continue;
                if(siteMap.GetValue(site) is int map && map>=0)yield return map;
            }
        }

        internal static bool TrySchedule(ResearchQuestRecord record)
        {
            if(!Separate||!Multiplayer.IsHost||hostGetter.Invoke(null,null) is not true||record==null||record.Project==null||record.Quest==null)return false;
            var faction=Find.FactionManager.AllFactionsListForReading.FirstOrDefault(f=>f.loadID==record.FactionId && f.def?.isPlayer==true);
            if(faction==null)return false;
            var maps=Find.Maps.Where(m=>!m.IsPocketMap).ToDictionary(m=>m.uniqueID);
            int selected=SelectMap(record.PreferredMapId,OwnedMaps(record.FactionId).Where(maps.ContainsKey));
            if(!maps.TryGetValue(selected,out var map) || map.IsPocketMap)return false;
            bool enqueued=false;
            try
            {
                // Use CT's exact per-colony storyteller scope. On a shared
                // map this selects the colony's queue, on a separate map its
                // normal queue; the native tag survives Scribe and firing.
                using var scope=(IDisposable)incidentScope.Invoke(new object[]{map,faction,false});
                var parms=StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.GiveQuest,map);
                parms.forced=true;parms.target=map;parms.questScriptDef=record.Quest;
                tagFor.Invoke(null,new object[]{parms,faction});
                if(tagOwner.Invoke(null,new object[]{parms}) is not int owner||owner!=faction.loadID)
                    throw new InvalidOperationException("Native incident owner tag not accepted");
                if(giveQuest.GetValue(null) is not IncidentDef def)return false;
                int now=(int)mapTick.Invoke(null,new object[]{map});
                int due=(int)Math.Min(int.MaxValue,(long)now+record.DelayTicks);
                Find.Storyteller.incidentQueue.Add(new QueuedIncident(new FiringIncident(def,null,parms),due,0));
                enqueued=true;
                return true;
            }
            catch(Exception e)
            {
                Warn((enqueued?"Owned quest enqueued, scope cleanup reported: ":"Owned quest remains pending: ")+e.Message);return enqueued;
            }
        }
    }
}