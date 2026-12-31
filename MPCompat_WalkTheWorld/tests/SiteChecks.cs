using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class SiteChecks
{
    private static int arrivals, reentries;
    internal static Site Objective;
    private static bool visible = true;
    private static readonly QuestManager manager=(QuestManager)RuntimeHelpers.GetUninitializedObject(typeof(QuestManager));
    private static readonly List<Quest> quests = new();
    private static int owner;
    private static bool loading;
    private static bool Loading(ref bool __result) { __result=loading;return false; }
    private static bool Owner(ref int __result) { __result = owner; return false; }
    private static bool Visible(int __1, ref bool __result) { __result = visible && __1==2; return false; }
    private static bool Manager(ref QuestManager __result) { __result = manager; return false; }
    private static bool Quests(ref List<Quest> __result) { __result = quests; return false; }
    private static bool Historical(ref bool __result) { __result=false;return false; }
    private static bool Arrive(Caravan __0, Site __1)
    {
        if (__0.Tile != __1.Tile || __0.ID != 82) throw new Exception("wrong site caravan");
        Stubs.Battle=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
        Stubs.Battle.info = new MapInfo { parent=__1 };
        Stubs.Battle.mapPawns=(MapPawns)RuntimeHelpers.GetUninitializedObject(typeof(MapPawns));
        AccessTools.Field(typeof(MapPawns),"pawnsSpawned").SetValue(Stubs.Battle.mapPawns,new List<Pawn>());
        Stubs.Battle.uniqueID=94;
        Stubs.Here=Stubs.Battle;
        if (__0.GetType()!=typeof(Caravan)) VehicleHostChecks.Arrive(__0);
        arrivals++;
        return false;
    }
    private static bool Reenter(Caravan __0)
    {
        if (__0.ID != 82 || Stubs.Battle == null) throw new Exception("wrong map");
        Stubs.Here=Stubs.Battle;
        reentries++;
        return false;
    }

    internal static void Run(Action<bool,string> check, Harmony h, Map origin, bool withVehicles)
    {
        var old = Stubs.Battle;
        var objects = Stubs.World.AllWorldObjects;
        var previous = objects.ToList();
        var site = (Site)RuntimeHelpers.GetUninitializedObject(typeof(Site));
        Objective=site;
        site.ID=122;
        site.customLabel="Objective";
        site.questTags=new() {"Quest81.site"};
        var quest=(Quest)RuntimeHelpers.GetUninitializedObject(typeof(Quest));
        quest.id=81;
        quests.Add(quest);
        site.def=WorldObjectDefOf.Site=new WorldObjectDef { defName="Site", worldObjectClass=typeof(Site) };
        site.parts = new() { new SitePart { def = new SitePartDef { label="Objective" } } };
        AccessTools.Field(typeof(WorldObject),"tile").SetValue(site,(PlanetTile)48);
        void SetOwner(Faction value) => AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(site,value);
        objects.Clear(); objects.Add(site);
        Stubs.Here=origin; Stubs.Battle=null; Stubs.Defer=false; Stubs.Blocked=false; Stubs.RefuseNative=false;
        var ids = new[]{11,22};
        int Go(TravelIntent intent=TravelIntent.VisitSite,int id=122,int owner=-1) =>
            Startup.Travel(origin,48,ids,(int)intent,id,owner);
        void Hook(Type type,string method,string prefix) =>
            h.Patch(AccessTools.DeclaredMethod(type,method),prefix:new HarmonyMethod(typeof(SiteChecks),prefix));
        Hook(typeof(CaravanArrivalAction_VisitSite),"DoEnter",nameof(Arrive));
        Hook(typeof(CaravanArrivalAction_Enter),"Arrived",nameof(Reenter));
        Hook(AccessTools.TypeByName("ColonyTogether.ColonyPeaceQuestSites"),"QuestOwner",nameof(Owner));
        Hook(AccessTools.TypeByName("ColonyTogether.ColonyProgressionQuests"),"Visible",nameof(Visible));
        Hook(typeof(Find),"get_QuestManager",nameof(Manager));
        Hook(typeof(QuestManager),"get_QuestsListForReading",nameof(Quests));
        Hook(typeof(Quest),"get_Historical",nameof(Historical));
        Hook(AccessTools.TypeByName("ColonyTogether.MmoMapLoads"),"Loading",nameof(Loading));
        int before=Stubs.Exits, generated=Stubs.Generations;
        Startup.Submit(origin,48,ids,TravelIntent.VisitSite,122,-1,null);
        check(Stubs.Payload is [Map,48,int[],5,122,-1],"factionless objective bound in edge request");
        check(SettlementTravel.Offer(48,Stubs.Pawns.ToArray()) is { SiteAction:TravelIntent.VisitSite,
            FactionId:-1, SettlementId:122, Label:"Objective" },"world marker offers site arrival");
        owner=3; check(Go()==-24,"another colony owns this objective"); owner=0;
        loading=true; check(Go()==-24,"pending map load cannot trigger duplicate generation"); loading=false;
        Stubs.Foreign=true; check(Go()==-2,"cannot take another colony's pawn to an objective"); Stubs.Foreign=false;
        Stubs.Denied=true; check(Go()==-2,"control veto before site entry"); Stubs.Denied=false;
        check(Go(id:121)==-24 && Go(owner:5)==-24,"stale site or faction denied");
        visible=false; check(Go()==-24,"private quest denied"); visible=true;
        Stubs.Blocked=true; check(Go()==-24,"site cooldown denied"); Stubs.Blocked=false;
        objects.Add(Stubs.Town); check(Go()==-24,"overlapping settlement protected"); objects.Remove(Stubs.Town);
        SetOwner(Faction.OfPlayer); check(Go(owner:Faction.OfPlayer.loadID)==-24,"no player site entry"); SetOwner(null);
        var npc=(Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
        npc.def=new FactionDef(); npc.loadID=9;
        SetOwner(npc); site.parts[0].def.considerEnteringAsAttack=true;
        check(Go(owner:9)==-24,"cannot bypass attack warning");
        SetOwner(null);
        site.parts[0].def.considerEnteringAsAttack=false;
        Stubs.OnRecheck=()=>visible=false;
        check(Go()==-24 && Stubs.Exits==before,"ownership rechecked before caravan formation");
        visible=true;
        check(Go()==94 && arrivals==1 && Stubs.Exits==before+1 && generated==Stubs.Generations,"native quest arrival once without exploration generation");
        check(Go()==-1 && arrivals==1,"replay cannot re-enter");
        check(SiteTravel.SafeMap(site,Stubs.Battle,Faction.OfPlayer,Stubs.LiveData,2),"can walk back out of a live objective map");
        var ours = Stubs.Battle;
        ours.uniqueID=29;
        check(!SiteTravel.SafeMap(site,ours,Faction.OfPlayer,Stubs.LiveData,2),"registered colony map cannot be treated as an objective");
        ours.uniqueID=94;
        Stubs.Here=origin;
        check(Go()==-24,"changed map state invalidates old confirmation");
        check(Go(TravelIntent.EnterSite)==94 && reentries==1 && arrivals==1,"loaded objective uses native Enter");
        Stubs.Here=origin; Stubs.Battle=null;
        site.parts[0].def.considerEnteringAsAttack=true;
        SetOwner(npc);
        check(Go(TravelIntent.AttackSite,owner:9)==94 && arrivals==2,"explicit assault confirmation uses native quest entry");
        Stubs.Here=origin; Stubs.Battle=null;
        Stubs.AfterExit=()=>objects.Remove(site);
        check(Go(TravelIntent.AttackSite,owner:9)==-12 && arrivals==2 && Stubs.Exits==before+4,"late disappearance leaves one caravan and never retries");
        SetOwner(null);
        Stubs.AfterExit=null; Stubs.Here=origin; Stubs.Battle=null;
        site.parts[0].def.considerEnteringAsAttack=false;
        objects.Add(site);
        if(withVehicles) VehicleHostChecks.Run(check,origin,objective:true);
        Stubs.Battle=old;
        objects.Clear();objects.AddRange(previous);
    }
}
