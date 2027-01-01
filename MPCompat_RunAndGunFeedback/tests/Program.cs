using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_RunAndGunFeedback;
using RimworldMultiplayer.Api;
using UnityEngine;
using Verse;

static void Check(bool success, string message)
{
    if (!success) throw new Exception(message);
    Console.WriteLine("OK " + message);
}

var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
var nativeApi = typeof(Multiplayer).Assembly;
var apiV12 = Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll");
if (File.Exists(apiV12)) nativeApi = Assembly.LoadFrom(apiV12);
var nativeMultiplayer = nativeApi.GetType(typeof(Multiplayer).FullName, true);
var official = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/RunAndGunMultiplayer/Assemblies/RunAndGunMultiplayer.dll"))
    .GetType("RunAndGunMultiplayer.Startup", true);
var rag = Assembly.LoadFrom(Path.Combine(ws, "3562365100/1.7/Assemblies/RunAndGun.dll"));
var compType = rag.GetType("RunAndGun.CompRunAndGun", true);
var startup = typeof(Startup);
MethodInfo M(Type t, string n) => AccessTools.Method(t,n);
FieldInfo F(Type t, string n) => AccessTools.Field(t,n);
object Dummy(Type t) => RuntimeHelpers.GetUninitializedObject(t);
var request = M(official, "RequestToggle");
var buttons = M(official, "Buttons");
var host = M(official, "SetMovingFire");
var apiRequest = M(typeof(Multiplayer), "RequestAction");
Check(request.IsStatic && request.ReturnType==typeof(void)
    && request.GetParameters().Single().ParameterType==typeof(Pawn), "installed official native request binding");
Check(F(official,"action").FieldType==typeof(string) && F(official,"action").IsStatic
    && AccessTools.Property(compType,"isEnabled").PropertyType==typeof(bool), "official action id and component state");
var nativeRequest = M(nativeMultiplayer, "RequestAction");
Check(PatchProcessor.GetOriginalInstructions(request).Count(i=>i.Calls(nativeRequest))==1, "official request contains exactly one public RPC");

Check(PatchProcessor.GetOriginalInstructions(host).Any(i=>i.Calls(M(nativeMultiplayer,"ControlRefusal"))), "existing host action retains permission validation");
Check(buttons.ReturnType==typeof(IEnumerable<Gizmo>) && buttons.GetParameters().Select(x=>x.ParameterType)
    .SequenceEqual(new[]{typeof(IEnumerable<Gizmo>),typeof(Pawn)}), "official button wrapper binding");

var h=new Harmony("isolated.runandgun.feedback");
// Never start a real session or contact a server in the test process.
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"Available"),prefix:new HarmonyMethod(typeof(Stubs),"Unavailable"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"InSession"),prefix:new HarmonyMethod(typeof(Stubs),"InSession"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"IsHost"),prefix:new HarmonyMethod(typeof(Stubs),"IsHost"));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),"LocalPlayer"),prefix:new HarmonyMethod(typeof(Stubs),"LocalPlayer"));
h.Patch(AccessTools.Method(typeof(Multiplayer),"Player"),prefix:new HarmonyMethod(typeof(Stubs),"Player"));
h.Patch(M(typeof(Multiplayer),"CanControl"),prefix:new HarmonyMethod(typeof(Stubs),"CanControl"));
h.Patch(apiRequest,prefix:new HarmonyMethod(typeof(Stubs),"Rpc"));
h.Patch(AccessTools.PropertyGetter(typeof(Current),"Game"),prefix:new HarmonyMethod(typeof(Stubs),"Game"));
h.Patch(M(startup,"TryActual"),prefix:new HarmonyMethod(typeof(Stubs),"Actual"));

