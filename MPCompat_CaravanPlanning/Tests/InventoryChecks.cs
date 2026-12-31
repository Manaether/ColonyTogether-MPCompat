using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

static class InventoryChecks
{
    static int comparisons;
    public static bool Match(Thing __0, Thing __1, ref bool __result)
    {
        comparisons++;
        __result = ReferenceEquals(__0.def, __1.def) && __0.stackCount == __1.stackCount;
        return false;
    }

    internal static void Run(Action<bool,string> check)
    {
        var type=Assembly.Load("Aetherion.CaravanPlanning").GetType("Aetherion.CaravanPlanning.InventoryPass", true);
        object Call(string method,params object[] args)=>AccessTools.Method(type,method).Invoke(null,args);
        Call("Install", new Harmony("probe.inventory"));
        int nextId=0;
        Thing Item(ThingDef def,int size=1,Type t=null)
        {
            var thing=(Thing)RuntimeHelpers.GetUninitializedObject(t??typeof(ThingWithComps));
            thing.thingIDNumber=++nextId;
            thing.def=def;
            thing.stackCount=size;
            return thing;
        }
        var defs=Enumerable.Range(0,512).Select(i=>new ThingDef()).ToArray();
        var stacks=Enumerable.Range(0,4096).Select(i=>Item(defs[i%512],1+i/512%2)).ToArray();
        var h=new Harmony("probe.match");
        h.Patch(AccessTools.Method(typeof(TransferableUtility),"TransferAsOne"),prefix:new HarmonyMethod(typeof(InventoryChecks),nameof(Match)));
        var add=AccessTools.Method(typeof(Dialog_FormCaravan),"AddToTransferables");
        var dialog=(Dialog_FormCaravan)RuntimeHelpers.GetUninitializedObject(typeof(Dialog_FormCaravan));
        int[] Load()
        {
            dialog.transferables=new();
            comparisons=0;
            foreach(var t in stacks) add.Invoke(dialog,new object[]{t,false});
            return dialog.transferables.SelectMany(r=>r.things.Select(t=>Array.IndexOf(stacks,t))).ToArray();
        }
        var before=Load();
        var full=comparisons;
        object[] scope={null};
        Call("StartBuild",scope);
        var after=Load();
        int reduced=comparisons;
        Call("EndBuild",scope);
        check(dialog.transferables.Count==1024 && before.Length==4096 && before.SequenceEqual(after),"same rows, first match and stack order for 4096 stacks");
        check(reduced<full/100,$"row matching comparisons {full} -> {reduced}");
        Load();
        check(comparisons==full,"index discarded after rebuild");
        var rows=dialog.transferables;
        var pawn=new TransferableOneWay {things={Item(new ThingDef(),1,typeof(Pawn))}};
        var bed=new TransferableOneWay {things={Item(new ThingDef(),1,typeof(Building_Bed))}};
        var food=new TransferableOneWay {things={Item(new ThingDef {ingestible=new IngestibleProperties()})}};
        rows.Add(pawn);rows.Add(bed);rows.Add(food);
        Call("StartSelection",dialog,null);
        List<TransferableOneWay> Read(string method)=>(List<TransferableOneWay>)Call(method,rows);
        check(Read("Pawns").SequenceEqual(new[]{pawn}) && Read("Beds").SequenceEqual(new[]{bed}) && Read("Supplies").Contains(food),
            "escort, travel bed and provision candidates exclude unrelated cargo");
        check(Read("Beds")[0].things[0].stackCount==1 && Read("Pawns").Count==1,"same selection reads current rows");
        Call("EndSelection",new object[]{null});
        check(ReferenceEquals(rows,Read("Pawns")),"no restricted list outside selection");
        Call("StartSelection",dialog,null);
        var candidates = Read("Supplies");
        var listVersion = AccessTools.Field(candidates.GetType(), "_version");
        int Revision() => (int)listVersion.GetValue(candidates);
        Call("EndSelection",new object[]{null});
        int revision = Revision();
        food.ForceTo(1);
        Call("StartSelection",dialog,null);
        check(ReferenceEquals(candidates, Read("Supplies")) && Revision() == revision && Read("Supplies").Contains(food) && food.CountToTransfer == 1,
            "quantity-only edits reuse candidate groups and keep counts live");
        Call("EndSelection",new object[]{null});
        rows.Reverse();
        Call("StartSelection",dialog,null);
        check(Revision() > revision && Read("Pawns").Single() == pawn, "row reorder rebuilds groups");
        Call("EndSelection",new object[]{null});
        rows.Reverse();
        rows[0].things[1]=bed.things[0];
        rows.Remove(pawn);
        bed.things[0].stackCount=7;
        Call("StartSelection",dialog,null);
        check(Read("Pawns").Count==0 && Read("Beds").SequenceEqual(new[]{rows[0],bed}) && Read("Beds")[1].things[0].stackCount==7,
            "changed stack membership, pawn removal and bed count visible on next selection");
        Call("EndSelection",new object[]{null});
        foreach(var method in new[]{"CalculateAndRecacheTransferables","AddToTransferables","SelectApproximateBestTravelSupplies","Notify_TransferablesChanged"})
            check(Harmony.GetPatchInfo(AccessTools.Method(typeof(Dialog_FormCaravan),method))?.Owners.Contains("probe.inventory")==true,"inventory hook "+method);
    }
}
