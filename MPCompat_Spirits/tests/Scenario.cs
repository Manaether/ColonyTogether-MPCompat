using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using HarmonyLib;
using MPCompat_Spirits;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

static class Scenario
{
    // Keep only identity in the deep-save fixture. The engine normally writes
    // this pawn from WorldPawns; no graphics, equipment or maps are loaded here.
    public sealed class StoredPawn : Pawn
    {
        public override void ExposeData()
        {
            Scribe_Values.Look(ref thingIDNumber,"id");
            def ??= new ThingDef { defName="Human" };
        }
    }

    public sealed class PendingFixture : IExposable
    {
        public StoredPawn pawn;
        public Journal journal=new();
        public void ExposeData()
        {
            Scribe_Deep.Look(ref pawn,true,"worldPawn");
            journal.Expose();
        }
    }

    static bool ResolveType(string __0,ref Type __result)
    {
        __result=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(__0)).FirstOrDefault(t=>t!=null);
        return __result==null;
    }
    static World world;
    static WorldPawns pawns;
    static Map home;
    static bool hasEntry=true;
    static bool FindCell(Map __0,ref IntVec3 __1,ref bool __result)
    {
        __result=hasEntry && __0==home && acting==owner;
        __1=new IntVec3(1,0,1);
        return false;
    }
    static string root;
    static Faction acting;
    static Faction owner;
    static int site, calls;
    static bool hosting, session=true, active=true, fail;
    static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o,string field,object value) => AccessTools.Field(o.GetType(),field).SetValue(o,value);
    static bool Session(ref bool __result) { __result=session;return false; }
    static bool Host(ref bool __result) { __result=hosting;return false; }
    static bool GetWorld(ref World __result) { __result=world;return false; }
    static bool Maps(ref List<Map> __result) { __result=new List<Map>();return false; }
    static bool GetPawns(ref WorldPawns __result) { __result=pawns;return false; }
    static bool DataRoot(ref string __result) { __result=root;return false; }
    static bool GetPlayer(ref Faction __result) { __result=acting;return false; }
    static bool Resolve(Faction __0,ref int __1,ref Map __2,ref bool __result)
    {
        __result=active && __0==owner;
        __1=__result ? site : 0;
        __2=__result ? home : null;
        return false;
    }
    sealed class Scope : IDisposable { public void Dispose()=>acting=null; }
    static bool Enter(Faction __0,ref IDisposable __result) { acting=__0;__result=new Scope();return false; }
    static bool Raise(Pawn __0,ResurrectionParams __1,ref bool __result)
    {
        if(__0.Faction!=acting || !__1.dontSpawn || !__1.restoreMissingParts)
            throw new Exception("Invalid resurrection scope or spawn parameters");
        calls++;
        if(!fail)
        {
            __0.ForceSetStateToUnspawned();
            Set(__0.health,"healthState",PawnHealthState.Mobile);
        }
        __result=!fail;
        return false;
    }
    static bool LogText(string __0) { Console.WriteLine(__0);return false; }
    static bool No() => false;

    internal static void Run(Assembly red, Assembly core, Harmony h, Action<bool,string> check)
    {
        var request = new Recovery(333,7,new Death(101,12,9000,10,20));
        string input=Environment.GetEnvironmentVariable("SPIRIT_REQUEST");
        if(!string.IsNullOrEmpty(input))
            request=Recovery.Parse(File.ReadAllText(input)) ?? throw new Exception("bad request");
        var save=Environment.GetEnvironmentVariable("SPIRIT_SAVE");
        if(!string.IsNullOrEmpty(save)) Snapshot.Check(save,request,core,check);

        root=Directory.CreateTempSubdirectory("spirits-fixture-").FullName;
        var folder=Directory.CreateDirectory(Path.Combine(root,"MPCompat_Spirits")).FullName;
        var k=request.Expected;
        var ticket=new XElement("SpiritRecovery",new XAttribute("world",request.World),new XAttribute("site",request.Site),
            new XAttribute("faction",k.FactionId),new XAttribute("pawn",k.PawnId),new XAttribute("despawned",k.Despawned),
            new XAttribute("gene",k.GeneId),new XAttribute("condition",k.ConditionId));
        ticket.Save(Path.Combine(folder,"Recovery.xml"));
        site=request.Site;
        var game=Blank<Game>();
        Current.Game=game;
        game.tickManager=Blank<TickManager>();
        Current.ProgramState=ProgramState.Playing;
        world=Blank<World>();
        world.info=Blank<WorldInfo>();
        world.info.persistentRandomValue=request.World;
        pawns=new WorldPawns();
        owner=new Faction{def=new FactionDef {isPlayer=true},loadID=k.FactionId};
        home=Blank<Map>();
        home.info=new MapInfo{Size=new IntVec3(80,1,80)};

        void Stub(MethodBase m,string name) => h.Patch(m,prefix:new HarmonyMethod(typeof(Scenario),name));
        Stub(AccessTools.PropertyGetter(typeof(GenFilePaths),"SaveDataFolderPath"),nameof(DataRoot));
        Stub(AccessTools.PropertyGetter(typeof(Find),"World"),nameof(GetWorld));
        Stub(AccessTools.PropertyGetter(typeof(Find),"Maps"),nameof(Maps));
        Stub(AccessTools.PropertyGetter(typeof(Find),"WorldPawns"),nameof(GetPawns));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),nameof(Session));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"IsHost"),nameof(Host));
        Stub(AccessTools.Method(typeof(Multiplayer),"ColonyScope"),nameof(Enter));
        Stub(AccessTools.PropertyGetter(typeof(Faction),"OfPlayerSilentFail"),nameof(GetPlayer));
        Stub(AccessTools.Method(typeof(ColonyHomes),"TryResolve"),nameof(Resolve));
        Stub(AccessTools.Method(typeof(ResurrectionUtility),"TryResurrect"),nameof(Raise));
        Stub(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),nameof(No));
        foreach(var name in new[]{"Message","Warning","Error"})
            Stub(AccessTools.Method(typeof(Log),name,new[]{typeof(string)}),nameof(LogText));

        var type=red.GetType("REDSpirit.GameComponent_SpiritPawns",true);
        Stub(AccessTools.Method(type,"TryFindEntryCell"),nameof(FindCell));
        var component=(GameComponent)Activator.CreateInstance(type,game);
        var pending=(List<Pawn>)AccessTools.Field(type,"listOfPawnsThatDied").GetValue(component);
        var queue=(ThingOwner)AccessTools.Field(type,"innerContainer").GetValue(component);
        var counter=AccessTools.Field(type,"tickCounter");
        var interval=AccessTools.Field(type,"tickInterval");
        var pawn=Make(k,owner);
        var retired=Make(k with { PawnId=k.PawnId+1 },new Faction{def=owner.def,loadID=k.FactionId+1});
        var old=Make(k with { PawnId=k.PawnId+2 },owner);
        pending.Add(null);pending.Add(null);
        check(Death.Identify(pawn)==k,"destroyed but retained human matches spirit and active gene");
        check(Recovery.Local()==request,"private request read outside shared settings");
        component.GameComponentTick();
        check((int)counter.GetValue(component)==0 && calls==0,"a guest cannot advance the native timer or recover a pawn");
        hosting=true;
        active=false;
        component.GameComponentTick();
        check(queue.Count==0 && calls==0,"absent or retired site fails closed");
        active=true;
        Set(game.tickManager,"ticksGameInt",3000);
        component.GameComponentTick();
        check(queue.Count==1 && queue.Contains(pawn) && pawn.holdingOwner==queue && calls==1 && !pawn.Dead &&
              !pawn.Destroyed,
            "server request transfers exactly the original pawn into REDSpirit storage");
        check(!pawns.Contains(pawn) && !pawn.Spawned && acting==null,"no duplicate world record, immediate spawn or leaked scope");
        check(pawns.AllPawnsDead.SetEquals(new[]{retired,old}) && pending.Count==2 && pending.All(p=>p==null),
            "old faction, unrelated dead colonist and anonymous slots unchanged");
        check((int)counter.GetValue(component)==2 && (int)interval.GetValue(component)==1800000,"original timer advances without a forced moon");
        new Journal().Pump(queue,pending);
        check(calls==1 && queue.Count==1,"reloaded request cannot duplicate recovery");
        object Call(string name,params object[] args)=>AccessTools.Method(typeof(Bridge),name).Invoke(null,args);
        object[] frame={component,null};
        Call("Begin",frame);
        try
        {
            check(ReferenceEquals(Call("ChooseHome"),home) && acting==owner,
                "selected spirit routes to the owning home under its colony scope");
            check(ReferenceEquals(Call("ChoosePawn",queue),pawn),"the same pawn is used for the native spawn");
            object[] cell={component,home,IntVec3.Invalid};
            check(Call("EntryCell",cell) is true && (IntVec3)cell[2]==new IntVec3(1,0,1),"checked edge cell reused");
        }
        finally { Call("End",frame[1]); }
        check(acting==null,"colony scope restored after the roll");
        hasEntry=false;
        Call("Begin",frame);
        try { check(Call("ChooseHome")==null && queue.Count==1,"a blocked map keeps the pawn in storage"); }
        finally { Call("End",frame[1]); }
        hasEntry=true;

        var next=Make(k with { PawnId=k.PawnId+3 },owner);
        var journal=new Journal();
        journal.Observe(next);
        journal.Observe(next);
        pending.Add(next);
        var path=Path.Combine(root,"pending.xml");
        var fixture=new PendingFixture{pawn=(StoredPawn)next,journal=journal};
        Scribe.saver.InitSaving(path,"root");
        Scribe_Deep.Look(ref fixture,"fixture");
        Scribe.saver.FinalizeSaving();
        check(XDocument.Load(path).Root.Element("fixture").Element("aeSpiritDeaths").Elements("li").Single().Value==next.GetUniqueLoadID(),
            "a new destroyed pawn has a real save reference before the next tick");
        Stub(AccessTools.Method(typeof(GenTypes),"GetTypeInAnyAssembly"),nameof(ResolveType));
        fixture=null;
        Scribe.loader.InitLoading(path);
        Scribe_Deep.Look(ref fixture,"fixture");
        Scribe.loader.FinalizeLoading();
        var reloaded=(List<Pawn>)AccessTools.Field(typeof(Journal),"fresh").GetValue(fixture.journal);
        check(reloaded.Count==1 && ReferenceEquals(reloaded[0],fixture.pawn) && fixture.pawn.thingIDNumber==next.thingIDNumber,
            "pending identity resolves to the same deep-saved pawn on reload");
        fail=true;
        journal.Pump(queue,pending);
        check(next.Dead && pending.Contains(next) && !queue.Contains(next),"failed resurrection leaves the pending pawn intact");
        fail=false;
        journal.Pump(queue,pending);
        check(queue.Contains(next) && !pending.Contains(next) && queue.Count==2,"fresh death without a corpse enters the native queue once");
        journal.Observe(retired);
        journal.Pump(queue,pending);
        check(retired.Dead && !queue.Contains(retired),"new notification from a retired faction is refused");
        var observed=Make(k with { PawnId=k.PawnId+4 },owner);
        pending.Add(observed);
        Call("DeathObserved",observed.health.hediffSet.hediffs[0]);
        component.GameComponentTick();
        check(!observed.Dead && queue.Contains(observed) && !pending.Contains(observed),
            "new death notification reaches the next host tick without a historical request");
        active=false;
        counter.SetValue(component,1800000);
        component.GameComponentTick();
        check(queue.Count==3 && (int)counter.GetValue(component)==0,"a return roll with no active home cannot spawn into a different colony");
        session=false;
        component.GameComponentTick();
        check((int)counter.GetValue(component)==1,"solo leaves the original component running");
    }

    static Pawn Make(Death d,Faction faction)
    {
        var p=Blank<StoredPawn>();
        p.thingIDNumber=d.PawnId;
        p.def=new ThingDef { defName="Human", race=new RaceProperties{ intelligence=Intelligence.Humanlike } };
        p.stackCount=1;
        p.despawnedTick=d.Despawned;
        Set(p,"factionInt",faction);
        Set(p,"mapIndexOrState",(sbyte)-2);
        p.health=Blank<Pawn_HealthTracker>();
        Set(p.health,"healthState",PawnHealthState.Dead);
        p.health.hediffSet=Blank<HediffSet>();
        p.health.hediffSet.hediffs=new List<Hediff>{new HediffWithComps
            {def=new HediffDef {defName="REDS_Spirit"},pawn=p,loadID=d.ConditionId}};
        p.genes=new Pawn_GeneTracker(p);
        var gene=new Gene {pawn=p,def=new GeneDef{defName="REDS_Ectoplasm_Gene"},loadID=d.GeneId};
        p.genes.Xenogenes.Add(gene);
        pawns.AllPawnsDead.Add(p);
        return p;
    }
}