F(startup,"actionIdField").SetValue(null,F(official,"action"));
F(startup,"enabledProperty").SetValue(null,AccessTools.Property(compType,"isEnabled"));
F(startup,"compType").SetValue(null,compType);
F(startup,"officialAssembly").SetValue(null,official.Assembly);
F(official,"action").SetValue(null,"probe-existing-ct-action");
Check((bool)M(startup,"SameRequestContract").Invoke(null,new object[]{request,F(official,"action")}), "exact version-one two-argument native RPC guard");
var nativeAction = F(official, "action");
void RejectPayload(string description, Func<List<CodeInstruction>, int, bool> change)
{
    var instructions = PatchProcessor.GetOriginalInstructions(request);
    int actionLoad = instructions.FindIndex(i => i.opcode == OpCodes.Ldsfld && Equals(i.operand, nativeAction));
    Check(actionLoad >= 0 && change(instructions, actionLoad) &&
        !(bool)M(startup, "HasRequestPayload").Invoke(null, new object[] { instructions, nativeAction }),
        description);
}
RejectPayload("changed protocol version rejected", (code, start) => SetOpcode(code[start + 1], OpCodes.Ldc_I4_2));
RejectPayload("changed array length rejected", (code, start) => SetOpcode(code[start + 2], OpCodes.Ldc_I4_3));
RejectPayload("changed pawn payload slot rejected", (code, start) => SetOpcode(code[start + 5], OpCodes.Ldc_I4_1));
RejectPayload("changed pawn payload source rejected", (code, start) => SetOpcode(code[start + 6], OpCodes.Ldnull));
RejectPayload("changed state payload type rejected", (code, start) =>
{
    code[start + 11].operand = typeof(int);
    return true;
});
var unrelatedAssembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("UnrelatedApi"), AssemblyBuilderAccess.Run);
var unrelatedType = unrelatedAssembly.DefineDynamicModule("Test").DefineType(nativeMultiplayer.FullName, TypeAttributes.Public);
var unrelatedMethod = unrelatedType.DefineMethod(nativeRequest.Name, MethodAttributes.Public | MethodAttributes.Static,
    typeof(void), nativeRequest.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
unrelatedMethod.GetILGenerator().Emit(OpCodes.Ret);
var lookalikeRequest = M(unrelatedType.CreateType(), nativeRequest.Name);
RejectPayload("same API type and signature from unrelated assembly rejected", (code, start) =>
{
    code.Single(i => i.Calls(nativeRequest)).operand = lookalikeRequest;
    return true;
});
RejectPayload("multiple native calls rejected", (code, start) =>
{
    code.Insert(0, new CodeInstruction(OpCodes.Call, nativeRequest));
    return true;
});

static bool SetOpcode(CodeInstruction code, OpCode opcode)
{
    code.opcode = opcode;
    return true;
}

var ledger=F(startup,"Ledger").GetValue(null);
var lt=ledger.GetType();
void Scope(object game,int player,bool client,long time)=>M(lt,"Scope").Invoke(ledger,new object[]{game,player,client,time,2});
object Begin(int id,bool desired,long now)=>M(lt,"Begin").Invoke(ledger,new object[]{id,desired,now});
bool? Shown(int id,bool actual)=>(bool?)M(lt,"Shown").Invoke(ledger,new object[]{id,actual});
void Finish(object entry,bool completed)=>M(lt,"Finish").Invoke(ledger,new object[]{entry,completed});
var g=new object();
Scope(g,1,true,100);
var a=Begin(1,true,100); var b=Begin(2,false,100);
Check(a!=null && b!=null && Shown(1,false)==true && Shown(2,true)==false,"isolated simultaneous pending pawns");
Check(Begin(1,false,102)==null,"duplicate pending toggle suppressed");
Finish(a,true);
Check(Shown(1,false)==true,"ack before replication preserves requested visual");
Check(Shown(1,true)==null,"matching replicated state settles acknowledged request");
Finish(b,false);
Check(Shown(2,true)==null,"rejected/faulted request rolls back");
var old=Begin(1,false,200); Scope(g,1,true,5200);
Check(Shown(1,true)==null,"timeout rolls back");
var next=Begin(1,true,5201);
Finish(old,false);
Check(Shown(1,false)==true,"late callback cannot clear replacement");
Scope(g,2,true,5202);
Check(Shown(1,false)==null,"changing local player clears pending state");
var oldGame=Begin(1,true,5203); Scope(new object(),2,true,5204);
Check(Shown(1,false)==null,"changing game clears pending state");
var local=Begin(1,true,5205); Scope(null,-1,false,5206);
Check(Shown(1,false)==null,"disconnect clears pending state");

var pawn=(Pawn)Dummy(typeof(Pawn)); pawn.thingIDNumber=41;
var other=(Pawn)Dummy(typeof(Pawn)); other.thingIDNumber=42;
Stubs.GameObject=(Game)Dummy(typeof(Game)); Stubs.Session=true; Stubs.Host=false;
Stubs.Control=true; Stubs.States[41]=false;Stubs.States[42]=true;
bool Prefix(Pawn who)=>(bool)M(startup,"RequestPrefix").Invoke(null,new object[]{who});
Check(!Prefix(pawn) && Stubs.Sent.Count==1 && Stubs.Sent[0].Id=="probe-existing-ct-action"
    && Stubs.Sent[0].Version==1 && ReferenceEquals(Stubs.Sent[0].Args[0],pawn) &&
    (bool)Stubs.Sent[0].Args[1] && !Stubs.States[41], "client entrypoint sends existing host action once without local mutation");
Check(!Prefix(pawn) && Stubs.Sent.Count==1,"client entrypoint suppresses duplicate pending click");
Check(!Prefix(other) && Stubs.Sent.Count==2 && !(bool)Stubs.Sent[1].Args[1] && Stubs.States[42],"another pawn can toggle independently");
Stubs.Sent[0].Callback(ActionStatus.Pending,null,"");
Check(Shown(41,false)==true,"nonterminal callback leaves pending visual");
Stubs.Sent[0].Callback(ActionStatus.Completed,null,"");
Check(Shown(41,false)==true && Stubs.States[41]==false,"successful receipt waits for real state");
Stubs.States[41]=true;
Check(Shown(41,true)==null,"actual component update clears confirmed visual");
Stubs.Sent[1].Callback(ActionStatus.Rejected,null,"probe");
Check(Shown(42,true)==null,"real rejected callback rolls back");
Stubs.Control=false;
Check(!Prefix(pawn) && Stubs.Sent.Count==2,"no unauthorised request");
Stubs.Host=true;
Check(Prefix(pawn) && Stubs.Sent.Count==2,"host runs untouched official method");
Stubs.Host=false; Stubs.Session=false;
Check(Prefix(pawn) && Stubs.Sent.Count==2,"single player runs untouched official method");

var cmd=(Command_Toggle)Dummy(typeof(Command_Toggle));
var actualDelegate=(Func<bool>)(()=>Stubs.States[41]);
cmd.isActive=actualDelegate; cmd.defaultDesc="Original";
var drawState=M(startup,"ApplyVisual").Invoke(null,new object[]{cmd,false});
Check(!cmd.isActive() && cmd.defaultDesc.Contains("Awaiting server") && Stubs.States[41],"drawing uses temporary visual only");
var err=new InvalidOperationException("test");
Check(ReferenceEquals(M(startup,"DrawFinalizer").Invoke(null,new object[]{err,cmd,drawState}),err) &&
    ReferenceEquals(cmd.isActive,actualDelegate) && cmd.defaultDesc=="Original" && cmd.isActive(),"finalizer restores native visual and preserves exception");

// Bind our actual Harmony entry points against installed native methods without entering the game.
h.Patch(request,prefix:new HarmonyMethod(startup,"RequestPrefix"));
h.Patch(buttons,postfix:new HarmonyMethod(startup,"ButtonsPostfix"));
var draw=AccessTools.Method(typeof(Command_Toggle),"GizmoOnGUI",new[]{typeof(Vector2),typeof(float),typeof(GizmoRenderParms)});
h.Patch(draw,prefix:new HarmonyMethod(startup,"DrawPrefix"),finalizer:new HarmonyMethod(startup,"DrawFinalizer"));
Check(Harmony.GetPatchInfo(request).Owners.Contains(h.Id) && Harmony.GetPatchInfo(buttons).Owners.Contains(h.Id) &&
    Harmony.GetPatchInfo(draw).Owners.Contains(h.Id),"Harmony bindings accepted for installed official/native entry points");
Stubs.Session=true; Stubs.Host=false; Stubs.Control=true;
request.Invoke(null,new object[]{pawn});
Check(Stubs.Sent.Count==3 && !(bool)Stubs.Sent[2].Args[1] && Stubs.States[41],"actual Harmony-patched native RequestToggle sends once without simulation mutation");
Stubs.Sent[2].Callback(ActionStatus.Uncertain,null,"probe");
Check(Shown(41,true)==null,"uncertain transport clears pending without replay");
request.Invoke(null,new object[]{pawn});
Check(Shown(41,true)==false,"the controller sees the pending toggle");
Stubs.Colony=3;
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Shown(41,true)==null,"same-slot colony switch discards the old pawn toggle");
request.Invoke(null,new object[]{pawn});
Stubs.Sent[3].Callback(ActionStatus.Rejected,null,"probe");
Check(Stubs.Sent.Count==5 && Shown(41,true)==false,"a delayed refusal cannot erase the new colony toggle");
Stubs.Spectator=true;
M(startup,"UpdatePostfix").Invoke(null,null);
Check(Shown(41,true)==null,"spectator transition clears pending feedback");
h.UnpatchAll(h.Id);
Console.WriteLine("All RunAndGun Feedback tests passed.");

