using System.Reflection;
using System.Xml.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_MultiplayerSaveOptimization;
using Verse;
using RimWorld.Planet;

internal static class SaveChecks
{
    private static Action<string> write;
    private static bool fail, retry;
    private static Func<string,Action<string>,bool,bool> start;
    private static Action<string> yieldSlice;
    private static Func<bool> worker;
    private static Action section;
    private static MapComponent component;
    private static string observed;
    private static string rootName = "savegame";
    private static string PathName => Path.Combine(ProbeSession.Folder,"probe.xml");

    // Replace only the UI/server shell and game contents. Keep the actual CT
    // ExactSave boundary, SaveGame hooks and Verse writer, reader and validator.
    private static bool ServerBody(bool __0, bool __1, ref bool __result)
    {
        if (__1)
        {
            __result = start("probe", null, true);
            return false;
        }
        write("probe");
        __result=true;
        return false;
    }

    private static bool Possible(ref bool __result) { __result=true; return false; }
    private static bool Body()
    {
        if (worker())
        {
            Thread.Sleep(20); // let the real 12 ms capture quantum expire
            yieldSlice("fixture");
        }
        return false;
    }

    private static bool SaveBody()
    {
        if(fail) throw new InvalidDataException("intentional probe failure");
        if (retry && worker()) throw new InvalidDataException("retry probe");
        section();
        observed=Fixture(rootName);
        return false;
    }

    private static string Fixture(string root)
    {
        Scribe.saver.InitSaving(PathName, root);
        Scribe.EnterNode("game");
        string text="École & < >\n  indented";
        Scribe_Values.Look(ref text,"name");
        component?.ExposeData();
        Scribe.ExitNode();
        Scribe.saver.FinalizeSaving();
        return File.ReadAllText(PathName);
    }

    internal static void Run(Assembly ct,Harmony sandbox,Action<bool,string> check)
    {
        Type Ct(string n)=>ct.GetType("ColonyTogether."+n,true);
        MethodInfo M(string n,string m)=>AccessTools.DeclaredMethod(Ct(n),m);
        var save=M("DedicatedServer","Save");
        write=M("ExactSave","Write").CreateDelegate<Action<string>>();
        var validate=M("ServerAutosaves","IsComplete").CreateDelegate<Func<Stream,bool>>();
        HarmonyMethod Stub(string n)=>new(typeof(SaveChecks),n){priority=Priority.Last};
        sandbox.Patch(save,prefix:Stub(nameof(ServerBody)));
        sandbox.Patch(AccessTools.Method(typeof(GameDataSaveLoader),"SaveGame",new[]{typeof(string)}),
            prefix:Stub(nameof(SaveBody)));
        start=M("SlicedAutosave","TryStart").CreateDelegate<Func<string,Action<string>,bool,bool>>();
        worker=AccessTools.PropertyGetter(Ct("CooperativeCapture"),"OnWorker").CreateDelegate<Func<bool>>();
        yieldSlice=M("CooperativeCapture","Yield").CreateDelegate<Action<string>>();
        var step=M("SlicedAutosave","Step").CreateDelegate<Action>();
        var finish=M("SlicedAutosave","FinishNow").CreateDelegate<Action>();
        var holding=AccessTools.PropertyGetter(Ct("SlicedAutosave"),"Holding").CreateDelegate<Func<bool>>();
        sandbox.Patch(AccessTools.PropertyGetter(Ct("SlicedAutosave"),"Possible"),prefix:Stub(nameof(Possible)));
        var state=Current.ProgramState;
        Current.ProgramState=ProgramState.Playing;
        var expose=AccessTools.Method(typeof(WorldPawns),"ExposeData");
        sandbox.Patch(expose,prefix:Stub(nameof(Body)));
        section=expose.CreateDelegate<Action>(RuntimeHelpers.GetUninitializedObject(typeof(WorldPawns)));
        var run=save.CreateDelegate<Func<bool,bool,bool>>();
        try
        {
            var regular=Fixture("savegame");
            check(regular.Contains("\n\t<game>"),"ordinary saves still use the native formatting");
            write("other");
            check(observed==regular,"an unrelated exact write is unchanged");
            run(true,false);
            check(!observed.Contains("\n\t<game>"),"dedicated autosave is compact");
            check(XNode.DeepEquals(XDocument.Parse(regular),XDocument.Parse(observed)),
                "compact output preserves elements, significant text and escaping");
            using(var file=File.OpenRead(PathName))check(validate(file),"CT accepts compact server XML");
            check(ProbeSession.Messages.Any(s=>s.Contains("auto") && s.Contains("sync") && s.Contains("gateMs=")),
                "direct save identifies the synchronous interval");
            run(false,false);
            check(observed!=regular,"dedicated manual save is compact");
            rootName="settings";
            run(false,false);
            check(observed==Fixture(rootName),"non-game XML keeps native formatting even inside a dedicated request");
            rootName="savegame";
            fail=true;
            bool failed=false;
            try{run(true,false);}catch(InvalidDataException){failed=true;}
            finally{fail=false;}
            check(failed && Fixture("savegame")==regular,"a failed save propagates and restores the writer context");
            var tick=AccessTools.Method(typeof(SaveScope),"Tick").CreateDelegate<Action<World,bool>>();
            var world=(World)RuntimeHelpers.GetUninitializedObject(typeof(World));
            tick(world,true);
            observed=null;
            check(run(true,true) && holding(),"real CT worker scheduled");
            step();
            check(holding() && !SaveScope.Active && Fixture("savegame")==regular,
                "during a yield the main thread keeps regular formatting");
            finish();
            tick(world,true);
            check(!holding() && observed!=null && observed!=regular && !SaveScope.Active,
                "sliced save is compact and releases context");
            check(ProbeSession.Messages.Any(s=>s.Contains("auto sliced") && !s.Contains("gateMs=0.0 ")) &&
                ProbeSession.Messages.Any(s=>s.Contains("auto tickGapMs=") && !s.Contains("n/a")) &&
                ProbeSession.Messages.Any(s=>s.Contains("sectionsMs=") && s.Contains("WorldPawns:")),
                "hold, observed tick gap and section timings reported");
            retry=true;
            observed=null;
            check(run(true,true),"worker retry scheduled");
            finish();
            retry=false;
            check(!holding() && observed!=null && observed!=regular && Fixture("savegame")==regular &&
                ProbeSession.Messages.Any(s=>s.Contains("auto retry")),"CT retries failed capture synchronously with a scoped writer");
            tick((World)RuntimeHelpers.GetUninitializedObject(typeof(World)), true);
            check(ProbeSession.Messages.Last().Contains("auto tickGapMs=n/a"),"a different world cannot produce a tick gap");
            GridChecks.RoundTrip(sandbox, check, PathName, (part, dedicated) =>
            {
                component = part;
                if (!dedicated) return Fixture("savegame");
                if (!run(true,true)) throw new Exception("Worker rejected");
                finish();
                return observed;
            });
            foreach(var method in new[]{M("SlicedAutosave","TryStart"),M("SlicedAutosave","Finish"),
                AccessTools.Method(typeof(World),"WorldTick"),AccessTools.Method(typeof(Map),"ExposeData"),
                AccessTools.Method(typeof(WorldPawns),"ExposeData")})
                check(Harmony.GetPatchInfo(method)?.Owners.Contains(Startup.Id)==true,method.Name+" diagnostic hooked");
        }
        finally{Current.ProgramState=state; File.Delete(PathName);}
    }
}
