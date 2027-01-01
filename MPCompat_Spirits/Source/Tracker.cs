using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_Spirits;

internal static class Tracker
{
    private const int Version=1;
    private static string action;
    private static Game game;
    private static int slot,site,serial;
    private static long nextCheck,lastPoll,lastGood;
    private static bool inFlight;
    private static readonly HashSet<int> warned=new();

    internal static void Install(Assembly core)
    {
        Bridge.BindTimer();
        action=Multiplayer.RegisterAction(typeof(Tracker),nameof(Fetch),Version,ActionPolicy.CancelNullArguments);
        var h=new Harmony("mpcompat.spirits.tracker");
        try
        {
            QuestView.Install(h,core);
            h.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:new HarmonyMethod(typeof(Tracker),nameof(Update)));
        }
        catch { h.UnpatchAll(h.Id); throw; }
    }

    internal static bool Allowed(MpPlayer player,int requested) =>
        requested>0 && player!=null && player.Connected && !player.IsSpectator && player.Colony==requested;

    private static string[] Fetch(int requested)
    {
        if(!Multiplayer.InSession || !Multiplayer.IsHost ||
            !Allowed(Multiplayer.Player(Multiplayer.CurrentPlayer),requested)) return Array.Empty<string>();
        return Pack(Bridge.Read(requested));
    }

    internal static string[] Pack(List<SpiritRow> rows)
    {
        var json=JsonSerializer.Serialize(rows);
        if(json.Length>28000) throw new InvalidOperationException("Spirit list exceeds the multiplayer transport limit.");
        // Default JSON escaping makes the payload ASCII. Keep each CT string under 16 KiB.
        return json.Chunk(7000).Select(c=>new string(c)).ToArray();
    }

    private static void Clear()
    {
        game=null;
        serial++;
        lastGood=lastPoll=0;
        inFlight=false;
        warned.Clear();
        QuestView.Clear();
    }

    internal static bool CurrentView => game!=null && game==Current.Game && Multiplayer.InSession &&
        Multiplayer.LocalPlayer==slot && Allowed(Multiplayer.Player(slot),site);

    private static void Update()
    {
        try
        {
            if(!Multiplayer.InSession || Current.Game==null || Current.ProgramState!=ProgramState.Playing)
            {
                if(game!=null) Clear();
                return;
            }
            if(Multiplayer.LocalPlayer<0)
            {
                if(game!=null) Clear();
                return;
            }
            if(Multiplayer.CurrentPlayer!=Multiplayer.LocalPlayer) return;
            long now=Environment.TickCount64;
            if(now<nextCheck) return;
            nextCheck=now+250;
            if(game!=null && !CurrentView) Clear();
            if(game==null)
            {
                var player=Multiplayer.Player(Multiplayer.LocalPlayer);
                if(player==null || !Allowed(player,player.Colony)) return;
                game=Current.Game;
                slot=Multiplayer.LocalPlayer;
                site=player.Colony;
            }
            if(lastGood!=0 && now-lastGood>60000) QuestView.Clear();
            int period=inFlight ? 15000 : Find.WindowStack?.WindowOfType<MainTabWindow_Quests>()!=null ? 2000 : 15000;
            if(lastPoll!=0 && now-lastPoll<period) return;
            lastPoll=now;
            inFlight=true;
            int request=++serial;
            if(Multiplayer.IsHost) Receive(request,Fetch(site));
            else Multiplayer.RequestAction(action,Version,new object[]{site},(status,result,reason)=>{
                if(status!=ActionStatus.Pending)
                    Receive(request,status==ActionStatus.Completed ? result as string[] : null);
            });
        }
        catch(Exception ex) { Warn(ex); }
    }

    private static void Receive(int request,string[] chunks)
    {
        try
        {
            if(request!=serial || !CurrentView) return;
            inFlight=false;
            if(chunks==null || chunks.Length==0) return;
            var rows=JsonSerializer.Deserialize<List<SpiritRow>>(string.Concat(chunks));
            lastGood=Environment.TickCount64;
            bool fr=LanguageDatabase.activeLanguage?.folderName?.StartsWith("French",StringComparison.OrdinalIgnoreCase)==true;
            QuestView.Apply(rows,fr,Find.TickManager.TicksGame);
            warned.RemoveWhere(id=>!rows.Any(r=>r.Id==id && r.Soon));
            var names=rows.Where(r=>r.Soon && warned.Add(r.Id)).Select(r=>r.Name).ToList();
            if(names.Count==0) return;
            using(Multiplayer.LocalScope())
                Messages.Message((fr ? "La prochaine lune des esprits est attendue dans un jour ou moins pour " :
                    "The next Spirit Moon is due within a day for ")+string.Join(", ",names)+".",
                    MessageTypeDefOf.NeutralEvent,historical:false);
        }
        catch(Exception ex) { Warn(ex); }
    }

    private static void Warn(Exception ex) =>
        Log.WarningOnce("[MPCompat_Spirits] Cannot refresh Spirit quests. "+ex.Message,17104432);
}
