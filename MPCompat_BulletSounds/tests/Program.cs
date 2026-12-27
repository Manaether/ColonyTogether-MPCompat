using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_BulletSounds;
using RimworldMultiplayer.Api;
using Senilia.BulletSounds;
using Verse;
using Verse.Sound;

var game=Environment.GetEnvironmentVariable("RW_GAME")??throw new Exception("RW_GAME missing");
var ws=Environment.GetEnvironmentVariable("RW_WS")??throw new Exception("RW_WS missing");
AssemblyLoadContext.Default.Resolving+=(ctx,name)=>File.Exists(Path.Combine(game,name.Name+".dll"))?ctx.LoadFromAssemblyPath(Path.Combine(game,name.Name+".dll")):null;
void Check(bool ok,string description){if(!ok)throw new Exception(description);Console.WriteLine("OK "+description);}
var h=new Harmony("isolated.bulletsounds.probe");
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.Available)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.Offline)));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.InSession)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.InSession)));
h.Patch(AccessTools.PropertyGetter(typeof(Multiplayer),nameof(Multiplayer.IsHost)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.IsHost)));
h.Patch(AccessTools.PropertyGetter(typeof(Find),nameof(Find.CurrentMap)),prefix:new HarmonyMethod(typeof(Stubs),nameof(Stubs.CurrentMap)));
var ct=Assembly.LoadFrom(Path.Combine(ws,"3825809806","Assemblies","ColonyTogether.Prototype.dll"));
var generic=ct.GetType("ColonyTogether.GenericEffects",true);
var recorder=ct.GetType("ColonyTogether.GenericSoundRecord",true);
var camera=AccessTools.Method(generic,"CameraSound",new[]{typeof(SoundDef),typeof(Map),typeof(int)});
var sound=AccessTools.Method(generic,"Sound",new[]{typeof(SoundDef),typeof(SoundInfo)});
var rawPostfix=AccessTools.Method(recorder,"Postfix",new[]{typeof(SoundDef),typeof(SoundInfo)});
var play=AccessTools.Method(typeof(SoundStarter),"PlayOneShot",new[]{typeof(SoundDef),typeof(SoundInfo)});
Check(camera!=null && sound!=null && rawPostfix!=null && play!=null,"native CT audio record targets in installed build");
var readParams=AccessTools.PropertyGetter(typeof(SoundInfo),nameof(SoundInfo.DefinedParameters));
var writeParam=AccessTools.Method(typeof(SoundInfo),nameof(SoundInfo.SetParameter));
var codecMethods=AccessTools.GetDeclaredMethods(generic);
Check(codecMethods.Any(m=>m.ReturnType==typeof(Dictionary<string,string>)&&m.GetParameters().Any(p=>p.ParameterType==typeof(SoundInfo))&&PatchProcessor.GetOriginalInstructions(m).Any(i=>i.Calls(readParams))),"native CT codec enumerates and writes SoundInfo parameters");
Check(codecMethods.Any(m=>m.GetParameters().Any(p=>p.ParameterType==typeof(SoundInfo).MakeByRefType())&&PatchProcessor.GetOriginalInstructions(m).Any(i=>i.Calls(writeParam))),"native CT replay restores SoundInfo parameters");
Check(AccessTools.Field(typeof(SoundStarter_PlayOneShot_VacuumNoTail),"InNestedTailPlay")?.FieldType==typeof(bool),"native Bullet Sounds nested attenuation guard");
var type=typeof(Startup);
MethodInfo M(string name)=>AccessTools.Method(type,name);
object Call(string name,params object[] args)=>M(name).Invoke(null,args);
void Set(string name,object value)=>AccessTools.Field(type,name).SetValue(null,value);
var probe=new Harmony("isolated.bulletsounds.bindings");
probe.Patch(play,prefix:new HarmonyMethod(M("PlayPrefix")),finalizer:new HarmonyMethod(M("PlayFinalizer")));
probe.Patch(rawPostfix,prefix:new HarmonyMethod(M("RecordPrefix")));
probe.Patch(camera,prefix:new HarmonyMethod(M("CameraPrefix")));
Check(Harmony.GetPatchInfo(play).Owners.Contains(probe.Id)&&Harmony.GetPatchInfo(rawPostfix).Owners.Contains(probe.Id)&&Harmony.GetPatchInfo(camera).Owners.Contains(probe.Id),"three Harmony targets bind successfully");
probe.UnpatchAll(probe.Id);
var tail=new SoundDef{defName="GunTail_Medium"};
var ui=new SoundDef{defName="Click"};
Map MapDummy()
{
  var m=(Map)RuntimeHelpers.GetUninitializedObject(typeof(Map));
  m.info=new MapInfo{Size=new IntVec3(50,1,50)};
  return m;
}
var a=MapDummy();var b=MapDummy();var pos=new IntVec3(5,0,9);
Set("nestedTailPlay",(Func<bool>)(()=>Stubs.Nested));
Check((bool)Call("CanRoute",tail,a,-1,pos,a),"source-matched raw camera tail routed");
Check(!(bool)Call("CanRoute",tail,a,1,pos,a)&&!(bool)Call("CanRoute",tail,a,-1,pos,b)&&!(bool)Call("CanRoute",ui,a,-1,pos,a)&&!(bool)Call("CanRoute",tail,a,-1,new IntVec3(80,0,80),a),"actor UI, foreign map, unrelated and out-of-bounds excluded");
var packet=(SoundInfo)Call("Packet",pos,a,true,true,(ushort)42);
var decoded=new object[]{packet,null,null,null};
Check((bool)M("TryPacket").Invoke(null,decoded)&& (bool)decoded[1]&&(bool)decoded[2]&&(ushort)decoded[3]==42 && packet.Maker.Cell==pos && packet.Maker.Map==a,"native SoundInfo marker and metadata normalize");
packet.volumeFactor=0.8f;packet.pitchFactor=0.9f;packet.SetParameter("vanilla_test",0.75f);
var local=(SoundInfo)Call("LocalCameraInfo",packet);
Check(local.IsOnCamera&&local.volumeFactor==0.8f&&local.pitchFactor==0.9f&&local.DefinedParameters.Single().Key=="vanilla_test","restore camera sound with original gain and non-private parameters");
Check(!(bool)M("TryPacket").Invoke(null,new object[]{SoundInfo.InMap(new TargetInfo(pos,a)),null,null,null}),"ordinary positional sound untouched");
var outPackets=new List<(SoundDef,SoundInfo)>();
Set("recordSound",(Action<SoundDef,SoundInfo>)((def,info)=>outPackets.Add((def,info))));
Stubs.Session=true;Stubs.Host=true;
GunTailContext.ShooterPos=pos;GunTailContext.ShooterMap=a;GunTailContext.IsHighTechWeapon=true;GunTailContext.RapidFire=true;GunTailContext.WeaponDefName=null;
Check(!(bool)Call("CameraPrefix",tail,a,-1)&&outPackets.Count==1&&outPackets[0].Item2.Maker.Cell==pos,"host replaces only raw network tail with a single positional event");
Check((bool)Call("CameraPrefix",ui,a,-1)&&(bool)Call("CameraPrefix",tail,b,-1)&&outPackets.Count==1,"native camera path retained for unrelated events");
var outer=new object[]{tail,SoundInfo.OnCamera(),null};
var inner=new object[]{tail,SoundInfo.OnCamera(),null};
Check((bool)M("PlayPrefix").Invoke(null,outer)&&(bool)Call("RecordPrefix"),"raw host sound retained");
Check((bool)M("PlayPrefix").Invoke(null,inner)&&!(bool)Call("RecordPrefix"),"host fallback nesting not recorded twice");
M("PlayFinalizer").Invoke(null,new[]{null,inner[2]});
Check((bool)Call("RecordPrefix"),"raw host recorder re-enabled after child");
Stubs.Nested=true;
var volumeChild=new object[]{ui,SoundInfo.OnCamera(),null};
M("PlayPrefix").Invoke(null,volumeChild);
Check(!(bool)Call("RecordPrefix"),"explicit Bullet Sounds nested volume mixes suppressed");
M("PlayFinalizer").Invoke(null,new[]{null,volumeChild[2]});
Stubs.Nested=false;
M("PlayFinalizer").Invoke(null,new[]{null,outer[2]});
Check((bool)Call("RecordPrefix"),"full scope restores recorder");
Stubs.Host=false;Stubs.View=a;
GunTailContext.ShooterPos=IntVec3.Invalid;GunTailContext.ShooterMap=null;GunTailContext.IsHighTechWeapon=false;GunTailContext.RapidFire=false;
var replay=(SoundInfo)Call("Packet",pos,a,true,true,(ushort)0);
var playArgs=new object[]{tail,replay,null};
Check((bool)M("PlayPrefix").Invoke(null,playArgs)&&((SoundInfo)playArgs[1]).IsOnCamera&&GunTailContext.ShooterPos==pos&&GunTailContext.ShooterMap==a&&GunTailContext.RapidFire&&GunTailContext.IsHighTechWeapon,"guest restores source scope before local mix");
M("PlayFinalizer").Invoke(null,new[]{null,playArgs[2]});
Check(GunTailContext.ShooterMap==null&&GunTailContext.ShooterPos==IntVec3.Invalid&&!GunTailContext.RapidFire&&!GunTailContext.IsHighTechWeapon,"guest source context restored");
Stubs.View=b;
var elsewhere=new object[]{tail,replay,null};
Check(!(bool)M("PlayPrefix").Invoke(null,elsewhere),"guest does not play tails from another map");
M("PlayFinalizer").Invoke(null,new[]{null,elsewhere[2]});
Stubs.Session=false;Stubs.Host=true;
Check((bool)Call("CameraPrefix",tail,a,-1)&&outPackets.Count==1,"single player native recording unchanged");
Console.WriteLine("Bullet Sounds offline probe complete");
internal static class Stubs
{
    internal static bool Session, Host, Nested;
    internal static Map View;
    public static bool Offline(ref bool __result){__result=false;return false;}
    public static bool InSession(ref bool __result){__result=Session;return false;}
    public static bool IsHost(ref bool __result){__result=Host;return false;}
    public static bool CurrentMap(ref Map __result){__result=View;return false;}
}