static class Stubs
{
    internal static bool Session, Host, Control;
    internal static Game GameObject;
    internal static Dictionary<int,bool> States=new();
    internal static List<(string Id,int Version,object[] Args,Action<ActionStatus,object,string> Callback)> Sent=new();
    public static bool Unavailable(ref bool __result){__result=false;return false;}
    public static bool InSession(ref bool __result){__result=Session;return false;}
    public static bool IsHost(ref bool __result){__result=Host;return false;}
    internal static int Colony=2;
    internal static bool Spectator;
    public static bool Player(int __0,ref MpPlayer __result)
    {
        __result=(MpPlayer)Activator.CreateInstance(typeof(MpPlayer),BindingFlags.Instance|BindingFlags.NonPublic,
            null,new object[]{__0,"Guest",0,false,Spectator,true,Colony},null);
        return false;
    }
    public static bool LocalPlayer(ref int __result){__result=7;return false;}
    public static bool CanControl(ref bool __result){__result=Control;return false;}
    public static bool Game(ref Game __result){__result=GameObject;return false;}
    public static bool Actual(Pawn pawn,out bool actual,ref bool __result){__result=States.TryGetValue(pawn.thingIDNumber,out actual);return false;}
    public static bool Rpc(string __0,int __1,object[] __2,Action<ActionStatus,object,string> __3)
    {Sent.Add((__0,__1,__2,__3));return false;}
}
