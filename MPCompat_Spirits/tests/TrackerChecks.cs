using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using HarmonyLib;
using MPCompat_Spirits;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

static class TrackerChecks
{
    private static MpPlayer current;
    private static bool LocalSlot(ref int __result) { __result=1; return false; }
    private static bool Roster(ref MpPlayer __result) { __result=current; return false; }

    internal static void Run(GameComponent component,Pawn pawn,int site,Assembly core,Harmony h,Action<bool,string> check)
    {
        MpPlayer Player(bool connected=true,bool spectator=false) => (MpPlayer)Activator.CreateInstance(typeof(MpPlayer),
            BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{1,"Guest",0,false,spectator,connected,site},null);
        check(Tracker.Allowed(Player(),site) && !Tracker.Allowed(Player(),site+1) &&
            !Tracker.Allowed(Player(false),site) && !Tracker.Allowed(Player(true,true),site) &&
            !Tracker.Allowed(null,site),"only a connected colony member can read that colony");
        check(Bridge.Read(site).Count==1,"the server request reads the active component");
        var row=Bridge.Rows(component,site).Single();
        check(!row.Soon && (row with {Left=60000}).Soon && !(row with {Left=0}).Soon,
            "the warning starts at one day and ends at the deadline");
        QuestView.Apply(new(){row},false,5);
        var card=QuestView.Cards.Values.Single();
        check(card.State==QuestState.Ongoing && !card.initiallyAccepted && card.id<0 && !card.Historical,
            "ongoing tracker has no transferable CT board status");
        QuestView.Apply(new(){row with {Left=10000,Elysian=true}},false,10);
        check(ReferenceEquals(card,QuestView.Cards.Values.Single()) && card.Status.Contains("4 h") &&
              card.description.ToString().Contains("Elysian"),"refresh keeps the selection and Elysian lore");
        QuestView.Apply(new(){row with {State=Phase.Returned,ReturnedAt=12,Left=0}},true,14);
        check(card.Historical && card.State==QuestState.EndedSuccess && card.name.Contains("voile"),
            "a confirmed return moves to successful history in French");
        QuestView.Apply(new(){row},false,18);
        check(QuestView.Cards.Values.Single().State==QuestState.Ongoing && card.hiddenInUI && card.Row==null,
            "another death replaces the old receipt and scrubs cached details");
        QuestView.Clear();
        var type=component.GetType();
        var clock=AccessTools.Field(type,"tickCounter");
        var interval=AccessTools.Field(type,"tickInterval");
        var cooldown=AccessTools.Field(type,"tickCounterEvent");
        var prior=clock.GetValue(component);
        var elapsed=cooldown.GetValue(component);
        clock.SetValue(component,interval.GetValue(component));
        check(Bridge.Rows(component,site).Single().Left==1,"the exact interval still has one tick remaining");
        clock.SetValue(component,(int)interval.GetValue(component)+1);
        cooldown.SetValue(component,0);
        check(Bridge.Rows(component,site).Single().State==Phase.Cooldown,"a separate cooldown can hold an overdue return");
        clock.SetValue(component,prior);
        cooldown.SetValue(component,elapsed);
        Snapshot(component,pawn,site,check);

        var ws=Environment.GetEnvironmentVariable("RW_WS");
        var file=Path.Combine(ws,"3829391880/Versions/1.7/Assemblies/UIRethemedQuests.dll");
        if(File.Exists(file))
        {
            Assembly.LoadFrom(Path.Combine(ws,"3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
            Assembly.LoadFrom(file);
        }
        var watch=core.GetType("ColonyTogether.GenericModWatch",true);
        var pack=(ModContentPack)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
        foreach(string name in new[]{"packageIdInt","packageIdPlayerFacingInt"})
            AccessTools.Field(typeof(ModContentPack),name).SetValue(pack,"mpcompat.spirits");
        var packs=(System.Collections.IDictionary)AccessTools.Field(watch,"packOf").GetValue(null);
        packs[typeof(Tracker).Assembly]=pack;
        Tracker.Install(core);
        check(!string.IsNullOrEmpty((string)AccessTools.Field(typeof(Tracker),"action").GetValue(null)),
            "CT registers the read-only tracker action through the distributed API");
        var hooks=new Harmony("mpcompat.spirits.tracker").GetPatchedMethods().ToList();
        check(hooks.Any(m=>m.Name=="SortQuestsByTab") && hooks.Any(m=>m.Name=="DoSelectedQuestInfo"),
            "vanilla quest list and detail hooks bind");
        if(File.Exists(file)) check(hooks.Any(m=>m.Name=="Gather") && hooks.Any(m=>m.DeclaringType.Name=="DetailsPanel") &&
            hooks.Any(m=>m.Name=="DeletableShown"),"installed LFS quest list, details and bulk action hooks bind");
        current=Player();
        foreach(var name in new[]{"CurrentPlayer","LocalPlayer"})
            h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),name),prefix:new HarmonyMethod(typeof(TrackerChecks),nameof(LocalSlot)));
        h.Patch(AccessTools.Method(typeof(Multiplayer),"Player",new[]{typeof(int)}),
            prefix:new HarmonyMethod(typeof(TrackerChecks),nameof(Roster)));
        var fetch=AccessTools.Method(typeof(Tracker),"Fetch");
        string[] Fetch(int id)=>(string[])fetch.Invoke(null,new object[]{id});
        check(Fetch(site+1).Length==0 && Fetch(site).Length>0,"host handler rejects a forged target before reading the queue");
        void Set(string key,object value)=>AccessTools.Field(typeof(Tracker),key).SetValue(null,value);
        Set("game",Current.Game);
        Set("slot",1);
        Set("site",site);
        var original=new List<Quest>{new Quest()};
        QuestView.Apply(new(){row},false,30);
        var decorate=AccessTools.Method(typeof(QuestView),"Decorate");
        List<Quest> Display()=>(List<Quest>)decorate.Invoke(null,new object[]{original});
        var visible=AccessTools.Method(core.GetType("ColonyTogether.ColonyQuestOverview",true),"Visible");
        Quest tracker=Display().Last();
        check(original.Count==1 && Display().Count==2 && (bool)visible.Invoke(null,new object[]{tracker}),
            "CT permits the authenticated card without changing the storyteller list");
        if(File.Exists(file))
        {
            var data=AccessTools.TypeByName("UIRethemed.Quests.QuestData");
            object[] args={tracker,false,null};
            check((bool)AccessTools.Method(data,"PageOf").Invoke(null,args) && args[2].ToString()=="Active",
                "actual LFS classifies the tracker under Active");
            AccessTools.Method(AccessTools.TypeByName("UIRethemed.Quests.QuestsTab"),"Dismiss")
                .Invoke(null,new object[]{tracker});
            check(!tracker.dismissed,"LFS cannot dismiss a read-only tracker");
        }
        current=Player(true,true);
        check(Fetch(site).Length==0 && ReferenceEquals(Display(),original) &&
            !(bool)visible.Invoke(null,new object[]{tracker}),"spectating immediately hides cached cards and blocks the host action");
        AccessTools.Method(typeof(Tracker),"Clear").Invoke(null,null);
        current=Player();
        AccessTools.Method(typeof(Tracker),"Receive").Invoke(null,new object[]{0,Fetch(site)});
        check(QuestView.Cards.Count==0 && tracker.hiddenInUI,"a stale reply cannot repopulate a closed session");
    }

    // Optional read-only test. Project an existing save's identity, gene and clocks
    // onto the isolated holder. No host files, names or IDs are written by the test.
    private static void Snapshot(GameComponent component,Pawn pawn,int site,Action<bool,string> check)
    {
        var path=Environment.GetEnvironmentVariable("SPIRIT_QUEUE_SAVE");
        if(string.IsNullOrEmpty(path)) return;
        var id=Environment.GetEnvironmentVariable("SPIRIT_QUEUE_ID");
        using var reader=XmlReader.Create(path);
        while(reader.ReadToFollowing("li"))
        {
            if(reader.GetAttribute("Class")!="REDSpirit.GameComponent_SpiritPawns") continue;
            var data=XElement.Parse(reader.ReadOuterXml());
            var saved=data.Element("innerContainer").Element("innerList").Elements("li").Single(p=>(string)p.Element("id")==id);
            var nick=(string)saved.Element("name").Element("nick");
            var gene=saved.Element("genes").Descendants("def").Single(g=>g.Value=="REDS_Elysian_Gene");
            var oldName=pawn.Name;
            int oldId=pawn.thingIDNumber;
            var oldGenes=pawn.genes;
            var fields=new[]{"tickCounter","tickInterval","tickCounterEvent"}.Select(n=>AccessTools.Field(component.GetType(),n))
                .ToDictionary(f=>f,f=>f.GetValue(component));
            try
            {
                foreach(var f in fields.Keys) f.SetValue(component,(int)data.Element(f.Name));
                pawn.thingIDNumber=int.Parse(id.Substring("Human".Length));
                pawn.Name=new NameTriple("Test",nick,"Pawn");
                pawn.genes=new Pawn_GeneTracker(pawn);
                pawn.genes.Xenogenes.Add(new Gene{pawn=pawn,def=new GeneDef{defName=gene.Value}});
                var parts=Tracker.Pack(Bridge.Rows(component,site));
                var rows=System.Text.Json.JsonSerializer.Deserialize<List<SpiritRow>>(string.Concat(parts));
                QuestView.Apply(rows,false,1);
                var card=QuestView.Cards.Values.Single();
                check(card.Row.Elysian && card.Row.Name==nick && card.Row.Id==pawn.thingIDNumber && card.State==QuestState.Ongoing &&
                    card.Row.Left==(int)data.Element("tickInterval")-(int)data.Element("tickCounter")+1,
                    "an existing saved Elysian queue entry reaches the active quest with the saved countdown");
                Console.WriteLine($"Snapshot ticks remaining {card.Row.Left}, one-day warning {card.Row.Soon}");
            }
            finally
            {
                QuestView.Clear();
                foreach(var pair in fields) pair.Key.SetValue(component,pair.Value);
                pawn.thingIDNumber=oldId;
                pawn.Name=oldName;
                pawn.genes=oldGenes;
            }
            return;
        }
        throw new Exception("Missing existing queue");
    }
}
