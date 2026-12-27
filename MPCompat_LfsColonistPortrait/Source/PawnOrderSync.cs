using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsColonistPortrait
{
    public sealed class PortraitOrderStore : GameComponent
    {
        private Dictionary<string,string> profiles=new();
        private List<string> keys,values; private readonly object gate=new();
        public PortraitOrderStore(Game game){}
        public override void ExposeData()
        {
            lock(gate){Scribe_Collections.Look(ref profiles,"personalDisplayOrdersV1",LookMode.Value,LookMode.Value,ref keys,ref values);
            if(Scribe.mode==LoadSaveMode.PostLoadInit)profiles??=new();}
        }
        internal string Read(string player){lock(gate)return profiles.TryGetValue(player,out var value)?value:"";}
        internal void Save(string player,string payload){lock(gate)profiles[player]=payload;}
    }
    internal static class PawnOrderSync
    {
        private const int MaxBatchPawns=256,MaxPayloadLength=16000,MaxStoredPawns=768,Version=3;
        private static string setDisplayOrdersActionId,fetchActionId;
        private static FieldInfo clusterPawnsField,barLayoutTuckedField;
        private static PropertyInfo clusterFoldedProp;
        private static MethodInfo placeMethod;
        private static Game loadedGame;
        private static string loadedKey;
        private static bool loaded,loading,saving;
        private static long nextLoadAttempt;
        private static Dictionary<int,int> localOrders=new();
        private static PortraitOrderStore Store=>Current.Game?.GetComponent<PortraitOrderStore>();
        private static bool LocalActor=>Multiplayer.CurrentPlayer==Multiplayer.LocalPlayer;
        private static readonly MethodInfo VanillaSort=AccessTools.Method(typeof(PlayerPawnsDisplayOrderUtility),nameof(PlayerPawnsDisplayOrderUtility.Sort),new[]{typeof(List<Pawn>)});
        private static readonly MethodInfo ReplacementSort=AccessTools.Method(typeof(PawnOrderSync),nameof(SortLocal));
        internal static void Install(Harmony harmony)
        {
            if(!Multiplayer.Supports(nameof(Multiplayer.ControlRefusal))||!Multiplayer.Supports(nameof(Multiplayer.PlayerKey)))return;
            var drawer=AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarDrawer");
            var cluster=AccessTools.TypeByName("UIRethemed.ColonistPortrait.Cluster");
            var layout=AccessTools.TypeByName("UIRethemed.ColonistPortrait.BarLayout");
            var reorder=drawer==null||cluster==null?null:AccessTools.Method(drawer,"Reorder",new[]{cluster,typeof(int),typeof(int)});
            placeMethod=drawer==null?null:AccessTools.Method(drawer,"Place",new[]{typeof(Pawn),typeof(int)});
            var before=drawer==null?null:AccessTools.Method(drawer,"PlaceBefore",new[]{typeof(Pawn),typeof(Pawn)});
            var after=drawer==null?null:AccessTools.Method(drawer,"PlaceAfter",new[]{typeof(Pawn),typeof(Pawn)});
            clusterPawnsField=cluster==null?null:AccessTools.Field(cluster,"pawns");
            clusterFoldedProp=cluster==null?null:AccessTools.Property(cluster,"Folded");
            barLayoutTuckedField=layout==null?null:AccessTools.Field(layout,"Tucked");
            if(reorder==null||placeMethod==null||before==null||after==null||clusterPawnsField==null||clusterFoldedProp==null){Log.Warning("[MPCompat_LfsColonistPortrait] Personal order bindings missing.");return;}
            var sortSites=AccessTools.GetDeclaredMethods(typeof(ColonistBar)).Where(m=>m.GetMethodBody()!=null&&PatchProcessor.GetOriginalInstructions(m).Any(i=>i.Calls(VanillaSort))).ToList();
            var vanillaReorder=AccessTools.Method(typeof(ColonistBar),"Reorder",new[]{typeof(int),typeof(int),typeof(int)});
            if(sortSites.Count==0||vanillaReorder==null){Log.Warning("[MPCompat_LfsColonistPortrait] Vanilla order sites missing; personal order not installed.");return;}
            if(!Valid(Multiplayer.RegisterLocalField(typeof(PortraitOrderStore),"profiles"))){Log.Warning("[MPCompat_LfsColonistPortrait] Saved personal order field registration refused.");return;}
            setDisplayOrdersActionId=Multiplayer.RegisterAction(typeof(PawnOrderSync),nameof(SetPawnDisplayOrdersAction),Version,ActionPolicy.CancelNullArguments);
            fetchActionId=Multiplayer.RegisterAction(typeof(PawnOrderSync),nameof(FetchOrders),Version,ActionPolicy.CancelNullArguments);
            if(!Valid(setDisplayOrdersActionId)||!Valid(fetchActionId)){Log.Error("[MPCompat_LfsColonistPortrait] Personal order actions unavailable.");return;}
            foreach(var m in new[]{reorder,placeMethod,before,after,vanillaReorder})Multiplayer.RegisterLocalMethod(m);
            harmony.Patch(reorder,prefix:new HarmonyMethod(typeof(PawnOrderSync),nameof(BarDrawer_Reorder_Prefix)));
            harmony.Patch(placeMethod,prefix:new HarmonyMethod(typeof(PawnOrderSync),nameof(BarDrawer_Place_Prefix)));
            harmony.Patch(before,prefix:new HarmonyMethod(typeof(PawnOrderSync),nameof(PlaceBeforePrefix)));
            harmony.Patch(after,prefix:new HarmonyMethod(typeof(PawnOrderSync),nameof(PlaceAfterPrefix)));
            harmony.Patch(vanillaReorder,prefix:new HarmonyMethod(typeof(PawnOrderSync),nameof(VanillaReorderPrefix)));
            foreach(var m in sortSites)harmony.Patch(m,transpiler:new HarmonyMethod(typeof(PawnOrderSync),nameof(SortTranspiler)));
            harmony.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:new HarmonyMethod(typeof(PawnOrderSync),nameof(Tick)));
            Log.Message("[MPCompat_LfsColonistPortrait] Personal display order store and UI-only sorting installed.");
        }
        private static bool Valid(string x)=>!string.IsNullOrEmpty(x)&&!x.StartsWith("refused|",StringComparison.OrdinalIgnoreCase);
        private static bool Allowed=>loaded&&!saving&&LocalActor;
        private static int Order(Pawn p)=>p?.playerSettings==null?999999:(loaded&&localOrders.TryGetValue(p.thingIDNumber,out int v)?v:p.playerSettings.displayOrder);
        private static IEnumerable<CodeInstruction> SortTranspiler(IEnumerable<CodeInstruction> original)
        {
            foreach(var instruction in original){if(instruction.Calls(VanillaSort)){instruction.opcode=OpCodes.Call;instruction.operand=ReplacementSort;}yield return instruction;}
        }
        // Only calls from the vanilla ColonistBar cache are replaced; the pawn's
        // real displayOrder is never mutated by a multiplayer reorder request.
        private static void SortLocal(List<Pawn> pawns)
        {
            if(!Multiplayer.InSession||!loaded||!LocalActor){PlayerPawnsDisplayOrderUtility.Sort(pawns);return;}
            var ordered=pawns.OrderBy(Order).ThenBy(p=>p?.thingIDNumber??int.MaxValue).ToList();
            pawns.Clear();pawns.AddRange(ordered);
        }
        private static bool BarDrawer_Reorder_Prefix(object cluster,int from,int to)
        {
            if(!Multiplayer.InSession)return true;
            if(!Allowed||cluster==null||(clusterFoldedProp.GetValue(cluster) is bool folded&&folded))return false;
            if(clusterPawnsField.GetValue(cluster) is List<Pawn> pawns)Reorder(pawns,from,to);
            return false;
        }
        private static bool VanillaReorderPrefix(ColonistBar __instance,int from,int to,int entryGroup)
        {
            if(!Multiplayer.InSession)return true;
            if(!Allowed)return false;
            var pawns=__instance.Entries.Where(e=>e.group==entryGroup&&e.pawn!=null).Select(e=>e.pawn).ToList();
            Reorder(pawns,from,to);return false;
        }
        private static void Reorder(List<Pawn> pawns,int from,int to)
        {
            if(pawns==null||from<0||from>=pawns.Count)return;
            var moving=pawns[from];var target=to>=0&&to<pawns.Count?pawns[to]:null;
            if(moving?.playerSettings==null||target==moving)return;
            int order=target!=null?Order(target):Order(pawns[^1])+1;
            var planned=new Dictionary<Pawn,int>();
            var seen=new HashSet<Pawn>();
            if(Find.ColonistBar?.Entries!=null)
                foreach(var e in Find.ColonistBar.Entries){
                    Pawn p=e.pawn;if(p?.playerSettings==null||!seen.Add(p))continue;
                    int cur=Order(p);int next=cur==order?(target!=null&&pawns.Contains(p)?cur+1:cur):(cur>order?cur+1:cur-1);
                    planned[p]=next;
                }
            planned[moving]=order;RequestDisplayOrderUpdate(planned);
        }
        private static bool PlaceBeforePrefix(Pawn pawn,Pawn at)
        {
            if(!Multiplayer.InSession)return true;
            if(Allowed&&pawn!=null&&at!=null)Place(pawn,Order(at));return false;
        }
        private static bool PlaceAfterPrefix(Pawn pawn,Pawn at)
        {
            if(!Multiplayer.InSession)return true;
            if(Allowed&&pawn!=null&&at!=null)Place(pawn,Order(at)+1);return false;
        }
        private static bool BarDrawer_Place_Prefix(Pawn pawn,int order)
        {
            if(!Multiplayer.InSession)return true;
            if(Allowed&&pawn!=null)Place(pawn,order);return false;
        }
        private static void Place(Pawn pawn,int order)
        {
            if(pawn?.playerSettings==null)return;
            var planned=new Dictionary<Pawn,int>();var seen=new HashSet<Pawn>{pawn};
            void Bump(Pawn p){if(p?.playerSettings!=null&&seen.Add(p)&&Order(p)>=order)planned[p]=Order(p)+1;}
            if(Find.ColonistBar?.Entries!=null)foreach(var e in Find.ColonistBar.Entries)Bump(e.pawn);
            if(barLayoutTuckedField?.GetValue(null) is List<Pawn> tucked)foreach(var p in tucked)Bump(p);
            planned[pawn]=order;RequestDisplayOrderUpdate(planned);
        }
        private static void Refresh(){Find.ColonistBar?.MarkColonistsDirty();MainTabWindowUtility.NotifyAllPawnTables_PawnsChanged();}
        private static void RequestDisplayOrderUpdate(Dictionary<Pawn,int> planned)
        {
            if(!Allowed||planned.Count==0)return;
            int slot=Multiplayer.LocalPlayer;
            var desired=planned.Where(kv=>kv.Key!=null&&!kv.Key.Discarded&&kv.Key.playerSettings!=null&&Order(kv.Key)!=kv.Value&&Multiplayer.CanControl(slot,kv.Key)).ToDictionary(kv=>kv.Key.thingIDNumber,kv=>kv.Value);
            if(desired.Count==0)return;
            if(desired.Count>MaxBatchPawns){Log.Warning("[MPCompat_LfsColonistPortrait] Too many pawns to reorder.");return;}
            string payload=Encode(desired);var sentGame=loadedGame;string key=loadedKey;saving=true;
            void Complete(string accepted){
                if(!ReferenceEquals(loadedGame,sentGame)||loadedKey!=key)return;
                saving=false;
                foreach(string s in accepted.Split(',',StringSplitOptions.RemoveEmptyEntries)){
                    if(int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out int id)&&desired.TryGetValue(id,out var order))localOrders[id]=order;
                }
                Refresh();
            }
            if(Multiplayer.IsHost){try{Complete(SetOrders(slot,payload));}catch(Exception e){saving=false;Log.Warning("[MPCompat_LfsColonistPortrait] Order refused: "+e.Message);}return;}
            Multiplayer.RequestAction(setDisplayOrdersActionId,Version,new object[]{payload},(status,result,reason)=>{
                if(!ReferenceEquals(loadedGame,sentGame)||loadedKey!=key)return;
                if(status==ActionStatus.Completed&&result is string applied)Complete(applied);
                else{saving=false;Log.Warning("[MPCompat_LfsColonistPortrait] Order refused: "+reason);}
            });
        }
        private static string PlayerKey(int slot)
        {
            string key=Multiplayer.PlayerKey(slot);
            if(string.IsNullOrEmpty(key)||key.Length>512)throw new InvalidOperationException("Unknown player key.");
            return key;
        }
        private static string FetchOrders()=>Store?.Read(PlayerKey(Multiplayer.CurrentPlayer))??throw new InvalidOperationException("Order store unavailable.");
        private static string SetPawnDisplayOrdersAction(string updatesCsv)=>SetOrders(Multiplayer.CurrentPlayer,updatesCsv);
        private static string SetOrders(int slot,string payload)
        {
            var caller=Multiplayer.Players.FirstOrDefault(p=>p.Slot==slot);
            if(caller!=null&&caller.IsSpectator)throw new InvalidOperationException("Spectators cannot reorder colonists.");
            var desired=Decode(payload,MaxBatchPawns);
            if(desired.Count==0)throw new InvalidOperationException("Empty order request.");
            if(Store==null)throw new InvalidOperationException("Missing order store.");
            var key=PlayerKey(slot);var orders=Decode(Store.Read(key),MaxStoredPawns);
            var accepted=new Dictionary<int,int>();var visited=new HashSet<int>();
            void Process(Pawn p){
                if(p==null||p.Discarded||p.playerSettings==null||!desired.TryGetValue(p.thingIDNumber,out var v)||!visited.Add(p.thingIDNumber)||!Multiplayer.CanControl(slot,p))return;
                accepted[p.thingIDNumber]=v;orders[p.thingIDNumber]=v;
            }
            if(Find.Maps!=null)foreach(var map in Find.Maps)if(map?.mapPawns?.AllPawns!=null)foreach(var p in map.mapPawns.AllPawns)Process(p);
            if(Find.WorldObjects?.Caravans!=null)foreach(var car in Find.WorldObjects.Caravans)if(car?.PawnsListForReading!=null)foreach(var p in car.PawnsListForReading)Process(p);
            if(Find.WorldPawns?.AllPawnsAliveOrDead!=null)foreach(var p in Find.WorldPawns.AllPawnsAliveOrDead)Process(p);
            if(accepted.Count==0)throw new InvalidOperationException("No controlled pawn in order request.");
            string save=Encode(orders);
            if(orders.Count>MaxStoredPawns||save.Length>MaxPayloadLength)throw new InvalidOperationException("Personal order data exceeded size limit.");
            Store.Save(key,save);return string.Join(",",accepted.Keys.Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        }
        internal static Dictionary<int,int> Decode(string csv,int limit)
        {
            if(csv==null||csv.Length>MaxPayloadLength)throw new InvalidOperationException("Invalid order data length.");
            var desired=new Dictionary<int,int>();
            if(csv.Length==0)return desired;
            var parts=csv.Split(',');
            if(parts.Length>limit)throw new InvalidOperationException("Too many order entries.");
            foreach(var part in parts){
                var fields=part.Split(':');
                if(fields.Length!=2||!int.TryParse(fields[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out int id)||id<=0||!int.TryParse(fields[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int order)||Math.Abs((long)order)>10000000||!desired.TryAdd(id,order))throw new InvalidOperationException("Malformed order entry.");
            }
            return desired;
        }
        internal static string Encode(Dictionary<int,int> data)=>string.Join(",",data.OrderBy(kv=>kv.Key).Select(kv=>kv.Key.ToString(CultureInfo.InvariantCulture)+":"+kv.Value.ToString(CultureInfo.InvariantCulture)));
        private static void Tick()
        {
            if(!Multiplayer.InSession){loadedGame=null;loadedKey=null;loaded=loading=saving=false;localOrders.Clear();return;}
            if(!LocalActor||Scribe.mode!=LoadSaveMode.Inactive||Current.ProgramState!=ProgramState.Playing||Current.Game==null||Store==null)return;
            string key=Multiplayer.PlayerKey(Multiplayer.LocalPlayer);if(string.IsNullOrEmpty(key))return;
            if(!ReferenceEquals(loadedGame,Current.Game)||loadedKey!=key){loadedGame=Current.Game;loadedKey=key;loaded=loading=saving=false;localOrders=new();nextLoadAttempt=0;}
            if(loaded||loading||Environment.TickCount64<nextLoadAttempt)return;
            loading=true;nextLoadAttempt=Environment.TickCount64+2000;var sentGame=loadedGame;
            void Complete(string payload){
                if(!ReferenceEquals(loadedGame,sentGame)||loadedKey!=key)return;
                loading=false;try{localOrders=Decode(payload,MaxStoredPawns);loaded=true;Refresh();}
                catch(Exception e){Log.Warning("[MPCompat_LfsColonistPortrait] Order restore failed: "+e.Message);}
            }
            if(Multiplayer.IsHost){Complete(Store.Read(key));return;}
            Multiplayer.RequestAction(fetchActionId,Version,new object[]{},(status,result,reason)=>{
                if(status==ActionStatus.Completed&&result is string data)Complete(data);
                else if(ReferenceEquals(loadedGame,sentGame)&&loadedKey==key){loading=false;Log.Warning("[MPCompat_LfsColonistPortrait] Order fetch failed: "+reason);}
            });
        }
    }
}
