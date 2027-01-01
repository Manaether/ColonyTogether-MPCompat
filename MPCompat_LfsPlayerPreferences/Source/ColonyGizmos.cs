using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsPlayerPreferences;

internal static partial class ColonyGizmos
{
    private const int Version=2;
    private const string Prefix="[MPCompat_PlayerPreferences] Gizmos: ";
    private static string action;
    private static Session session;
    private static long checkPlayer;
    private static readonly string[] PersonalPaths =
    {
        // defaultBar.ExposeData writes its children directly under ModSettings.
        "ModSettings/folders","ModSettings/nextFolder","ModSettings/hiddenKeys","ModSettings/hiddenLabels",
        "ModSettings/gizmoOrder","ModSettings/multiBar","ModSettings/hotkeys","ModSettings/recentKeys","ModSettings/openCards"
    };

    internal static void Install()
    {
        if(!ModsConfig.IsActive("lazyfridaystudio.uirethemed.gizmos"))return;
        const string id="mpcompat.lfs.playerpreferences.gizmos";
        var h=new Harmony(id);
        try
        {
            var mod=AccessTools.TypeByName("UIRethemed.Gizmos.UIRethemedGizmosMod");
            Bind(mod.Assembly);
            string personal=Multiplayer.RegisterPersonalSettings(settingsType,PersonalPaths);
            action=Multiplayer.RegisterAction(typeof(ColonyGizmos),nameof(Sync),Version,ActionPolicy.CancelNullArguments);
            if(!Valid(action)||!Valid(personal))throw new InvalidOperationException("Gizmo declarations refused.");
            if(!Valid(Multiplayer.RegisterPlayerHandler(Channel,Receive)))
                Log.Warning(Prefix+"live channel unavailable, using revision polling.");
            Hooks(h);
            Multiplayer.RegisterCompatibilityFor(typeof(ColonyGizmos),"LazyFridayStudio.UIRethemed.Gizmos");
            Log.Message(Prefix+"colony layouts enabled.");
        }
        catch(Exception ex)
        {
            h.UnpatchAll(id);
            Log.Warning(Prefix+"not installed: "+ex.GetBaseException().Message);
        }
    }

