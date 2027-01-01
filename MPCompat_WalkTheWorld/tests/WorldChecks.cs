using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_WalkTheWorld;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class WorldChecks
{
    private static int over, entries;
    private static Map target;
    private static bool allowed;
    private static bool Over(ref PlanetTile __result) { __result=(PlanetTile)over;return false; }
    private static bool Valid(ref bool __result) { __result=allowed;return false; }
    private static bool Enter(Caravan __0,Map __1)
    {
        if(__0.PawnsListForReading.Count!=2 || __1!=target)throw new Exception("incomplete party");
        entries++;Stubs.Here=target;Stubs.World.AllWorldObjects.Remove(__0);return false;
    }

    internal static void Run(Action<bool,string> check,Harmony h,Assembly wt,Camp camp,Map origin)
    {
        void Hook(MethodBase m,string stub)=>h.Patch(m,prefix:new HarmonyMethod(typeof(WorldChecks),stub));
        var buttons=AccessTools.Method(wt.GetType("WalkTheWorld.HarmonyPatches.WorldObject_GetGizmos_Patch",true),"Postfix");
        check(Harmony.GetPatchInfo(buttons)?.Postfixes.Any(p=>p.owner==Startup.Id)==true,"native world command hook installed");
        var removal=AccessTools.Method(camp.GetType(),"ShouldRemoveMapNow");
        check(Harmony.GetPatchInfo(removal)?.Prefixes.Any(p=>p.owner==Startup.Id)==true,"native exploration cleanup hook installed");
        Hook(AccessTools.Method(typeof(WorldCommands),"Over"),nameof(Over));
        Hook(AccessTools.Method(typeof(WorldCommands),"ValidTerrain"),nameof(Valid));
        Hook(AccessTools.Method(typeof(CaravanEnterMapUtility),"Enter",new[]{typeof(Caravan),typeof(Map),
            typeof(CaravanEnterMode),typeof(CaravanDropInventoryMode),typeof(bool),typeof(Predicate<IntVec3>)}),nameof(Enter));
        var c=(Caravan)RuntimeHelpers.GetUninitializedObject(typeof(Caravan));
        c.ID=163;
        var list=new ThingOwner<Pawn>(c);
        list.InnerListForReading.AddRange(Stubs.Pawns);
        AccessTools.Field(typeof(Caravan),"pawns").SetValue(c,list);
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(c,Faction.OfPlayer);
        AccessTools.Field(typeof(WorldObject),"tile").SetValue(c,(PlanetTile)47);
        Stubs.World.AllWorldObjects.Add(c);
        Stubs.Here=null;Stubs.Battle=null;Stubs.Unowned=false;
        var ids=new[]{11,22};
        int Click()=>WorldCommands.WalkTile(163,47,ids);
        over=47;allowed=true;
        Stubs.Host=false;
        var display=buttons.DeclaringType.GetNestedTypes(BindingFlags.NonPublic)
            .Single(t=>AccessTools.Field(t,"caravan")!=null && t.Name.Contains("DisplayClass"));
        var closure=RuntimeHelpers.GetUninitializedObject(display);
        AccessTools.Field(display,"caravan").SetValue(closure,c);
        var native=AccessTools.Method(display,"<Postfix>b__2").CreateDelegate<Action>(closure);
        var original=(Command_Action)RuntimeHelpers.GetUninitializedObject(typeof(Command_Action));
        var unrelated=(Command_Action)RuntimeHelpers.GetUninitializedObject(typeof(Command_Action));
        Action untouched=()=>{};
        unrelated.action=untouched;original.action=native;
        // The 1.6 iterator references UnityEngine.CoreModule. Exercise the installed
        // wrapper on its actual delegate without rendering Unity textures in the probe.
        IEnumerable<Gizmo> Wrapped()
        {
            object[] values={c,new Gizmo[]{unrelated,original}};
            AccessTools.Method(typeof(WorldCommands),"Wrap").Invoke(null,values);
            return (IEnumerable<Gizmo>)values[1];
        }
        Stubs.Session=false;
        check(Wrapped().Take(2).Last()==original && original.action==native,"solo keeps WTW's original caravan action");
        Stubs.Session=true;
        check(Wrapped().Take(2).Last()==original && original.action.Target is WorldCommands && unrelated.action==untouched,
            "real WTW callback replaced in MP without altering unrelated gizmos");
        var localContext = new Harmony("isolated.wtw.world.context");
        CameraChecks.InstallLocalContext(localContext);
        try { original.action(); }
        finally { localContext.UnpatchAll(localContext.Id); }
        check(Stubs.Payload is [163,47,int[] members] && ids.SequenceEqual(members),"caravan client binds tile, caravan and current party");
        check(Click()<0,"guest cannot execute world entry");
        Stubs.Host=true;
        over=48;
        check(Click()==-20,"caravan crossing tile boundary cancels entry");
        over=47;allowed=false;
        check(Click()<0,"non-surface, impassable and landmark terrain rejected");
        allowed=true;Stubs.Foreign=true;
        check(Click()<0,"foreign caravan passenger rejected");
        Stubs.Foreign=false;
        check(WorldCommands.WalkTile(163,47,new[]{11,33})<0,"changed caravan roster rejected");
        check(WorldCommands.WalkTile(163,47,new[]{11,11})<0,"duplicate passenger rejected");
        var obstacle=(Camp)RuntimeHelpers.GetUninitializedObject(typeof(Camp));
        AccessTools.Field(typeof(WorldObject),"tile").SetValue(obstacle,(PlanetTile)47);
        Stubs.World.AllWorldObjects.Add(obstacle);
        check(Click()<0 && entries==0,"another world object blocks caravan entry before generation");
        Stubs.World.AllWorldObjects.Remove(obstacle);
        check(!ArrivalGate.UnsafeDelay(false,true,true) && ArrivalGate.UnsafeDelay(true,true,false) &&
            ArrivalGate.UnsafeDelay(true,false,true) && !ArrivalGate.UnsafeDelay(true,false,false),
            "immediate visits remain available, paced visits and stopped paced targets require native travel");
        target=origin;origin.info.parent=camp;origin.uniqueID=84;Stubs.Battle=origin;
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(camp,Faction.OfPlayer);
        Stubs.World.AllWorldObjects.Add(camp);
        Stubs.Unowned=true;
        check(Click()<0,"unowned loaded exploration camp refused");
        Stubs.Unowned=false;
        Stubs.OnRecheck=()=>over=48;
        check(Click()<0 && entries==0,"host revalidates the caravan tile before entry");
        over=47;
        check(Click()==84 && entries==1,"one intact caravan enters its loaded exploration map");
        check(Click()<0 && entries==1,"removed caravan cannot be entered twice");
        Stubs.World.AllWorldObjects.Remove(camp);
        Stubs.World.AllWorldObjects.Add(c);
        Stubs.Battle=null;Stubs.Here=null;
        Stubs.NewExploration=origin;
        int generated=Stubs.Generations;
        check(Click()==84 && entries==2 && Stubs.Generations==generated+1 &&
            Stubs.Here==origin && camp.Faction==Faction.OfPlayer,
            "caravan creates one owned exploration map before entering it");
        check(Startup.Travel(origin,48,ids)==77 && Stubs.Here!=origin,
            "a caravan party can immediately walk out of its generated exploration map");
        Stubs.NewExploration=null;
        Stubs.Here=origin;
        check(WorldCommands.WalkTile(163,47,Enumerable.Range(1,129).ToArray())==-1,
            "rejects oversized caravan requests at the CT codec limit");
        check(!WorldCommands.CanAbandon(camp),"even the owning player cannot abandon an occupied exploration map");
        var tasked=AccessTools.Field(camp.GetType(),"TaskedToRemove");
        tasked.SetValue(camp,true);
        object[] args={true};
        check(removal.Invoke(camp,args) is false && args[0] is false && tasked.GetValue(camp) is false,
            "returning player pawns cancel pending removal of an exploration map");
        var spawned=AccessTools.Field(typeof(MapPawns),"pawnsSpawned");
        var saved=spawned.GetValue(origin.mapPawns);
        spawned.SetValue(origin.mapPawns,new List<Pawn>());
        check(WorldCommands.CanAbandon(camp),"own empty camp retains its confirmation");
        WorldCommands.RememberCamp(camp);
        tasked.SetValue(camp,true);
        args[0]=false;
        check(removal.Invoke(camp,args) is true && args[0] is true,"confirmed unoccupied camp uses the native removal result");
        WorldCommands.RememberCamp(camp);
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(camp,Stubs.Town.Faction);
        tasked.SetValue(camp,true);
        check(removal.Invoke(camp,args) is false && args[0] is false && tasked.GetValue(camp) is false,
            "ownership changing during abandonment prevents removal");
        spawned.SetValue(origin.mapPawns,saved);
        AccessTools.Field(typeof(WorldObject),"factionInt").SetValue(camp,null);
        check(!WorldCommands.CanAbandon(camp),"a neutral exploration map cannot be abandoned by an arbitrary colony");
        Stubs.World.AllWorldObjects.Remove(camp);
        origin.info.parent=Stubs.Town;origin.uniqueID=33;
    }
}
