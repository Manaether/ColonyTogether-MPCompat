using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

internal static class PolicyMenus
{
    private static object policyGame;
    public static bool Current(ref object __result) { __result=policyGame; return false; }

    internal static void Run()
    {
        int count=0;
        void Check(bool success,string name)
        {
            if(!success)throw new Exception(name);
            Console.WriteLine("OK "+name);count++;
        }
        var ws=Environment.GetEnvironmentVariable("RW_WS");
        var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
        Type Ct(string name)=>ct.GetType("ColonyTogether."+name,true);
        var game=Ct("ColonyPolicyGame");
        var book=Activator.CreateInstance(Ct("ColonyPolicyBook"));
        policyGame=RuntimeHelpers.GetUninitializedObject(game);
        AccessTools.Field(game,"Book").SetValue(policyGame,book);
        var h=new Harmony("isolated.policy.menus");
        h.Patch(AccessTools.PropertyGetter(game,"Current"),prefix:new HarmonyMethod(typeof(PolicyMenus),nameof(Current)));
        var data=Activator.CreateInstance(Ct("SettlementData"));
        ((System.Collections.IList)AccessTools.Field(data.GetType(),"Sites").GetValue(data)).Add(Activator.CreateInstance(Ct("SettlementRecord")));
        var settings=(Dictionary<string,int>)AccessTools.Field(data.GetType(),"Settings").GetValue(data);
        var visible=AccessTools.Method(Ct("OwnershipRule"),"PolicyVisible")
            .CreateDelegate<Func<int,string,int,bool>>(data);
        var types=new[]{"food","drug","reading","apparel"};
        foreach(string kind in types)
        {
            foreach(var pair in new[]{(1,64),(2,128),(3,192)})
                AccessTools.Method(book.GetType(),"AddTemplate").Invoke(book,new object[]{pair.Item1,kind,1,pair.Item2});
            settings[$"policy-{kind}:0:64"]=1;
            settings[$"policy-{kind}:0:128"]=2;
            settings[$"policy-{kind}:0:65"]=1;
        }
        Check(visible(1,"food",192)&&visible(1,"food",1)&&!visible(1,"food",128),"CT exposes ownerless templates and retired copies");
        foreach(var name in new[]{"LfsAssign","LfsAnimals","LfsInspectorTabs","LfsColonistCard"})
        {
            string mod="MPCompat_"+name;
            var assembly=Assembly.LoadFrom($"{mod}/Assemblies/{mod}.dll");
            var bridge=assembly.GetType(mod+".PolicyBridge",true);
            AccessTools.Method(bridge,"Init").Invoke(null,null);
            Check((bool)AccessTools.Property(bridge,"HasBridge").GetValue(null) &&
                new[]{"ownerFunc","currentDefaultFunc"}.All(k=>AccessTools.Field(bridge,k).GetValue(null)!=null),
                name+" binds installed CT policy API");
            void Bind(string key,Delegate value)=>AccessTools.Field(bridge,key).SetValue(null,value);
            bool active=true;
            int acting=1;
            Policy currentDefault=null;
            Bind("enabledGetter",(Func<bool>)(()=>active));
            Bind("visibleFunc",(Func<string,int,int,bool>)((k,id,g)=>visible(g,k,id)));
            Bind("actingGetter",(Func<int>)(()=>acting));
            Bind("ownerFunc",(Func<Pawn,int>)(_=>2));
            Bind("currentDefaultFunc",(Func<string,Policy>)(_=>currentDefault));
            var method=AccessTools.Method(bridge,"FilterPolicies").MakeGenericMethod(typeof(Policy));
            var pawn=(Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            var source=new[]{1,64,128,192,65,11}.Select(id=>{
                var p=(Policy)RuntimeHelpers.GetUninitializedObject(typeof(FoodPolicy));
                p.id=id;p.label="same label";return p;
            }).ToList();
            List<Policy> List(string kind="food",Pawn inspected=null,Policy current=null)=>
                (List<Policy>)method.Invoke(null,new object[]{source,kind,inspected,current});
            bool Match(List<Policy> list,params int[] expected)=>list.Select(p=>p.id).SequenceEqual(expected);
            TestStub.Session=true;
            foreach(string kind in types)
                Check(Match(List(kind),64,65,11),name+" "+kind+" keeps local copy, custom and shared");
            Check(Match(List("food",pawn,source[2]),64,65,11),name+" inspecting a foreign pawn cannot switch colony");
            currentDefault=source[2];
            Check(Match(List(),64,65,11),name+" stale foreign default cannot bypass ownership");
            currentDefault=source[0];
            Check(Match(List(),1,64,65,11),name+" current shared default remains available");
            currentDefault=null;acting=2;
            Check(Match(List(),128,11),name+" acting colony changes immediately");
            acting=1;source.RemoveAt(1);
            Check(Match(List(),1,65,11),name+" missing local replacement retains source");
            Check(Match(source,1,128,192,65,11),name+" source list stays intact");
            active=false;
            Check(ReferenceEquals(List(),source),name+" shared game unchanged");
            active=true;TestStub.Session=false;
            Check(ReferenceEquals(List(),source),name+" solo unchanged");
        }
        // Probe the installed methods, without constructing a Unity window or starting a server.
        var core=Assembly.LoadFrom(Path.Combine(ws,"3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll"));
        Assembly Lfs(string id,string file)=>Assembly.LoadFrom(Path.Combine(ws,id,"Versions/1.7/Assemblies",file+".dll"));
        var assign=Lfs("3852278467","UIRethemedAssign");
        var startup=Assembly.LoadFrom("MPCompat_LfsAssign/Assemblies/MPCompat_LfsAssign.dll").GetType("MPCompat_LfsAssign.Startup",true);
        var install=AccessTools.Method(startup,"InstallLists");
        Check(install!=null,"Assign filters attach to display methods");
        install.Invoke(null,new object[]{h,assign.GetType("UIRethemed.Assign.PolicyKind",true)});
        Type Ui(string type)=>assign.GetType("UIRethemed.Assign."+type,true);
        foreach(var (view,method) in new[]{("AssignTable","PolicyChoices"),("PolicyPanel","TrayHeight"),
            ("PolicyPanel","KindTray"),("PolicyWindow","List"),("PolicyWindow","First")})
        {
            var m=AccessTools.Method(Ui(view),method);
            var patched=PatchProcessor.GetCurrentInstructions(m);
            Check(patched.Count(i=>i.Calls(AccessTools.Method(startup,"Display")))==1,view+"."+method+" filters once");
        }
        Check(Harmony.GetPatchInfo(AccessTools.Method(Ui("PolicyWindow"),"Taken"))==null &&
              Harmony.GetPatchInfo(AccessTools.Method(Ui("AssignEdits+Snapshot"),"ApplyTo"))==null &&
              Harmony.GetPatchInfo(AccessTools.PropertyGetter(Ui("PolicyKind+FoodKind"),"Policies"))==null,
              "global data, undo and name validation unchanged");
        var kindObject=RuntimeHelpers.GetUninitializedObject(Ui("PolicyKind+FoodKind"));
        var policies=new List<Policy>();
        foreach(int id in new[]{1,64,128,192,11})
        {
            var item=(Policy)RuntimeHelpers.GetUninitializedObject(typeof(FoodPolicy));
            item.id=id;
            policies.Add(item);
        }
        int colony=1;
        var assignBridge=startup.Assembly.GetType("MPCompat_LfsAssign.PolicyBridge",true);
        // Use the fixture's live settings rather than loading CT's desktop options in a console process.
        AccessTools.Field(assignBridge,"rulesGetter").SetValue(null,(Func<object>)(()=>data));
        AccessTools.Field(assignBridge,"actingGetter").SetValue(null,(Func<int>)(()=>colony));
        var display=AccessTools.Method(startup,"Display");
        IReadOnlyList<Policy> Rows()=>(IReadOnlyList<Policy>)display.Invoke(null,new object[]{policies,kindObject});
        TestStub.Session=true;
        var state=new object[]{null};
        AccessTools.Method(startup,"EnterPanel").Invoke(null,state);
        var first=Rows();
        Check(first.Select(p=>p.id).SequenceEqual(new[]{64,11}) && ReferenceEquals(first,Rows()),
            "Assign tray and height reuse one filtered list");
        colony=2;
        Check(Rows().Select(p=>p.id).SequenceEqual(new[]{128,11}),"no cross-colony cache reuse");
        AccessTools.Method(startup,"LeavePanel").Invoke(null,state);
        colony=1;
        settings["policy-food:0:11"]=2;
        AccessTools.Method(startup,"EnterPanel").Invoke(null,state);
        Check(Rows().Select(p=>p.id).SequenceEqual(new[]{64}),"new draw picks up ownership changes at same count");
        AccessTools.Method(startup,"LeavePanel").Invoke(null,state);
        TestStub.Session=false;
        Check(ReferenceEquals(policies,Rows()),"offline display returns original source");
        var raw=AccessTools.PropertyGetter(typeof(FoodRestrictionDatabase),"AllFoodRestrictions");
        var wrapped=AccessTools.Method(Ct("ColonyModPolicyLists"),"Food");
        foreach(var (mod,hook) in new[]{("LfsAnimals","ReplaceFoodPolicies_Transpiler"),
            ("LfsInspectorTabs","OpenFoodMenu_Transpiler"),("LfsColonistCard","CareFood")})
        {
            var target=Assembly.LoadFrom($"MPCompat_{mod}/Assemblies/MPCompat_{mod}.dll").GetType($"MPCompat_{mod}.Startup",true);
            var (id,file,type,methodName)=mod switch
            {
                "LfsAnimals"=>("3831602102","UIRethemedAnimals","Animals.BatchChanges","FoodPolicyChoices"),
                "LfsInspectorTabs"=>("3825029855","UIRethemed","InspectorTabs.HealthTab","OpenFoodMenu"),
                _=>("3828206639","UIRethemedColonistCard","ColonistCard.CareButtons","FoodOptions")
            };
            var native=AccessTools.DeclaredMethod(Lfs(id,file).GetType("UIRethemed."+type,true),methodName);
            h.Patch(native,transpiler:new HarmonyMethod(Ct("ColonyModPolicyLists"),"Transpiler"));
            Check(PatchProcessor.GetCurrentInstructions(native).Count(i=>i.Calls(wrapped))==1,mod+" CT wrapped menu");
            h.Patch(native,transpiler:new HarmonyMethod(target,hook));
            Check(PatchProcessor.GetCurrentInstructions(native).Count(i=>i.Calls(AccessTools.Method(target,"VisibleFoodPolicies")))==1,
                mod+" installed menu filtered once after CT");
            foreach(var getter in new[]{raw,wrapped})
            {
                var instructions=new[]{new CodeInstruction(System.Reflection.Emit.OpCodes.Call,getter)};
                var output=(IEnumerable<CodeInstruction>)AccessTools.Method(target,hook).Invoke(null,new object[]{instructions});
                Check(output.Count(i=>i.operand is MethodInfo m && m.Name=="VisibleFoodPolicies")==1,
                    mod+" consumes "+getter.Name);
            }
        }
        Console.WriteLine($"PASS {count} isolated policy menu checks");
    }
}
