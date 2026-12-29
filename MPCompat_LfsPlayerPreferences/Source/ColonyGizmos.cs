using System;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsPlayerPreferences;

internal static partial class ColonyGizmos
{
    private const int Version=1;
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
        foreach(var method in new[]{AccessTools.Method(settingsType,"SaveNow"),AccessTools.Method(nativeBar,"Changed"),
            AccessTools.Method(nativePawns,"SetCustom"),AccessTools.Method(nativePawns,"CopyInto"),
            AccessTools.Method(forget.DeclaringType,"CopyDefault")})
            h.Patch(method,postfix:Patch(nameof(Edited)));
        h.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:Patch(nameof(Tick)));
        h.Patch(AccessTools.Method(typeof(GenScene),"GoToMainMenu"),prefix:Patch(nameof(Leave)));
    }

    // Only the host's roster identifies the colony. Group 0 is the cooperative, single-settlement mode.
    private static string[] Sync(int expectedColony,int revision,string[] parts)
    {
        if(!Multiplayer.IsHost||!Multiplayer.InSession)throw new InvalidOperationException("No active host.");
        int colony=Authorize(Multiplayer.Player(Multiplayer.CurrentPlayer),expectedColony);
        var store=Current.Game?.GetComponent<PlayerPreferenceStore>();
        var payload=PreferenceCodec.Unpack(parts);
        string record=Exchange(store,colony,revision,payload);
        if(string.IsNullOrEmpty(payload)&&Revision(record)==revision)return Array.Empty<string>();
        return PreferenceCodec.Pack(record);
    }

    private const string Channel="mpcompat.lfs.gizmos.v1";
    private const int MessageLimit=16384;

    // Notify only after the host commits, outside the store lock. A lost notification is
    // recovered by the regular revision check. The writer already receives an acknowledgement.
    private static void Publish(int colony,string record)
    {
        try
        {
            int author=Multiplayer.CurrentPlayer;
            string message=colony.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+record;
            if(message.Length>MessageLimit)message=message.Substring(0,message.LastIndexOf(':')+1);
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

    // CT can dispatch synchronously on the host while it is handling another player's action.
    // Queue the newest revision and let the local UI update recheck the active colony first.
    private static void Receive(string message)
    {
        var s=session;
        if(s==null||string.IsNullOrEmpty(message)||message.Length>MessageLimit)return;
        int split=message.IndexOf(':');
        if(split<1||!int.TryParse(message.AsSpan(0,split),out int colony)||colony!=s.Colony)return;
        string record=message.Substring(split+1);
        int colon=record.IndexOf(':');
        if(colon<1||!int.TryParse(record.AsSpan(0,colon),out int revision)||revision<=s.Revision)return;
        lock(s)
        {
            if(s.Pending==null||revision>Revision(s.Pending))s.Pending=record;
        }
        checkPlayer=0;
    }

    private static void ApplyPending(Session s)
    {
        if(s.Revision<0)return; // Wait for this session's initial authenticated read.
        string record;
        lock(s){record=s.Pending;s.Pending=null;}
        if(record==null||Revision(record)<=s.Revision)return;
        if(record.EndsWith(":",StringComparison.Ordinal))
        {
            // Large records use the original chunked action transport immediately.
            s.NextPoll=0;
            return;
        }
        try{s.Accept(record,null);}
        catch(Exception ex)
        {
            s.NextPoll=0;
            Log.WarningOnce(Prefix+"live update rejected, refreshing: "+ex.Message,3848123);
        }
    }

    private static int Authorize(MpPlayer player,int expectedColony)
    {
        if(player==null||!player.Connected||player.IsSpectator||player.Colony<0||player.Colony!=expectedColony)
            throw new InvalidOperationException("No access to this settlement.");
        return player.Colony;
    }

    private sealed class Session
    {
        internal readonly Game Game;
        internal readonly int Colony,Slot;
        internal readonly object Settings,Saved;
        internal object Original,OriginalMulti;
        internal int Revision=-1,Request;
        internal bool Busy,Dirty,WritingXml;
        internal long Deadline,NextPoll;
        internal string Baseline,Pending;

        internal Session(Game game,int colony,int slot,object instance)
        {
            Game=game;Colony=colony;Slot=slot;Settings=instance;
            Saved=Activator.CreateInstance(nativePawns,new object[]{game});
            Original=single.GetValue(instance);
            OriginalMulti=multi.GetValue(instance);
            // Never upload an unrelated profile as the first layout for a new colony.
            single.SetValue(instance,Activator.CreateInstance(nativeBar));
            multi.SetValue(instance,Activator.CreateInstance(nativeBar));
            forget.Invoke(null,null);
        }

        internal void Accept(string record,string sent)
        {
            if(record==null)return; // unchanged poll
            int next=ColonyGizmos.Revision(record);
            if(next<Revision)return;
            string payload=record.Substring(record.IndexOf(':')+1);
            if(sent!=null && payload==sent)
            {
                // Keep later edits and active editor references while acknowledging an earlier write.
                Baseline=sent;
            }
            else if(next!=Revision)
            {
                if(Revision<0 && next==0)
                {
                    if(!Dirty)Baseline=Encode(Settings,Saved);
                }
                else
                {
                    bool conflict=Dirty||sent!=null;
                    Restore(Settings,Saved,payload);
                    Baseline=Encode(Settings,Saved);
                    Dirty=false;
                    if(conflict)Log.Warning(Prefix+"another controller changed this layout. Restored the newer host version.");
                }
            }
            Revision=next;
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

    private static void Edited()
    {
        if(session!=null&&!session.WritingXml&&Scribe.mode==LoadSaveMode.Inactive &&
            session.Game==Current.Game && Multiplayer.CurrentPlayer==session.Slot)session.Dirty=true;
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
        if(s.Busy && now<s.Deadline)return;
        if(s.Busy){s.Busy=false;s.Request++;s.Dirty=true;}
        ApplyPending(s);
        string sent=null;
        if(s.Revision>=0 && s.Dirty)
        {
            var current=Encode(s.Settings,s.Saved);
            if(current!=s.Baseline)sent=current;
            s.Dirty=false;
        }
        if(sent==null && now<s.NextPoll)return;
        s.NextPoll=now+1800;
        s.Deadline=now+12000;
        s.Busy=true;
        int request=++s.Request;
        var parts=PreferenceCodec.Pack(sent);
        void Complete(ActionStatus status,object result,string reason)
        {
            if(session!=s||s.Request!=request||s.Game!=Current.Game)return;
            s.Busy=false;
            try
            {
                if(status!=ActionStatus.Completed||result is not string[] response)
                    throw new InvalidOperationException(reason??"missing response");
                s.Accept(PreferenceCodec.Unpack(response),sent);
            }
            catch(Exception ex)
            {
                s.Dirty|=sent!=null;
                Log.WarningOnce(Prefix+"sync failed: "+ex.GetBaseException().Message,3848121);
            }
        }
        if(Multiplayer.IsHost)Complete(ActionStatus.Completed,Sync(s.Colony,s.Revision,parts),null);
        else Multiplayer.RequestAction(action,Version,new object[]{s.Colony,s.Revision,parts},Complete);
    }
}