    private static bool Valid(string declaration)=>!string.IsNullOrEmpty(declaration) &&
        !declaration.StartsWith("refused|",StringComparison.OrdinalIgnoreCase);
    private static void Hooks(Harmony h)
    {
        HarmonyMethod Patch(string name)=>new(typeof(ColonyGizmos),name);
        h.Patch(AccessTools.PropertyGetter(forget.DeclaringType,"Saved"),postfix:Patch(nameof(UseReplica)));
        h.Patch(AccessTools.DeclaredMethod(settingsType,"ExposeData"),
            prefix:Patch(nameof(BeforeXml)),finalizer:Patch(nameof(AfterXml)));
        var bars=forget.DeclaringType;
        h.Patch(AccessTools.Method(nativeBar,"Changed"),postfix:Patch(nameof(BarChanged)));
        h.Patch(AccessTools.Method(nativePawns,"SetCustom"),prefix:Patch(nameof(BeforeCustom)),postfix:Patch(nameof(CustomChanged)));
        h.Patch(AccessTools.Method(nativePawns,"CopyInto"),postfix:Patch(nameof(CustomChanged)));
        h.Patch(AccessTools.Method(nativePawns,"BarOf"),postfix:Patch(nameof(BarRequested)));
        h.Patch(AccessTools.PropertyGetter(bars,"Showing"),postfix:Patch(nameof(Showing)));
        Type Lfs(string name)=>bars.Assembly.GetType("UIRethemed.Gizmos."+name,true);
        var editor=Lfs("FolderEditor");
        pickedKind=AccessTools.Field(editor,"pickedKind")??throw new MissingFieldException("pickedKind");
        pickedPawn=AccessTools.Field(editor,"pickedPawn")??throw new MissingFieldException("pickedPawn");
        visibleKind=AccessTools.Property(bars,"Kind");
        visiblePawn=AccessTools.Property(bars,"Pawn");
        h.Patch(AccessTools.Method(bars,"CopyDefault"),prefix:Patch(nameof(AllowEdit)),postfix:Patch(nameof(DefaultCopied)));
        h.Patch(AccessTools.Method(Lfs("EditMode"),"Start"),prefix:Patch(nameof(AllowEdit)));
        h.Patch(AccessTools.Method(editor,"DrawEditor"),prefix:Patch(nameof(EditorReady)));
        foreach(string type in new[]{"FolderColorWindow","FolderNameWindow"})
            h.Patch(AccessTools.DeclaredMethod(Lfs(type),"PostClose"),postfix:Patch(nameof(FolderEdited)));
        h.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:Patch(nameof(Tick)));
        h.Patch(AccessTools.Method(typeof(GenScene),"GoToMainMenu"),prefix:Patch(nameof(Leave)));
    }

    // Only the host's roster identifies the colony. Group 0 is the cooperative, single-settlement mode.
    private static string[] Sync(int expectedColony,string id,int revision,string[] parts)
    {
        if(!Multiplayer.IsHost||!Multiplayer.InSession)throw new InvalidOperationException("No active host.");
        int colony=Authorize(Multiplayer.Player(Multiplayer.CurrentPlayer),expectedColony);
        var store=Current.Game?.GetComponent<PlayerPreferenceStore>();
        var payload=PreferenceCodec.Unpack(parts);
        string record=Exchange(store,colony,id,revision,payload);
        if(string.IsNullOrEmpty(payload)&&Revision(record)==revision)return Array.Empty<string>();
        return PreferenceCodec.Pack(record);
    }

    private const string Channel="mpcompat.lfs.gizmos.v2";
    private const int MessageLimit=16384;

    // Notify only after the host commits, outside the store lock. A lost notification is
    // recovered by the regular revision check. The writer already receives an acknowledgement.
    private static void Publish(int colony,string id,string record)
    {
        try
        {
            int author=Multiplayer.CurrentPlayer;
            string message=colony.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+id+":"+record;
            if(message.Length>MessageLimit || id.StartsWith("pawn.",StringComparison.Ordinal) || id=="multi")message=message.Substring(0,message.LastIndexOf(':')+1);
            foreach(var peer in Multiplayer.Players)
            {
                // In CT a negative slot broadcasts to everyone.
                if(peer.Slot<0||peer.Slot==author||!peer.Connected||peer.IsSpectator||peer.Colony!=colony)continue;
                Multiplayer.SendToPlayer(peer.Slot,Channel,message);
            }
        }
        catch(Exception ex)
        {
            Log.WarningOnce(Prefix+"live notification failed, using revision polling: "+ex.Message,3848122);
        }
    }

    // Unused bars are not pulled or decoded by idle controllers. The index
    // carries just the pawn ids and activation flags needed by the LFS editor.
    private static void Receive(string message)
    {
        var s=session;
        if(s==null||string.IsNullOrEmpty(message)||message.Length>MessageLimit)return;
        var fields=message.Split(':',4);
        if(fields.Length!=4||!int.TryParse(fields[0],out int colony)||colony!=s.Colony||
            !ValidId(fields[1])||!int.TryParse(fields[2],out int revision)||revision<=0)return;
        lock(s)
        {
            if(!s.Pages.TryGetValue(fields[1],out var p)||revision<=p.Revision)return;
            if(p.Pending==null||revision>Revision(p.Pending))p.Pending=fields[2]+":"+fields[3];
        }
        checkPlayer=0;
    }

    private static void ApplyPending(Session s,Page p)
    {
        if(p.Revision<0)return;
        string record;
        lock(s){record=p.Pending;p.Pending=null;}
        if(record==null||Revision(record)<=p.Revision)return;
        if(record.EndsWith(":",StringComparison.Ordinal)){p.NextPoll=0;return;}
        try{s.Accept(p,record,null);}
        catch(Exception ex)
        {
            p.NextPoll=0;
            Log.WarningOnce(Prefix+"live update rejected, refreshing: "+ex.Message,3848123);
        }
    }

    private static int Authorize(MpPlayer player,int expectedColony)
    {
        if(!CanAccess(player,expectedColony))
            throw new InvalidOperationException("No access to this settlement.");
        return player.Colony;
    }

    private static bool CanAccess(MpPlayer player,int colony) =>
        player!=null && player.Connected && !player.IsSpectator && colony>=0 && player.Colony==colony;

    private sealed class Page
    {
        internal readonly string Id;
        internal int Revision=-1,Request;
        internal bool Busy,Dirty;
        internal long Deadline,NextPoll,VisibleUntil;
        internal string Baseline,Pending,InFlight,Uncertain;
        internal bool Refresh;
        internal bool? Toggle;
        internal Page(string id)=>Id=id;
        internal void Demand()=>VisibleUntil=Environment.TickCount64+2000;
    }

    private sealed class Session
    {
        internal readonly Game Game;
        internal readonly int Colony,Slot;
        internal readonly object Settings,Saved;
        internal object Original,OriginalMulti;
        internal bool WritingXml,Applying;
        internal readonly Dictionary<string,Page> Pages=new(StringComparer.Ordinal);
        internal SortedDictionary<string,bool> Index=new(StringComparer.Ordinal);
        internal IDictionary Bars=>(IDictionary)pawns.GetValue(Saved);
        internal HashSet<string> On=>(HashSet<string>)active.GetValue(Saved);
        internal Page Get(string id)
        {
            lock(this)
            {
                if(!Pages.TryGetValue(id,out var page))Pages.Add(id,page=new Page(id));
                return page;
            }
        }

        internal Session(Game game,int colony,int slot,object instance)
        {
            Game=game;Colony=colony;Slot=slot;Settings=instance;
            Saved=Activator.CreateInstance(nativePawns,new object[]{game});
            Original=single.GetValue(instance);
            OriginalMulti=multi.GetValue(instance);
            single.SetValue(instance,Activator.CreateInstance(nativeBar));
            multi.SetValue(instance,Activator.CreateInstance(nativeBar));
            Get("default");
            Get("index");
            forget.Invoke(null,null);
        }

        private object Native(string id)=>id switch
        {
            "default"=>single.GetValue(Settings),
            "multi"=>multi.GetValue(Settings),
            _=>Bars[id.Substring(5)]
        };

        internal string EncodePage(Page p)=>EncodeBar(Read(Native(p.Id)),
            p.Id.StartsWith("pawn.",StringComparison.Ordinal) && On.Contains(p.Id.Substring(5)));

        private void SetFlag(string key,bool value)
        {
            var list=(List<string>)enabled.GetValue(Saved);
            if(value && On.Add(key))list.Add(key);
            else if(!value && On.Remove(key))list.Remove(key);
        }

        private void LoadIndex(string payload)
        {
            var next=payload.Length==0?new SortedDictionary<string,bool>(StringComparer.Ordinal):DecodeIndex(payload);
            foreach(var pair in next)
            {
                if(Pages.TryGetValue("pawn."+pair.Key,out var p))
                {
                    if(p.Dirty || p.InFlight!=null || p.Uncertain!=null)
                    {
                        Get("index").Refresh=true;
                        continue;
                    }
                    if(On.Contains(pair.Key)!=pair.Value)p.Baseline=null;
                }
                SetFlag(pair.Key,pair.Value);
            }
            Index=next;
        }

        private void LoadPage(Page p,string payload)
        {
            if(p.Id=="index"){LoadIndex(payload);return;}
            if(payload.Length==0)return;
            var (data,_)=DecodeBar(payload);
            object updated=UpdateBar(data,Native(p.Id));
            if(p.Id=="default")single.SetValue(Settings,updated);
            else if(p.Id=="multi")multi.SetValue(Settings,updated);
            else
            {
                string key=p.Id.Substring(5);
                Bars[key]=updated;
                // A delayed bar read cannot undo a more recent index notification.
                if(Index.TryGetValue(key,out bool enabledNow))SetFlag(key,enabledNow);
            }
        }

        internal void Accept(Page p,string record,string sent)
        {
            if(record==null)return;
            int next=Revision(record);
            if(next<p.Revision)return;
            var payload=GizmoPayload(record);
            if((sent!=null && payload==sent) || (p.Uncertain!=null && payload==p.Uncertain))
            {
                p.Baseline=payload;
                if(sent!=null && payload!=sent)p.Dirty=true;
                if(p.Id.StartsWith("pawn.",StringComparison.Ordinal))
                {
                    var key=p.Id.Substring(5);
                    Index[key]=On.Contains(key);
                    Get("index").NextPoll=0;
                }
            }
            else if(next!=p.Revision || p.Id=="index")
            {
                bool conflict=p.Dirty||sent!=null;
                Applying=true;
                try
                {
                    LoadPage(p,payload);
                    if(p.Id!="index" && Native(p.Id)!=null)
                    {
                        p.Baseline=payload.Length==0 && p.Dirty ? null : EncodePage(p);
                        if(payload.Length!=0)p.Dirty=false;
                    }
                    forget.Invoke(null,null);
                }
                finally{Applying=false;}
                if(conflict && payload.Length!=0)Log.Warning(Prefix+"another controller edited this bar. Restored its newer host version.");
            }
            p.Revision=next;
            if(p.Toggle is bool desired && p.Id.StartsWith("pawn.",StringComparison.Ordinal))
            {
                string key=p.Id.Substring(5);
                if(Bars.Contains(key))
                {
                    p.Toggle=null;
                    SetFlag(key,desired);
                    p.Dirty=true;
                    forget.Invoke(null,null);
                }
            }
        }
    }

    private static void Leave()
    {
        var old=session;
        session=null;
        checkPlayer=0;
        if(old==null)return;
        single.SetValue(old.Settings,old.Original);
        multi.SetValue(old.Settings,old.OriginalMulti);
        forget.Invoke(null,null);
    }

    // Only UI access is redirected. The actual PawnBars component remains untouched by client edits.
    private static void UseReplica(ref object __result)
    {
        if(session!=null && ReferenceEquals(session.Game,Current.Game))__result=session.Saved;
    }

    private sealed record XmlSwap(Session Owner,object Single,object Multi);
    private static void BeforeXml(object __instance,out XmlSwap __state)
    {
        __state=null;
        var s=session;
        if(s==null||s.WritingXml||!ReferenceEquals(s.Settings,__instance))return;
        s.WritingXml=true;
        __state=new XmlSwap(s,single.GetValue(__instance),multi.GetValue(__instance));
        single.SetValue(__instance,s.Original);
        multi.SetValue(__instance,s.OriginalMulti);
    }
    private static void AfterXml(XmlSwap __state)
    {
        if(__state==null)return;
        var s=__state.Owner;
        s.Original=single.GetValue(s.Settings);
        s.OriginalMulti=multi.GetValue(s.Settings);
        single.SetValue(s.Settings,__state.Single);
        multi.SetValue(s.Settings,__state.Multi);
        s.WritingXml=false;
    }

    private static Session LocalSession()
    {
        var s=session;
        return s!=null && !s.WritingXml && !s.Applying && Scribe.mode==LoadSaveMode.Inactive &&
            s.Game==Current.Game && Multiplayer.CurrentPlayer==s.Slot?s:null;
    }

    private static void BarChanged(object __instance)
    {
        var s=LocalSession();
        if(s==null)return;
        if(ReferenceEquals(__instance,single.GetValue(s.Settings)))s.Get("default").Dirty=true;
        else if(ReferenceEquals(__instance,multi.GetValue(s.Settings)))s.Get("multi").Dirty=true;
        else foreach(DictionaryEntry pair in s.Bars)
            if(ReferenceEquals(pair.Value,__instance)){s.Get("pawn."+pair.Key).Dirty=true;break;}
    }

    private static void Showing(object __result)
    {
        var s=session;
        if(s!=null && ReferenceEquals(__result,multi.GetValue(s.Settings)))s.Get("multi").Demand();
    }

    private static FieldInfo pickedKind,pickedPawn;
    private static PropertyInfo visibleKind,visiblePawn;

    private static bool TargetReady(Session s,string kind,Pawn pawn)
    {
        if(s.Get("default").Revision<0 || s.Get("index").Revision<0)return false;
        string id=kind=="Multi"?"multi":pawn!=null && s.On.Contains(pawn.ThingID)?"pawn."+pawn.ThingID:"default";
        var page=s.Get(id);
        page.Demand();
        return page.Revision>=0 && !page.Toggle.HasValue;
    }

    private static bool AllowEdit()
    {
        var s=LocalSession();
        if(s==null || TargetReady(s,visibleKind.GetValue(null).ToString(),visiblePawn.GetValue(null) as Pawn))return true;
        Messages.Message("Wait for colony Gizmos to finish loading.",RimWorld.MessageTypeDefOf.RejectInput,false);
        return false;
    }

    private static bool EditorReady(UnityEngine.Rect __0)
    {
        var s=LocalSession();
        if(s==null)return true;
        var selected=pickedKind.GetValue(null);
        var pawn=(selected==null?visiblePawn.GetValue(null):pickedPawn.GetValue(null)) as Pawn;
        var kind=(selected??visibleKind.GetValue(null)).ToString();
        if(selected!=null && kind=="Custom" && (pawn==null || !s.On.Contains(pawn.ThingID)))
        {
            pickedKind.SetValue(null,null);
            pickedPawn.SetValue(null,null);
            return false;
        }
        if(TargetReady(s,kind,pawn))return true;
        Widgets.Label(__0,"Loading colony Gizmos…");
        return false;
    }

    // The LFS dialogs call Showing.Changed even when editing another bar.
    private static void FolderEdited(object ___folder)
    {
        var s=LocalSession();
        if(s==null || ___folder==null)return;
        foreach(var bar in new[]{single.GetValue(s.Settings),multi.GetValue(s.Settings)}.Concat(s.Bars.Values.Cast<object>()))
            if(Folders(bar).Contains(___folder)){BarChanged(bar);return;}
    }

    private static void BarRequested(object __instance,Pawn __0)
    {
        var s=session;
        if(s!=null && ReferenceEquals(__instance,s.Saved) && __0!=null && s.On.Contains(__0.ThingID))
            s.Get("pawn."+__0.ThingID).Demand();
    }

    // Re-enabling a dormant custom bar must fetch its old contents first.
    // Otherwise LFS silently creates a new copy of the default bar in its place.
    private static bool BeforeCustom(object __instance,Pawn __0,bool __1)
    {
        var s=LocalSession();
        if(s==null || !ReferenceEquals(__instance,s.Saved) || __0==null)return true;
        if(s.Get("index").Revision<0 || s.Get("default").Revision<0)
        {
            Messages.Message("Wait for colony Gizmos to finish loading.",RimWorld.MessageTypeDefOf.RejectInput,false);
            return false;
        }
        string key=__0.ThingID;
        var p=s.Get("pawn."+key);
        if(!s.Index.ContainsKey(key))
        {
            if(p.Revision<0)p.Revision=0;
            return true;
        }
        if(p.Revision>=0 && s.Bars.Contains(key))return true;
        p.Toggle=__1;
        p.Demand();
        return false;
    }

    private static void CustomChanged(object __instance,Pawn __0,bool __runOriginal)
    {
        var s=LocalSession();
        if(__runOriginal && s!=null && ReferenceEquals(__instance,s.Saved) && __0!=null &&
            s.Bars.Contains(__0.ThingID))s.Get("pawn."+__0.ThingID).Dirty=true;
    }

    private static void DefaultCopied(bool __runOriginal)
    {
        var s=LocalSession();
        if(__runOriginal && s!=null && visibleKind.GetValue(null).ToString()=="Multi")s.Get("multi").Dirty=true;
    }

    private static void Tick()
    {
        if(Scribe.mode!=LoadSaveMode.Inactive)return;
        try
        {
            if(!Multiplayer.InSession||Current.ProgramState!=ProgramState.Playing||Current.Game==null)
            {
                if(session!=null)Leave();
                return;
            }
            long now=Environment.TickCount64;
            if(session!=null && session.Game!=Current.Game)Leave();
            if(now<checkPlayer)return;
            checkPlayer=now+200;
            int slot=Multiplayer.LocalPlayer;
            if(Multiplayer.CurrentPlayer!=slot)return;
            var player=Multiplayer.Player(slot);
            var instance=settings.GetValue(null);
            if(player==null||!player.Connected||player.IsSpectator||player.Colony<0||instance==null)
            {
                Leave();
                return;
            }
            if(session!=null && (session.Colony!=player.Colony||session.Slot!=slot||
                !ReferenceEquals(instance,session.Settings)))Leave();
            session??=new Session(Current.Game,player.Colony,slot,instance);
            Step(session,now);
        }
        catch(Exception ex)
        {
            checkPlayer=Environment.TickCount64+2500;
            Log.WarningOnce(Prefix+ex.GetBaseException().Message,3848120);
        }
    }

    private static void Step(Session s,long now)
    {
        // Snapshot because a local host can answer synchronously.
        foreach(var p in s.Pages.Values.ToArray())
        {
            if(p.Id!="default" && p.Id!="index" && !p.Dirty && !p.Busy && !p.Toggle.HasValue && p.VisibleUntil<now)continue;
            try{StepPage(s,p,now);}
            catch(Exception ex)
            {
                p.Busy=false;
                p.NextPoll=now+2500;
                Log.WarningOnce(Prefix+"bar unavailable: "+ex.GetBaseException().Message,3848120);
            }
        }
    }

    private static void StepPage(Session s,Page p,long now)
    {
        if(p.Busy && now<p.Deadline)return;
        if(p.Busy)
        {
            p.Busy=false;
            p.Request++;
            p.Dirty|=p.InFlight!=null;
            p.Uncertain??=p.InFlight;
            p.InFlight=null;
        }
        ApplyPending(s,p);
        string sent=null;
        if(p.Revision>=0 && p.Dirty && p.Uncertain==null)
        {
            var current=s.EncodePage(p);
            if(current!=p.Baseline)sent=current;
            p.Dirty=false;
        }
        if(sent==null && now<p.NextPoll)return;
        p.NextPoll=now+1800;
        p.Deadline=now+12000;
        p.Busy=true;
        p.InFlight=sent;
        int revision=p.Refresh?-1:p.Revision;
        p.Refresh=false;
        int request=++p.Request;
        var parts=PreferenceCodec.Pack(sent);
        void Complete(ActionStatus status,object result,string reason)
        {
            if(session!=s||p.Request!=request||s.Game!=Current.Game||status==ActionStatus.Pending)return;
            // The assignment may change before Tick replaces this replica.
            if(!Multiplayer.InSession || Multiplayer.LocalPlayer!=s.Slot ||
                !CanAccess(Multiplayer.Player(s.Slot),s.Colony))
            {
                checkPlayer=0;
                return;
            }
            p.Busy=false;
            p.InFlight=null;
            try
            {
                if(status!=ActionStatus.Completed||result is not string[] response)
                    throw new InvalidOperationException(reason??"missing response");
                s.Accept(p,PreferenceCodec.Unpack(response),sent);
                p.Uncertain=null;
            }
            catch(Exception ex)
            {
                p.Dirty|=sent!=null;
                p.Refresh|=revision<0;
                p.Uncertain??=sent;
                Log.WarningOnce(Prefix+"sync failed: "+ex.GetBaseException().Message,3848121);
            }
        }
        try
        {
            if(Multiplayer.IsHost)Complete(ActionStatus.Completed,Sync(s.Colony,p.Id,revision,parts),null);
            else Multiplayer.RequestAction(action,Version,new object[]{s.Colony,p.Id,revision,parts},Complete);
        }
        catch
        {
            p.Dirty|=sent!=null;
            p.Uncertain??=sent;
            p.InFlight=null;
            p.Refresh|=revision<0;
            throw;
        }
    }
}
