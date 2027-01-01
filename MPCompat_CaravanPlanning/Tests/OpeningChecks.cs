using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

static class OpeningChecks
{
    static Func<bool> busy;
    static bool recording, fail;
    static int local, captured;
    static bool Recording(ref bool __result) { __result=recording; return false; }
    static void Observe()
    {
        if(busy()) captured++; else local++;
        if(fail) throw new InvalidDataException("lookup test");
    }

    internal static void Run(Action<bool,string> check,bool withCt)
    {
        var asm=Assembly.Load("Aetherion.CaravanPlanning");
        var type=asm.GetType("Aetherion.CaravanPlanning.InventoryPass",true);
        var h=new Harmony("probe.lookups");
        var opening=asm.GetType("Aetherion.CaravanPlanning.Opening");
        var binding=asm.GetType("Aetherion.CaravanPlanning.LocalLookups");
        void Install(Type t)
        {
            if(t!=null) AccessTools.Method(t,"Install").Invoke(null,new object[]{h});
        }
        Install(opening);
        if(!withCt)
        {
            Install(binding);
            check(binding!=null && !PatchProcessor.GetCurrentInstructions(AccessTools.Method(typeof(Dialog_FormCaravan),
                "SelectApproximateBestTravelSupplies")).Any(i=>i.operand is MethodInfo m && m.DeclaringType==binding),
                "without CT the native supply calls remain");
            return;
        }

        var calls=AccessTools.TypeByName("ColonyTogether.GenericGameCalls");
        var ui=AccessTools.Field(calls,"InGui");
        var click=AccessTools.Field(calls,"ClickPass");
        var lookups=AccessTools.Field(calls,"OwnLookups");
        busy=AccessTools.Method(AccessTools.TypeByName("ColonyTogether.GameCallHookEntry"),"Busy").CreateDelegate<Func<bool>>();
        h.Patch(AccessTools.PropertyGetter(calls,"Recording"),prefix:new HarmonyMethod(typeof(OpeningChecks),nameof(Recording)));
        Install(binding);
        foreach(var method in new[]{AccessTools.Method(typeof(TransferableUtility),"TransferAsOne"),
            AccessTools.Method(typeof(Transferable),"AdjustTo")})
            h.Patch(method,prefix:new HarmonyMethod(typeof(OpeningChecks),nameof(Observe)){priority=Priority.First});

        var dialog=(Dialog_FormCaravan)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_FormCaravan));
        var def=new ThingDef {category=ThingCategory.Item};
        Thing Item(int id)
        {
            var item=(Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
            item.def=def;item.stackCount=1;item.thingIDNumber=id;return item;
        }
        var add=AccessTools.Method(typeof(Dialog_FormCaravan),"AddToTransferables");
        var start=AccessTools.Method(type,"StartBuild");
        var end=AccessTools.Method(type,"EndBuild");
        void Build(int count=2)
        {
            dialog.transferables=new();
            object[] state={null};
            start.Invoke(null,state);
            try
            {
                add.Invoke(dialog,new object[]{Item(1),false});
                for (int i=2;i<=count;i++) add.Invoke(dialog,new object[]{Item(i),i==2});
            }
            finally { end.Invoke(null,state); }
        }
        try
        {
            ui.SetValue(null,1);click.SetValue(null,true);recording=true;
            check(busy(),"CT captures a normal GUI action");
            Build();
            check(local>=2 && captured==0 && dialog.transferables.Single().CountToTransfer==1,
                "same row and quantity without CT captures during matching and reform preselection");
            var row=dialog.transferables.Single();
            row.AdjustTo(2);
            check(captured==1 && row.CountToTransfer==2 && busy(),"manual edits still enter CT");
            recording=false;
            int previous=local;
            Build();
            check(previous==local && captured>=3,"outside recording the mod never changes CT lookup state");
            int baseCount=captured;
            Build(1024);
            int work=captured-baseCount;
            recording=true;
            previous=local;
            baseCount=captured;
            Build(1024);
            check(work>=1024 && local-previous==work && captured==baseCount &&
                dialog.transferables.Single().things.Count==1024 && dialog.transferables[0].CountToTransfer==1,
                $"simulated input with 1024 stacks: CT capture gate entries {work} -> 0, same quantities");
            var autoRow=dialog.transferables.Single();
            var set=AccessTools.Method(binding,"SetAmount");
            var increment=AccessTools.Method(binding,"AddAmount");
            set.Invoke(null,new object[]{autoRow,0});
            increment.Invoke(null,new object[]{autoRow,1});
            check(autoRow.CountToTransfer==1 && captured==baseCount && busy(),
                "automatic supplies still use the real row bounds and release lookup state");
            fail=true;
            bool failed=false;
            try { Build(); } catch(TargetInvocationException ex) when(ex.InnerException is InvalidDataException){failed=true;}
            finally { fail=false; }
            check(failed && busy() && (int)lookups.GetValue(null)==0,"a failed comparison restores command capture");
            fail=true;
            try { set.Invoke(null,new object[]{autoRow,0}); failed=false; }
            catch(TargetInvocationException ex) when(ex.InnerException is InvalidDataException) {}
            finally { fail=false; }
            check(failed && busy() && (int)lookups.GetValue(null)==0,"a failed supply adjustment restores command capture");
            lookups.SetValue(null,2);
            Build();
            check((int)lookups.GetValue(null)==2,"nested CT lookup preserved");
            lookups.SetValue(null,0);
            foreach(var pair in new[]{("SelectApproximateBestTravelSupplies",4),("AddFoodItem",1),("AddOneIfMassAllows",1)})
                check(PatchProcessor.GetCurrentInstructions(AccessTools.Method(typeof(Dialog_FormCaravan),pair.Item1))
                    .Count(i=>i.operand is MethodInfo m && m.DeclaringType==binding)==pair.Item2,
                    "only automatic quantity call sites wrapped in "+pair.Item1);
            check(Harmony.GetPatchInfo(AccessTools.Method(typeof(Dialog_FormCaravan),"PostOpen"))?.Owners.Contains(h.Id)==true,
                "opening timer precedes first draw");
        }
        finally
        {
            recording=false;lookups.SetValue(null,0);click.SetValue(null,false);ui.SetValue(null,0);
            h.UnpatchAll(h.Id);
        }
    }
}
