using System.Collections;
using HarmonyLib;
using Verse;
using Verse.AI;

internal static partial class Behavior
{
    private static int attempts;
    private static void CountRemovals()
    {
        if (++attempts >= 4) throw new InvalidOperationException("bounded repeated removal");
    }
    private static bool Controllable(ref bool __result) { __result = true; return false; }


    private static void AchtungQueue(Harmony h, Func<string,Type> target)
    {
        Type startup = Mod("Achtung", "Startup"), workType = target("ForcedWork"),
            jobType = target("ForcedJob"), jobsType = target("ForcedJobs"), thinkerType = target("Pawn_AchtungThinker");
        void Bind(string name, object value) => AccessTools.Field(startup, name).SetValue(null, value);
        TestStub.Session = false;
        Bind("forcedJobsType", jobsType);
        Bind("pawnAchtungThinkerType", thinkerType);
        Bind("forcedFloatOptionType", target("ForcedFloatMenuOption"));
        Check((bool)AccessTools.Method(startup,"ResolveMembers").Invoke(null, new object[]{
            target("ForcedMultiFloatMenuOption"),target("MouseTracker"),workType,jobType,null,null,null,null,null,null
        }), "Achtung forced-work member bindings");

        var work = (IExposable)Activator.CreateInstance(workType, new object[]{null});
        var instance = AccessTools.Property(workType, "Instance");
        instance.SetValue(null, work);
        var pawn = (Pawn)Dummy(typeof(Pawn));
        pawn.thingIDNumber = 55;
        pawn.def = new ThingDef { defName = "Human" };
        pawn.thinker = (Pawn_Thinker)Dummy(thinkerType);
        AchtungForceDrag(h, target, startup, pawn);
        var jobsField = AccessTools.Field(thinkerType, "forcedJobs");
        var store = AccessTools.Field(workType, "allForcedJobs");
        object Queue()
        {
            var queue = Activator.CreateInstance(jobsType);
            var job = Activator.CreateInstance(jobType);
            AccessTools.Field(jobType, "pawn").SetValue(job, pawn);
            AccessTools.Field(jobType, "initialized").SetValue(job, true);
            AccessTools.Field(jobType, "isThingJob").SetValue(job, true);
            ((IList)AccessTools.Field(jobsType, "jobs").GetValue(queue)).Add(job);
            AccessTools.Method(jobsType, "UpdateCount").Invoke(queue,null);
            return queue;
        }
        // ForcedJob.TypeScores requires the vanilla buildable defs even for an empty queue.
        var keys = PatchProcessor.ReadMethodBody(jobType.TypeInitializer)
            .Select(i=>i.Value).OfType<System.Reflection.FieldInfo>().Distinct()
            .Where(f=>f.IsStatic && typeof(BuildableDef).IsAssignableFrom(f.FieldType) && f.GetValue(null)==null).ToList();
        try
        {
            ushort id=1;
            foreach(var key in keys)
            {
                var def=(Def)Dummy(key.FieldType);
                def.defName=key.Name;
                def.shortHash=id++;
                key.SetValue(null,def);
            }
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(jobType.TypeHandle);
        }
        finally { foreach(var key in keys) key.SetValue(null,null); }
        var pending = Queue();
        jobsField.SetValue(pawn.thinker, pending);
        ((IDictionary)store.GetValue(work))[pawn] = pending;

        var next = AccessTools.Method(jobType, "ContinueJob");
        h.Patch(AccessTools.PropertyGetter(typeof(Prefs),"LogVerbose"),prefix:new HarmonyMethod(typeof(TestStub),nameof(TestStub.Offline)));
        h.Patch(AccessTools.Method("RimWorld.PawnAttackGizmoUtility:CanOrderPlayerPawn"),
            prefix:new HarmonyMethod(typeof(Behavior),nameof(Controllable)));
        // The isolated map has no ThingGrid, so native thing expansion finds no new targets.
        h.Patch(AccessTools.Method(workType, "RemoveForcedJob"),prefix:new HarmonyMethod(typeof(Behavior),nameof(CountRemovals)));
        h.Patch(AccessTools.Method(workType, "ExposeData"),postfix:new HarmonyMethod(startup,"ForcedWork_ExposeData_Postfix"));
        h.Patch(next,prefix:new HarmonyMethod(startup,"ContinueJob_Prefix"),finalizer:new HarmonyMethod(startup,"ContinueJob_Finalizer"));
        TestStub.Host = TestStub.Session = true;
        string path = Path.Combine(Path.GetTempPath(), "achtung-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(path, "<root><joblist><keys/><values/></joblist></root>");
            Scribe.loader.InitLoading(path);
            work.ExposeData();
            Scribe.loader.crossRefs.RegisterForCrossRefResolve(work);
            Scribe.loader.initer.RegisterForPostLoadInit(work);
            Scribe.loader.FinalizeLoading();
        }
        finally
        {
            if(Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
            if(File.Exists(path)) File.Delete(path);
        }
        Check(((IDictionary)store.GetValue(work)).Count == 0, "Scribe cleared the authoritative queue in place");
        Check(ReferenceEquals(jobsField.GetValue(pawn.thinker),pending), "native load left a stale pawn queue");
        attempts=0;
        var result = next.Invoke(null, new object[]{pawn, JobCondition.Succeeded});
        Check(result is false && attempts == 0, "host exits a cleared queue without retrying its removal");
        var get = AccessTools.Method(workType, "GetForcedJob");
        Check(get.Invoke(work,new object[]{pawn})==null && ((IDictionary)store.GetValue(work)).Count==0,
            "a stale queue cannot recreate removed work");

        var replacement = Queue();
        var replacementJob = ((IList)AccessTools.Field(jobsType, "jobs").GetValue(replacement))[0];
        AccessTools.Field(jobType, "initialized").SetValue(replacementJob, false);
        ((IDictionary)store.GetValue(work))[pawn] = replacement;
        jobsField.SetValue(pawn.thinker, pending);
        next.Invoke(null,new object[]{pawn,JobCondition.Succeeded});
        Check(attempts==0 && ReferenceEquals(jobsField.GetValue(pawn.thinker),replacement)
            && ReferenceEquals(get.Invoke(work,new object[]{pawn}),replacementJob)
            && (bool)AccessTools.Field(jobType,"initialized").GetValue(replacementJob),
            "host resumes the replacement queue and preserves its first job");

        var prefix=AccessTools.Method(startup,"ContinueJob_Prefix");
        jobsField.SetValue(pawn.thinker, pending);
        TestStub.Host=false;
        prefix.Invoke(null,new object[]{pawn,null});
        Check(ReferenceEquals(jobsField.GetValue(pawn.thinker),pending),"guests do not repair authoritative work");
        TestStub.Session=false;
        prefix.Invoke(null,new object[]{pawn,null});
        Check(ReferenceEquals(jobsField.GetValue(pawn.thinker),pending),"single player does not enter host reconciliation");
        instance.SetValue(null,null);
    }
}
