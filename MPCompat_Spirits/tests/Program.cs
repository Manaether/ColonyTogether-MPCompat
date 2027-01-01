using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;
using MPCompat_Spirits;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new Exception("Set RW_GAME");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new Exception("Set RW_WS");
AssemblyLoadContext.Default.Resolving += (ctx,n) => File.Exists(Path.Combine(game,n.Name+".dll"))
    ? ctx.LoadFromAssemblyPath(Path.Combine(game,n.Name+".dll")) : null;
var core = Assembly.LoadFrom(Path.Combine(ws,"3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Assembly.LoadFrom(Path.Combine(ws,"3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"));
var red = Assembly.LoadFrom(Path.Combine(ws,"3472437470/1.7/Assemblies/REDSpirit.dll"));
int count=0;
void Check(bool ok,string label)
{
    if(!ok) throw new Exception(label);
    Console.WriteLine("OK "+label);
    count++;
}

var tick=AccessTools.Method(red.GetType("REDSpirit.GameComponent_SpiritPawns", true),"GameComponentTick");
var code=PatchProcessor.GetOriginalInstructions(tick);
foreach(var op in code.Where(i=>i.operand is MethodInfo m && new[]{"get_AnyPlayerHomeMap","RandomElement","get_Corpse","TryFindEntryCell","get_IsPlayer","TryResurrect"}.Contains(m.Name)))
    Console.WriteLine(op.operand);
HomeChecks.Run(core,Check);
var id = new Death(101,12,9000,10,20);
var request = new Recovery(333,7,id);
Check(request.Matches(333,7,id),"exact world, site, pawn, faction, death and spirit identities match");
Check(!request.Matches(334,7,id) && !request.Matches(333,8,id),"other world or colony rejected");
foreach(var other in new[]{id with {PawnId=102},id with {FactionId=13},id with {Despawned=9001},
    id with {ConditionId=11},id with {GeneId=21}})
    Check(!request.Matches(333,7,other),"different death identity rejected");
Check(Recovery.Parse("<SpiritRecovery />")==null && Recovery.Parse("<SpiritRecovery world='0' site='0' pawn='1' />")==null,
    "incomplete requests cannot broaden the match");
Check(!Recovery.CanProcess(false,true,true) && !Recovery.CanProcess(true,false,true) &&
      !Recovery.CanProcess(true,true,false) && Recovery.CanProcess(true,true,true),"only a playing multiplayer host processes deaths");
var hooks=new Harmony("isolated.spirits.integration");
try { Bridge.Install(red,core,hooks); }
finally { foreach(var patched in hooks.GetPatchedMethods()) Console.WriteLine("Installed "+patched.Name); }
Check(Harmony.GetPatchInfo(tick)?.Owners.Contains(hooks.Id)==true,"real REDSpirit tick patched");
Check(Harmony.GetPatchInfo(AccessTools.Method(red.GetType("REDSpirit.Hediff_Spirit"),"Notify_PawnDied"))?.Owners.Contains(hooks.Id)==true,
    "native death notification hook installed");
Bridge.BindTimer();
Scenario.Run(red,core,hooks,Check);
Console.WriteLine($"PASS {count} isolated Spirit checks");
