using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MRK.Spellbook;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Spellbook;

internal static class SharedBooks
{
    private const int Version=1;
    private const string HarmonyId="mpcompat.spellbook.layout";
    private static readonly Dictionary<int,State> states=new();
    private static Game game;private static string player;private static string fetchAction,saveAction;
    [ThreadStatic]private static int sharedMutationDepth;
    private sealed class State {public Pawn Pawn;public BookRecord Record;public bool Loading,Saving,Dirty;public long LastSeen,LastFetch;}
    private static bool Active=>Multiplayer.InSession&&Current.ProgramState==ProgramState.Playing&&Current.Game!=null;
    private static bool Local=>Active&&Multiplayer.CurrentPlayer==Multiplayer.LocalPlayer;
    private static PawnBookStore Store=>Current.Game?.GetComponent<PawnBookStore>();
    private static bool Valid(string x)=>!string.IsNullOrEmpty(x)&&!x.StartsWith("refused|",StringComparison.OrdinalIgnoreCase);
    internal static void Install(){
        var settings=typeof(MagicBookSettings);var builder=AccessTools.TypeByName("MRK.Spellbook.GizmoGridDrawer_DrawGizmoGrid_Patch");
        var build=AccessTools.Method(builder,"BuildEntries",new[]{typeof(List<Gizmo>),typeof(IReadOnlyList<object>),typeof(object)});
        var scope=AccessTools.Method(settings,"GroupScopeFor",new[]{typeof(object)});
        var methods=new[]{"SetGroup","SetGroupCollapsed","ApplyGroupOrder","ApplyEntryOrder","AddGroup","RenameGroup","DeleteGroup","CycleSortMode","Include","Exclude","ResetRule"}.Select(n=>AccessTools.Method(settings,n)).ToArray();
        if(build==null||build.ReturnType!=typeof(List<MagicBookEntry>)||scope==null||methods.Any(m=>m==null)){Log.Warning("[MPCompat_Spellbook] Shared layout signatures changed; skipped.");return;}
        fetchAction=Multiplayer.RegisterAction(typeof(SharedBooks),nameof(Fetch),Version,ActionPolicy.CancelNullArguments);
        saveAction=Multiplayer.RegisterAction(typeof(SharedBooks),nameof(Save),Version,ActionPolicy.CancelNullArguments);
        if(!Valid(fetchAction)||!Valid(saveAction)||!Valid(Multiplayer.RegisterLocalField(typeof(PawnBookStore),"books"))){Log.Warning("[MPCompat_Spellbook] Shared layout declarations refused; skipped.");return;}
        var fields=new[]{"includedSignatures","excludedSignatures","entryRules","collapsedGroups","groupOrder","entryOrder","knownGroups","sortModeGroupNames","sortModeValues"};
        if(!Valid(Multiplayer.RegisterPersonalSettings(settings,fields))){Log.Warning("[MPCompat_Spellbook] Settings cache declaration refused; skipped.");return;}
        var h=new Harmony(HarmonyId);
        try{
            h.Patch(scope,postfix:new HarmonyMethod(typeof(SharedBooks),nameof(ScopePost)));
            h.Patch(build,postfix:new HarmonyMethod(typeof(SharedBooks),nameof(BuildPost)));
            foreach(var m in methods){Multiplayer.RegisterLocalMethod(m);h.Patch(m,prefix:new HarmonyMethod(typeof(SharedBooks),nameof(MutationBegin)),postfix:new HarmonyMethod(typeof(SharedBooks),nameof(MutationEnd)),finalizer:new HarmonyMethod(typeof(SharedBooks),nameof(MutationFinally)));}
            h.Patch(AccessTools.Method(settings,"Commit"),prefix:new HarmonyMethod(typeof(SharedBooks),nameof(CommitPrefix)));
            // Coalesce the several native mutations of a drag across groups into one atomic layout write.
            h.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:new HarmonyMethod(typeof(SharedBooks),nameof(Tick)));
            h.Patch(AccessTools.Method(settings,"ExposeData"),prefix:new HarmonyMethod(typeof(SharedBooks),nameof(BeforeExpose)),finalizer:new HarmonyMethod(typeof(SharedBooks),nameof(AfterExpose)));
            foreach(var n in new[]{"ClearBookGizmos","ClearCustomRules","ResetToDefaults"})h.Patch(AccessTools.Method(settings,n),prefix:new HarmonyMethod(typeof(SharedBooks),nameof(BeforeGlobalReset)),postfix:new HarmonyMethod(typeof(SharedBooks),nameof(AfterGlobalReset)));
            Log.Message("[MPCompat_Spellbook] Shared per-pawn groups, membership and ordering installed; host validates ownership, no blanket local window.");
        }catch(Exception e){h.UnpatchAll(HarmonyId);Log.Error("[MPCompat_Spellbook] Shared layout hooks rolled back: "+e.Message);}
    }
    private static bool Authorized(int slot,Pawn p)=>p!=null&&p.Spawned&&!p.Destroyed&&!p.Dead&&p.thingIDNumber>0&&Multiplayer.CanControl(slot,p);
    private static void Require(Pawn p){if(Store==null||!Authorized(Multiplayer.CurrentPlayer,p))throw new InvalidOperationException("Spellbook pawn access denied.");}
    // Pawn is resolved and checked on host by CT's authenticated action sender, never a caller-provided player ID.
    private static string[] Fetch(Pawn pawn){Require(pawn);return BookCodec.Pack(Store.Read(pawn.thingIDNumber)??BookCodec.EncodeRecord(new()));}
    private static string[] Save(Pawn pawn,int revision,string[] chunks){Require(pawn);if(revision<0)throw new InvalidOperationException("Invalid revision.");return BookCodec.Pack(Store.Write(pawn.thingIDNumber,revision,BookCodec.Decode(BookCodec.Unpack(chunks))));}
    private static void EnsureSession(){
        if(!Local||MagicBookMod.Settings==null)return;string key=Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
        if(ReferenceEquals(game,Current.Game)&&key==player)return;
        ClearCache();game=Current.Game;player=key;
    }
    private static void ClearCache(){var s=MagicBookMod.Settings;if(s!=null)foreach(int id in BookCodec.CachedIds(s).Distinct().ToArray())BookCodec.Apply(s,id,new());states.Clear();game=null;player=null;}
    private static State Seen(Pawn p){if(!Local||p==null||p.thingIDNumber<=0)return null;EnsureSession();if(!Authorized(Multiplayer.LocalPlayer,p))return null;if(!states.TryGetValue(p.thingIDNumber,out var state)){state=new(){Pawn=p};states.Add(p.thingIDNumber,state);}else state.Pawn=p;state.LastSeen=Environment.TickCount64;return state;}
    private static void ScopePost(object owner,ref string __result){if(!Local||owner is not Pawn p||p.thingIDNumber<=0)return;__result=BookCodec.Scope(p.thingIDNumber);Seen(p);}
    private static void BuildPost(ref List<MagicBookEntry> __result){if(!Local||__result==null)return;var settings=MagicBookMod.Settings;if(settings==null)return;EnsureSession();for(int i=0;i<__result.Count;i++){var e=__result[i];if(e.Owner is not Pawn p||p.thingIDNumber<=0)continue;Seen(p);string sig=BookCodec.Sign(p.thingIDNumber,e.Signature);string scope=BookCodec.Scope(p.thingIDNumber);
        // Canonical built-in default (abilities only) prevents one player's auto-storage setting from changing another's book.
        bool defaultStored=MagicBookSignature.KindFor(e.Gizmo)==MagicBookGizmoKind.Ability;
        bool stored=settings.IsIncluded(sig)||(defaultStored&&!settings.IsExcluded(sig));
        __result[i]=new MagicBookEntry(e.Gizmo,sig,e.Owner,defaultStored,stored,settings.GroupNameFor(sig,scope),scope);
    }}
    private static bool MutationBegin(MethodBase __originalMethod,object[] __args,out State __state){__state=null;if(!Local)return true;EnsureSession();string scope=null,sig=null;List<string> signatures=null;var pars=__originalMethod.GetParameters();for(int i=0;i<pars.Length;i++){switch(pars[i].Name){case "groupScope":scope=__args[i] as string;break;case "signature":sig=__args[i] as string;break;case "orderedSignatures":signatures=__args[i] as List<string>;break;}}
        bool scoped=BookCodec.Id(scope,out int id),signed=BookCodec.Unsign(sig,out int owner,out _);if(!scoped&&!signed){if(signatures!=null&&signatures.Any(x=>BookCodec.Unsign(x,out _,out _)))return false;return true;}if(signed&&!scoped&&pars.Any(p=>p.Name=="groupScope"))return false;
        if(scoped&&sig!=null&&(!signed||id!=owner))return false;if(!scoped)id=owner;
        if(signatures!=null&&signatures.Any(x=>!BookCodec.Unsign(x,out int n,out _)||n!=id))return false;
        if(!states.TryGetValue(id,out var state)||state.Record==null||state.Saving||state.Loading||!Authorized(Multiplayer.LocalPlayer,state.Pawn)){Log.WarningOnce("[MPCompat_Spellbook] Layout is loading, saving, or inaccessible; retry after synchronization.",881234+id);return false;}
        __state=state;sharedMutationDepth++;return true;
    }
    private static void MutationEnd(bool __runOriginal,State __state){if(__runOriginal&&__state!=null)__state.Dirty=true;}
    private static void MutationFinally(State __state,Exception __exception){if(__state==null)return;sharedMutationDepth=Math.Max(0,sharedMutationDepth-1);if(__exception!=null){__state.Dirty=false;BookCodec.Apply(MagicBookMod.Settings,__state.Pawn.thingIDNumber,__state.Record.Layout);}}
    private static bool CommitPrefix(MagicBookSettings __instance){if(sharedMutationDepth==0)return true;__instance.NotifyChanged();return false;}
    private static void Tick(){if(!Active){if(game!=null)ClearCache();return;}if(!Local||Store==null||Scribe.mode!=LoadSaveMode.Inactive)return;EnsureSession();long now=Environment.TickCount64;foreach(var state in states.Values.ToArray()){
        if(!Authorized(Multiplayer.LocalPlayer,state.Pawn)){BookCodec.Apply(MagicBookMod.Settings,state.Pawn.thingIDNumber,new());states.Remove(state.Pawn.thingIDNumber);continue;}
        if(state.Saving||state.Loading)continue;
        if(state.Dirty){Flush(state);continue;}
        if(now-state.LastSeen<3000&&now-state.LastFetch>=1500)Load(state);
    }}
    private static bool Same(State s,Game g,string key)=>ReferenceEquals(game,g)&&player==key&&states.TryGetValue(s.Pawn.thingIDNumber,out var current)&&ReferenceEquals(current,s);
    private static void Load(State s){s.LastFetch=Environment.TickCount64;s.Loading=true;var g=game;string key=player;void Done(string payload){if(!Same(s,g,key))return;s.Loading=false;try{
        var record=BookCodec.DecodeRecord(payload);
        if(s.Record==null&&record.Revision==0&&Multiplayer.IsHost){ // only migrate exact native save+Thing key, never global signature rules or unidentified legacy scopes
            string prefix=MagicBookGameComponent.ForGame(Current.Game)?.ScopePrefix;string owner=MagicBookSettings.OwnerScopeKey(s.Pawn);
            if(!string.IsNullOrEmpty(prefix)&&!string.IsNullOrEmpty(owner)){var legacy=BookCodec.Capture(MagicBookMod.Settings,s.Pawn.thingIDNumber,prefix+owner);if(BookCodec.Encode(legacy)!=BookCodec.Encode(new()))record=BookCodec.DecodeRecord(Store.Write(s.Pawn.thingIDNumber,0,legacy));}
        }
        if(s.Record==null||s.Record.Revision!=record.Revision){BookCodec.Apply(MagicBookMod.Settings,s.Pawn.thingIDNumber,record.Layout);s.Record=record;}
    }catch(Exception e){Log.Warning("[MPCompat_Spellbook] Layout restore: "+e.Message);}}
        if(Multiplayer.IsHost){Done(Store.Read(s.Pawn.thingIDNumber)??BookCodec.EncodeRecord(new()));return;}
        Multiplayer.RequestAction(fetchAction,Version,new object[]{s.Pawn},(status,result,reason)=>{if(!Same(s,g,key))return;if(status==ActionStatus.Completed&&result is string[] chunks){try{Done(BookCodec.Unpack(chunks));}catch(Exception e){s.Loading=false;Log.Warning("[MPCompat_Spellbook] Fetch decode: "+e.Message);}}else{s.Loading=false;Log.WarningOnce("[MPCompat_Spellbook] Fetch refused: "+reason,881999);}});
    }
    private static void Flush(State s){try{int id=s.Pawn.thingIDNumber;string payload=BookCodec.Encode(BookCodec.Capture(MagicBookMod.Settings,id));s.Dirty=false;if(payload==BookCodec.Encode(s.Record.Layout))return;int revision=s.Record.Revision;s.Saving=true;var g=game;string key=player;void Done(string value){if(!Same(s,g,key))return;s.Saving=false;var record=BookCodec.DecodeRecord(value);if(BookCodec.Encode(record.Layout)!=payload)Log.Warning("[MPCompat_Spellbook] Another controller changed this book first; restored server layout. Retry the edit.");s.Record=record;BookCodec.Apply(MagicBookMod.Settings,id,record.Layout);s.LastFetch=Environment.TickCount64;}
        if(Multiplayer.IsHost){Done(Store.Write(id,revision,BookCodec.Decode(payload)));return;}
        Multiplayer.RequestAction(saveAction,Version,new object[]{s.Pawn,revision,BookCodec.Pack(payload)},(status,result,reason)=>{if(!Same(s,g,key))return;try{if(status==ActionStatus.Completed&&result is string[] chunks){Done(BookCodec.Unpack(chunks));return;}Log.Warning("[MPCompat_Spellbook] Save refused: "+reason);}catch(Exception e){Log.Warning("[MPCompat_Spellbook] Save reply: "+e.Message);}s.Saving=false;BookCodec.Apply(MagicBookMod.Settings,id,s.Record.Layout);s.LastFetch=0;});
        }catch(Exception e){s.Saving=false;s.Dirty=false;if(s.Record!=null)BookCodec.Apply(MagicBookMod.Settings,s.Pawn.thingIDNumber,s.Record.Layout);Log.Warning("[MPCompat_Spellbook] Layout not saved: "+e.Message);}}
    // Strip only CT cache from the local settings file; native single-player profiles remain untouched.
    private static Dictionary<int,BookLayout> CaptureCache(MagicBookSettings s)=>BookCodec.CachedIds(s).Distinct().ToDictionary(id=>id,id=>BookCodec.Capture(s,id));
    private static void BeforeExpose(MagicBookSettings __instance,out Dictionary<int,BookLayout> __state){__state=null;if(Scribe.mode!=LoadSaveMode.Saving)return;__state=CaptureCache(__instance);foreach(int id in __state.Keys)BookCodec.Apply(__instance,id,new());}
    private static void AfterExpose(MagicBookSettings __instance,Dictionary<int,BookLayout> __state){if(__state!=null)foreach(var x in __state)BookCodec.Apply(__instance,x.Key,x.Value);}
    private static void BeforeGlobalReset(MagicBookSettings __instance,out Dictionary<int,BookLayout> __state){__state=Local?CaptureCache(__instance):null;}
    private static void AfterGlobalReset(MagicBookSettings __instance,Dictionary<int,BookLayout> __state)=>AfterExpose(__instance,__state);
}
