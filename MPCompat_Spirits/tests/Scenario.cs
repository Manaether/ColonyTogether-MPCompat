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
    static Map home, otherHome;
    static Faction other;
    static bool hasEntry=true;
    static float light;
    static int lightChecks, entryChecks;
    static int deathLoopTick;
    static Faction deathLoopFaction;
    static void ObserveDeathLoop()
    {
        deathLoopTick=Find.TickManager.TicksGame;
        deathLoopFaction=acting;
    }
    static bool SunGlow(Map __0,ref float __result)
    {
        lightChecks++;
        if(__0==null || (__0==home ? acting!=owner || Find.TickManager.TicksGame!=41000 :
            __0!=otherHome || acting!=other || Find.TickManager.TicksGame!=50000))
            throw new Exception("Spirit Moon checked the wrong map clock or faction");
        __result=__0==home ? light : 0.1f;
        return false;
    }
    static bool FindCell(Map __0,ref IntVec3 __1,ref bool __result)
    {
        entryChecks++;
        __result=hasEntry && ((__0==home && acting==owner) || (__0==otherHome && acting==other));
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
    static bool SoloHome(ref Map __result) { __result=null;return false; }
    static bool Maps(ref List<Map> __result) { __result=new List<Map>();return false; }
    static bool GetPawns(ref WorldPawns __result) { __result=pawns;return false; }
    static bool DataRoot(ref string __result) { __result=root;return false; }
    static bool GetPlayer(ref Faction __result) { __result=acting;return false; }
    static bool Resolve(Faction __0,ref int __1,ref Map __2,ref bool __result)
    {
        __result=active && (__0==owner || (other!=null && __0==other));
        __1=__result ? (__0==owner ? site : site+1) : 0;
        __2=__result ? (__0==owner ? home : otherHome) : null;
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
        Map WithClock(int tick)
        {
            var map=Blank<Map>();
            map.info=new MapInfo{Size=new IntVec3(80,1,80)};
            var clock=(MapComponent)RuntimeHelpers.GetUninitializedObject(core.GetType("ColonyTogether.MapClock",true));
            Set(clock,"On",true);
            Set(clock,"Ticks",tick);
            Set(clock,"map",map);
            map.components=new List<MapComponent>{clock};
            return map;
        }
        home=WithClock(41000);
        otherHome=WithClock(50000);

        void Stub(MethodBase m,string name) => h.Patch(m,prefix:new HarmonyMethod(typeof(Scenario),name));
        Stub(AccessTools.PropertyGetter(typeof(GenFilePaths),"SaveDataFolderPath"),nameof(DataRoot));
        Stub(AccessTools.PropertyGetter(typeof(Find),"World"),nameof(GetWorld));
        Stub(AccessTools.PropertyGetter(typeof(Find),"Maps"),nameof(Maps));
        Stub(AccessTools.PropertyGetter(typeof(Find),"WorldPawns"),nameof(GetPawns));
        Stub(AccessTools.PropertyGetter(typeof(Find),"AnyPlayerHomeMap"),nameof(SoloHome));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),nameof(Session));
        Stub(AccessTools.PropertyGetter(typeof(Multiplayer),"IsHost"),nameof(Host));
        Stub(AccessTools.PropertyGetter(core.GetType("ColonyTogether.ColonyClocks",true),"Host"),nameof(Host));
        Stub(AccessTools.Method(typeof(Multiplayer),"ColonyScope"),nameof(Enter));
        Stub(AccessTools.PropertyGetter(typeof(Faction),"OfPlayerSilentFail"),nameof(GetPlayer));
        Stub(AccessTools.Method(typeof(ColonyHomes),"TryResolve"),nameof(Resolve));
        Stub(AccessTools.Method(typeof(Bridge),"NativeCorpse"),nameof(ObserveDeathLoop));
        Stub(AccessTools.Method(typeof(GenCelestial),"CurCelestialSunGlow",new[]{typeof(Map)}),nameof(SunGlow));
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
        List<SpiritRow> Read(int colony)=>Bridge.Rows(component,colony);
        check(Read(site).Single().Left==1799999 && Read(site+1).Count==0 && calls==1,
            "a previously stored pawn appears only for its colony with the native strict deadline");
        TrackerChecks.Run(component,pawn,site,core,h,check);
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
        light=0.9f;
        Set(component,"tickCounterEvent",1800000);
        counter.SetValue(component,1800000);
        lightChecks=entryChecks=0;
        component.GameComponentTick();
        check(queue.Count==3 && (int)counter.GetValue(component)==1800001 && (int)interval.GetValue(component)==1800000,
            "daylight leaves the original interval overdue instead of rerolling another 30 to 60 days");
        check(lightChecks>0 && entryChecks==0 && acting==null,"daylight checks the sky before searching for an entry cell");
        check(Read(site).Count==3 && Read(site).All(r=>r.State==Phase.Daylight) && entryChecks==0,
            "daylight status uses observed checks without searching for another cell");
        MoonEffects.Install(red,h);
        var storedIds=queue.Select(t=>t.thingIDNumber).Order().ToArray();
        string moonSave=Path.Combine(root,"overdue.xml");
        Scribe.saver.InitSaving(moonSave,"root");
        Scribe_Deep.Look(ref component,"spirits",game);
        Scribe.saver.FinalizeSaving();
        component=null;
        Scribe.loader.InitLoading(moonSave);
        Scribe_Deep.Look(ref component,"spirits",game);
        Scribe.loader.FinalizeLoading();
        queue=(ThingOwner)AccessTools.Field(type,"innerContainer").GetValue(component);
        pending=(List<Pawn>)AccessTools.Field(type,"listOfPawnsThatDied").GetValue(component);
        check((int)counter.GetValue(component)==1800001 && (int)interval.GetValue(component)==1800000 &&
              storedIds.SequenceEqual(queue.Select(t=>t.thingIDNumber).Order()),
              "the native Spirits save restores the overdue counter and every queued identity");
        // StoredPawn intentionally scribes only identity. Supply the fixture's live fields again.
        foreach(Pawn restored in queue)
        {
            Set(restored,"factionInt",owner);
            restored.health=Blank<Pawn_HealthTracker>();
            Set(restored.health,"healthState",PawnHealthState.Mobile);
            restored.ForceSetStateToUnspawned();
        }
        check(Read(site).Count==3 && Read(site).All(r=>r.Left==0),
            "all stored identities reappear after reload with no new death event");
        check(Bridge.Read(site).Count==3,"server polling follows the reloaded native component");
        int checks=lightChecks;
        for(int i=1;i<250;i++) component.GameComponentTick();
        check(lightChecks==checks,"a waiting return does not search for a colony every game tick");
        active=false;
        component.GameComponentTick();
        check(queue.Count==3 && (int)counter.GetValue(component)==1800251 && lightChecks==checks,
            "a missing or retired colony keeps the return due and cannot redirect it");
        active=true;
        light=0.4f;
        hasEntry=false;
        void Retry() { for(int i=0;i<250;i++) component.GameComponentTick(); }
        Retry();
        check(entryChecks>0 && queue.Count==3 && (int)counter.GetValue(component)==1800501 &&
              acting==null && Find.TickManager.TicksGame==3000,"a blocked night keeps the return due and restores both scopes");
        check(Read(site).All(r=>r.State==Phase.Blocked),"blocked entrance is visible while the moon stays due");
        hasEntry=true;
        hosting=false;
        component.GameComponentTick();
        check((int)counter.GetValue(component)==1800501 && MoonEffects.Spawns==0,"a guest cannot advance an overdue return");
        hosting=true;
        Set(component,"tickCounterEvent",59750);
        Retry();
        check((int)counter.GetValue(component)==1800751 && MoonEffects.Spawns==0,"the native one-day event cooldown keeps a return pending");
        for(int i=1;i<250;i++) component.GameComponentTick();
        pending.Add(old);
        Set(component,"deadPawnsTickCounter",100);
        component.GameComponentTick();
        check(deathLoopTick==3000 && deathLoopFaction==null,
            "a same-tick death check runs outside the returning spirit's map clock and faction");
        pending.Remove(old);
        check(MoonEffects.Spawns==1 && MoonEffects.Destination==home && MoonEffects.Cell==new IntVec3(1,0,1) &&
              MoonEffects.Returned.Faction==owner && queue.Count==2 && !queue.Contains(MoonEffects.Returned),
            "first available night at the original 0.4 boundary returns exactly one waiting spirit");
        check(MoonEffects.IncidentTarget==home && MoonEffects.MoonTick==41000 && MoonEffects.SpawnTick==41000 &&
              (int)counter.GetValue(component)==0 &&
              (int)interval.GetValue(component) is >=1800000 and <=3600000 && acting==null &&
              Find.TickManager.TicksGame==3000,"native moon and next interval resume after the return");
        check(Read(site).Single(r=>r.State==Phase.Returned).Id==MoonEffects.Returned.thingIDNumber &&
              Read(site).Count(r=>r.Left>0)==2,"only the actual return completes and the rest follow the new interval");
        other=new Faction{def=owner.def,loadID=k.FactionId+9};
        var neighbour=Make(k with { PawnId=k.PawnId+5 },other);
        pending.Add(neighbour);
        journal.Observe(neighbour);
        journal.Pump(queue,pending);
        check(queue.Contains(neighbour),"the second colony has its own waiting spirit");
        check(Read(site+1).Single().Id==neighbour.thingIDNumber && Read(site).All(r=>r.Id!=neighbour.thingIDNumber),
            "a neighbouring colony has its own queue and cannot see the first colony's history");
        light=0.9f;
        Set(component,"tickCounterEvent",1800000);
        counter.SetValue(component,interval.GetValue(component));
        component.GameComponentTick();
        check(MoonEffects.Spawns==2 && MoonEffects.Returned==neighbour && MoonEffects.Destination==otherHome &&
              MoonEffects.MoonTick==50000 && MoonEffects.SpawnTick==50000 &&
              MoonEffects.IncidentTarget==otherHome && queue.Count==2 && acting==null && Find.TickManager.TicksGame==3000,
            "night in the second colony allows only its own return while the first colony is in daylight");
        Retry();
        check(MoonEffects.Spawns==2 && (int)counter.GetValue(component)==250,"a successful moon cannot immediately release another spirit");
        var results=Path.Combine(root,"returns.xml");
        Scribe.saver.InitSaving(results,"root");
        Scribe_Deep.Look(ref component,"spirits",game);
        Scribe.saver.FinalizeSaving();
        GameComponent copy=null;
        Scribe.loader.InitLoading(results);
        Scribe_Deep.Look(ref copy,"spirits",game);
        Scribe.loader.FinalizeLoading();
        check(Bridge.Rows(copy,site).Single(r=>r.State==Phase.Returned).Id!=neighbour.thingIDNumber &&
              Bridge.Rows(copy,site+1).Single(r=>r.State==Phase.Returned).Id==neighbour.thingIDNumber,
              "successful return receipts reload per colony independently of the active queue");
        session=false;
        counter.SetValue(component,interval.GetValue(component));
        component.GameComponentTick();
        check((int)counter.GetValue(component)==0 && queue.Count==2 && MoonEffects.Spawns==2,
            "solo with no home still uses the original rollover rather than the multiplayer wait");
        session=true;
        queue.Clear();
        counter.SetValue(component,interval.GetValue(component));
        component.GameComponentTick();
        check((int)counter.GetValue(component)==0 && MoonEffects.Spawns==2,"an empty cycle rolls the native interval without banking a return");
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
