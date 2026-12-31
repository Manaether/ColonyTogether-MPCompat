using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

static class StockChecks
{
    internal static void Run(Action<bool,string> check,bool ct)
    {
        var type=Assembly.Load("Aetherion.CaravanPlanning").GetType("Aetherion.CaravanPlanning.StockView", true);
        object Call(string method, params object[] args)=>AccessTools.Method(type,method).Invoke(null,args);
        object window=new();
        Thing Item(string label,int id,ThingCategory category=ThingCategory.Item)
        {
            var item=(Thing)RuntimeHelpers.GetUninitializedObject(typeof(ThingWithComps));
            item.def=new ThingDef {label=label,category=category};
            item.thingIDNumber=id;
            return item;
        }
        var a=Item("Z",1);var b=Item("A",2);var c=Item("A",3);
        var all=new List<Thing>{a,Item("Wall",4,ThingCategory.Building),b,c};
        List<Thing> Items()=> (List<Thing>)Call("Candidates",all,window);
        var initial=Items();
        check(initial.SequenceEqual(new[]{a,b,c}) && ReferenceEquals(initial,Items()),"reuses item candidates without other map things");
        Func<Thing,string> label=t=>t.def.label;
        List<Thing> Sort(IEnumerable<Thing> source)=> (List<Thing>)Call("Sorted",source,label,window);
        var sorted=Sort(initial);
        check(sorted.SequenceEqual(new[]{b,c,a}) && ReferenceEquals(sorted,Sort(initial)),"stable stock order reused for unchanged membership");
        check(Sort(initial.Where(t=>t!=b)).SequenceEqual(new[]{c,a}),"ownership eligibility changes visible without stock mutation");
        all[2]=Item("Y",5);
        check(Items()[1]==all[2] && Sort(Items()).SequenceEqual(new[]{c,all[2],a}),"same-size item replacement invalidates source and sort");
        a.def.label="B";
        check(Sort(Items()).SequenceEqual(new[]{c,a,all[2]}),"changed labels invalidate sort order");
        all.Clear();
        check(Items().Count==0 && Sort(Items()).Count==0,"empty map clears stock");
        if(!ct)return;
        var h=new Harmony("probe.stock");
        Call("Install",h);
        foreach(var (target,method) in new[]{("EventRoomTradeWindow","Refresh"),("MmoTradeWindow","DoWindowContents")})
            check(Harmony.GetPatchInfo(AccessTools.Method(AccessTools.TypeByName("ColonyTogether."+target),method))?.Owners.Contains(h.Id)==true,"eligible items scoped to "+target);
        check(Harmony.GetPatchInfo(AccessTools.Method(AccessTools.TypeByName("ColonyTogether.MmoTrade"),"Offerable"))?.Owners.Contains(h.Id)!=true,"server stock query unchanged");
    }
}
