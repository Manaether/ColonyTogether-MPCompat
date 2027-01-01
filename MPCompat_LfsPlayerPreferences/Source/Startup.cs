using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_LfsPlayerPreferences
{
    // Only host writes this component. Fetch actions return just the authenticated
    // player's own partition; it is deliberately not sent as a component snapshot.
    public sealed class PlayerPreferenceStore : GameComponent
    {
        private Dictionary<string,string> values = new();
        private List<string> keys, data;
        public PlayerPreferenceStore(Game game) { }
        public override void ExposeData()
        {
            lock(this){Scribe_Collections.Look(ref values,"playerPreferencesV1",LookMode.Value,LookMode.Value,ref keys,ref data);
            if(Scribe.mode==LoadSaveMode.PostLoadInit) values ??= new();}
        }
        private static string Key(string player,string kind) => player.Length + ":" + player + ":" + kind;
        internal void Remove(string player,string kind) {lock(this)values.Remove(Key(player,kind));}
        public string Read(string player,string kind) {lock(this)return values.TryGetValue(Key(player,kind),out var value)?value:null;}
        public void Store(string player,string kind,string value) {lock(this){values??=new();values[Key(player,kind)]=value;}}
    }

    public sealed class TemplateData
    {
        public string Id {get;set;}
        public string Label {get;set;}
        public string Icon {get;set;}
        public string Color {get;set;}
        public string Description {get;set;}
        public bool Hidden {get;set;}
        public int Order {get;set;}
        public List<string> Hours {get;set;}
        public Dictionary<string,int> Work {get;set;}
        public int Scale {get;set;}=4;
        public bool AutoAssign {get;set;}=true;
    }
    public sealed class TemplateListData
    {
        public int Next {get;set;}=1;
        public List<TemplateData> Templates {get;set;}=new();
    }
    public static class PreferenceCodec
    {
        public const int Limit=28000; // CT max decoded string 16384; arrays max total 32768
        public static string[] Pack(string text)
        {
            if(text==null) return Array.Empty<string>();
            if(text.Length>Limit) throw new InvalidOperationException("Preference data exceeds transport limit.");
            var list=new List<string>();
            for(int i=0;i<text.Length;) { int len=Math.Min(7000,text.Length-i); if(i+len<text.Length && char.IsHighSurrogate(text[i+len-1]))len--; list.Add(text.Substring(i,len));i+=len; }
            return list.ToArray();
        }
        public static string Unpack(string[] parts)
        {
            if(parts==null || parts.Length>5 || parts.Any(x=>x==null||x.Length>7000))throw new InvalidOperationException("Malformed preference chunks.");
            if(parts.Length==0)return null;
            var text=string.Concat(parts);
            if(text.Length>Limit)throw new InvalidOperationException("Preference data exceeds transport limit.");
            return text;
        }
        public static string Validate(string kind,string value)
        {
            if(string.IsNullOrEmpty(value)||value.Length>Limit)throw new InvalidOperationException("Invalid preference size.");
            try{
                if(kind=="favorites"){
                    var fav=JsonSerializer.Deserialize<List<string>>(value);
                    if(fav==null||fav.Count>256||fav.Any(x=>!StringOk(x,512,false))||fav.Distinct(StringComparer.Ordinal).Count()!=fav.Count)throw new InvalidOperationException("Invalid favorites.");
                    return JsonSerializer.Serialize(fav);
                }
                if(kind=="roles"){
                    var roles=JsonSerializer.Deserialize<Dictionary<string,string[]>>(value);
                    if(roles==null||roles.Count>256||roles.Any(x=>!StringOk(x.Key,128,false)||x.Value==null||x.Value.Length>32||x.Value.Any(y=>!StringOk(y,192,false))||x.Value.Distinct(StringComparer.Ordinal).Count()!=x.Value.Length))throw new InvalidOperationException("Invalid role assignments.");
                    return JsonSerializer.Serialize(roles.OrderBy(x=>x.Key,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Value));
                }
                if(kind!="schedule"&&kind!="work")throw new InvalidOperationException("Unknown preference kind.");
                var data=JsonSerializer.Deserialize<TemplateListData>(value);
                if(data==null||data.Next<1||data.Next>10000000||data.Templates==null||data.Templates.Count>128)throw new InvalidOperationException("Invalid template list.");
                var ids=new HashSet<string>(StringComparer.Ordinal);
                foreach(var t in data.Templates){
                    if(t==null||!StringOk(t.Id,192,false)||(!t.Id.StartsWith("own:",StringComparison.Ordinal)&&!t.Id.StartsWith("def:",StringComparison.Ordinal))||!ids.Add(t.Id)||!StringOk(t.Label,160)||!StringOk(t.Icon,160)||!StringOk(t.Color,40)||!StringOk(t.Description,1000)||Math.Abs((long)t.Order)>1000000)throw new InvalidOperationException("Invalid template.");
                    if(kind=="schedule"){
                        if(t.Hours==null||t.Hours.Count!=24||t.Hours.Any(x=>!StringOk(x,160,false)))throw new InvalidOperationException("Invalid schedule hours.");
                        t.Work=null;
                    }else{
                        if(t.Work==null||t.Work.Count>256||t.Scale<1||t.Scale>9||t.Work.Any(x=>!StringOk(x.Key,160,false)||x.Value<0||x.Value>9))throw new InvalidOperationException("Invalid work priorities.");
                        t.Hours=null;t.Work=t.Work.OrderBy(x=>x.Key,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Value);
                    }
                }
                return JsonSerializer.Serialize(data);
            }catch(JsonException e){throw new InvalidOperationException("Invalid preference JSON.",e);}
        }
        public static bool Kind(string value) => value=="favorites"||value=="schedule"||value=="work"||value=="roles";
        private static bool StringOk(string value,int max,bool nullable=true)=>value==null?nullable:value.Length<=max&&(nullable||value.Length>0)&&!value.Contains('\0');
    }

    [StaticConstructorOnStartup]
    public static class Startup
    {
        private const int Version=1;
        private sealed class Binding
        {
            public string Kind;
            public FieldInfo Settings;
            public FieldInfo List, Next;
            public Type Template;
            public MethodInfo Dirty;
            public object Instance=>Settings.GetValue(null);
        }
        private sealed class Runtime
        {
            public bool Ready,Loading,Saving;
            public string LastSaved;
            public long LastAttempt;
        }
        private static readonly Dictionary<string,Binding> bindings=new();
        private static readonly Dictionary<string,Runtime> runtime=new();
        private static Dictionary<string,string[]> roles=new();
        private static Game game;
        private static string localKey;
        private static long nextPoll;
        private static string fetchAction,saveAction,scheduleAction;
        private static MethodInfo scheduleGive, undoRoles, workDirty;
        [ThreadStatic]private static int mutationDepth;
        private static bool Personal => Multiplayer.InSession && Current.ProgramState==ProgramState.Playing;
        private static bool LocalActor => Multiplayer.CurrentPlayer==Multiplayer.LocalPlayer;
        private static PlayerPreferenceStore Store=>Current.Game?.GetComponent<PlayerPreferenceStore>();

        static Startup()
        {
            if(!Multiplayer.Available||Multiplayer.HostApiVersion<11)return;
            fetchAction=Multiplayer.RegisterAction(typeof(Startup),nameof(Fetch),Version,ActionPolicy.CancelNullArguments);
            saveAction=Multiplayer.RegisterAction(typeof(Startup),nameof(Save),Version,ActionPolicy.CancelNullArguments);
            if(!ValidAction(fetchAction)||!ValidAction(saveAction)){Log.Error("[MPCompat_PlayerPreferences] Actions unavailable.");return;}
            // Keep the saved database field out of live application on clients. Unlike RegisterLocalComponent, RegisterLocalField permits Scribe-backed fields. Host save holds the real database.
            if(!ValidAction(Multiplayer.RegisterLocalField(typeof(PlayerPreferenceStore),"values"))){Log.Error("[MPCompat_PlayerPreferences] Store field declaration refused.");return;}
            var h=new Harmony("mpcompat.lfs.playerpreferences");
            ColonyGizmos.Install();
            RegisterBinding(h,"favorites","Architect","ArchitectFilter",new[]{"favourites"},new[]{"ToggleFavourite","MoveFavourite"});
            RegisterBinding(h,"schedule","Schedule","Templates",new[]{"templateList","nextTemplate"},new[]{"Save","Remove","SetHidden"});
            if(ModsConfig.IsActive("mpcompat.lfs.work"))RegisterBinding(h,"work","Work","Templates",new[]{"templateList","nextTemplate"},new[]{"Save","Remove","SetHidden"});
            if(bindings.ContainsKey("schedule"))InstallSchedule(h);
            if(bindings.ContainsKey("work"))InstallRoles(h);
            h.Patch(AccessTools.Method(typeof(Root_Play),"Update"),postfix:new HarmonyMethod(typeof(Startup),nameof(Tick))); var write=AccessTools.Method(typeof(ModSettings),"Write",Type.EmptyTypes); if(write!=null)h.Patch(write,postfix:new HarmonyMethod(typeof(Startup),nameof(SettingsWritten)));
            Log.Message("[MPCompat_PlayerPreferences] Personal settings and authenticated save/load actions installed.");
        }
        private static bool ValidAction(string value)=>!string.IsNullOrEmpty(value)&&!value.StartsWith("refused|",StringComparison.OrdinalIgnoreCase);
        private static void RegisterBinding(Harmony h,string kind,string area,string ownerName,string[] fields,string[] mutations)
        {
            string ns="UIRethemed."+area+".";
            var settingsType=AccessTools.TypeByName(ns+"UIRethemed"+area+"Settings");
            var mod=AccessTools.TypeByName(ns+"UIRethemed"+area+"Mod");
            var owner=AccessTools.TypeByName(ns+ownerName);
            if(settingsType==null||mod==null||owner==null)return;
            var setting=AccessTools.Field(mod,"Settings");
            var list=AccessTools.Field(settingsType,fields[0]);
            var next=fields.Length>1?AccessTools.Field(settingsType,fields[1]):null;
            var dirty=AccessTools.Method(owner,"SetDirty",Type.EmptyTypes);
            var methods=mutations.Select(n=>AccessTools.Method(owner,n)).ToArray();
            if(setting==null||list==null||dirty==null||(fields.Length>1&&next==null)||methods.Any(m=>m==null)){
                Log.Warning("[MPCompat_PlayerPreferences] Binding incomplete: "+kind);return;
            }
            var b=new Binding{Kind=kind,Settings=setting,List=list,Next=next,Template=fields.Length>1?list.FieldType.GetGenericArguments()[0]:null,Dirty=dirty};
            if(b.Template!=null){
                var common=new[]{"id","label","icon","color","description","hidden","order"};
                if(common.Concat(kind=="schedule"?new[]{"hours"}:new[]{"work","scale","autoAssign"}).Any(n=>AccessTools.Field(b.Template,n)==null)){Log.Warning("[MPCompat_PlayerPreferences] Template fields missing: "+kind);return;}
            }
            string result=Multiplayer.RegisterPersonalSettings(settingsType,kind=="favorites"?ArchitectWheel.PersonalPaths:fields);
            if(!ValidAction(result)){Log.Warning("[MPCompat_PlayerPreferences] Personal settings refused: "+kind+" "+result);return;}
            if(kind=="favorites"){
                try { methods=methods.Concat(ArchitectWheel.Install(h,list)).ToArray(); }
                catch(Exception e){Log.Warning("[MPCompat_PlayerPreferences] Architect wheel unavailable: "+e.Message);return;}
            }
            Multiplayer.RegisterCompatibilityFor(typeof(Startup),"LazyFridayStudio.UIRethemed."+area);
            bindings.Add(kind,b);
            foreach(var m in methods){Multiplayer.RegisterLocalMethod(m);h.Patch(m,prefix:new HarmonyMethod(typeof(Startup),nameof(MutationBegin)),postfix:new HarmonyMethod(typeof(Startup),nameof(MutationEnd)),finalizer:new HarmonyMethod(typeof(Startup),nameof(MutationFinally)));}
            Log.Message("[MPCompat_PlayerPreferences] Bound "+kind);
        }
        private static void InstallSchedule(Harmony h)
        {
            var t=AccessTools.TypeByName("UIRethemed.Schedule.Templates");
            var ed=AccessTools.TypeByName("UIRethemed.Schedule.ScheduleEdits");
            var give=AccessTools.Method(t,"Give");
            scheduleGive=AccessTools.Method(ed,"GiveDay",new[]{typeof(IList<Pawn>),typeof(TimeAssignmentDef[])});
            if(give==null||scheduleGive==null||AccessTools.Property(bindings["schedule"].Template,"Day")==null)return;
            scheduleAction=Multiplayer.RegisterAction(typeof(Startup),nameof(ApplySchedule),Version,ActionPolicy.CancelNullArguments);
            if(!ValidAction(scheduleAction))return;
            Multiplayer.RegisterLocalMethod(give);
            h.Patch(give,prefix:new HarmonyMethod(typeof(Startup),nameof(GiveSchedulePrefix)));
        }
        private static bool GiveSchedulePrefix(IList<Pawn> who,object template)
        {
            if(!Personal)return true;
            if(!LocalActor||!Ready("schedule")||who==null||template==null)return false;
            var day=(TimeAssignmentDef[])AccessTools.Property(template.GetType(),"Day").GetValue(template);
            if(day?.Length!=24)return false;
            var names=day.Select(d=>d?.defName).ToArray();
            if(names.Any(string.IsNullOrEmpty))return false;
            foreach(var p in who.Where(p=>p!=null&&Multiplayer.CanControl(Multiplayer.LocalPlayer,p)).Distinct()){
                if(Multiplayer.IsHost)ApplyScheduleFor(Multiplayer.LocalPlayer,p,names);
                else Multiplayer.RequestAction(scheduleAction,Version,new object[]{p,names},(status,_,reason)=>{
                    if(status!=ActionStatus.Completed)Log.Warning("[MPCompat_PlayerPreferences] Schedule assignment refused: "+reason);
                });
            }
            return false;
        }
        private static void ApplySchedule(Pawn pawn,string[] day)=>ApplyScheduleFor(Multiplayer.CurrentPlayer,pawn,day);
        private static void ApplyScheduleFor(int slot,Pawn pawn,string[] day)
        {
            if(pawn==null||pawn.Dead||pawn.Destroyed||pawn.timetable==null||!Multiplayer.CanControl(slot,pawn)||day==null||day.Length!=24)throw new InvalidOperationException("Invalid schedule request or pawn access.");
            var defs=day.Select(n=>DefDatabase<TimeAssignmentDef>.GetNamedSilentFail(n)).ToArray();
            if(defs.Any(d=>d==null))throw new InvalidOperationException("Unknown schedule activity.");
            scheduleGive.Invoke(null,new object[]{new List<Pawn>{pawn},defs});
        }
        private static void InstallRoles(Harmony h)
        {
            var wr=AccessTools.TypeByName("UIRethemed.Work.WorkRoles");
            var r=AccessTools.TypeByName("UIRethemed.Work.Roles");
            var history=AccessTools.TypeByName("UIRethemed.Work.UndoHistory");
            workDirty=AccessTools.Method(AccessTools.TypeByName("UIRethemed.Work.WorkData"),"SetDirty");
            undoRoles=AccessTools.Method(history,"NoteRoles");
            var ro=AccessTools.Method(wr,"RolesOf",new[]{typeof(Pawn)});
            var set=AccessTools.Method(wr,"SetRoles",new[]{typeof(Pawn),typeof(IEnumerable<string>)});
            var forget=AccessTools.Method(wr,"Forget",new[]{typeof(string)});
            if(ro==null||set==null||forget==null||r==null){Log.Warning("[MPCompat_PlayerPreferences] Work role bindings missing; no role patch installed.");return;}
            h.Patch(ro,prefix:new HarmonyMethod(typeof(Startup),nameof(RolesOfPrefix)));
            h.Patch(set,prefix:new HarmonyMethod(typeof(Startup),nameof(SetRolesPrefix)));
            h.Patch(forget,prefix:new HarmonyMethod(typeof(Startup),nameof(ForgetPrefix)));
            foreach(string n in new[]{"Apply","ApplySet","Reapply","Clear","AddAll","TakeAll","ApplyAll"}){
                var m=AccessTools.Method(r,n);if(m==null)continue;Multiplayer.RegisterLocalMethod(m);
                if(n=="Apply"||n=="ApplySet"||n=="Reapply"||n=="Clear")
                    h.Patch(m,prefix:new HarmonyMethod(typeof(Startup),nameof(ApplyRolePrefix)));
            }
        }
        // Edits to one's template library must not autonomously rewrite shared pawns.
        // Explicit Apply/Reapply remains functional through the existing Work Hours relay.
        private static bool ApplyRolePrefix(Pawn pawn) => !Personal || (mutationDepth==0&&LocalActor&&Ready("roles")&&Ready("work")&&pawn!=null&&Multiplayer.CanControl(Multiplayer.LocalPlayer,pawn));
        private static bool RolesOfPrefix(Pawn pawn,ref string[] __result)
        {
            if(!Personal)return true;
            __result=LocalActor&&pawn!=null&&Ready("roles")&&roles.TryGetValue(pawn.GetUniqueLoadID(),out var ids)?(string[])ids.Clone():Array.Empty<string>();
            return false;
        }
        private static bool SetRolesPrefix(Pawn pawn,IEnumerable<string> templateIds)
        {
            if(!Personal)return true;
            if(mutationDepth!=0||!LocalActor||!Ready("roles")||pawn==null||!Multiplayer.CanControl(Multiplayer.LocalPlayer,pawn))return false;
            string key=pawn.GetUniqueLoadID();var old=roles.TryGetValue(key,out var v)?v:Array.Empty<string>();
            var ids=(templateIds??Enumerable.Empty<string>()).Where(x=>!string.IsNullOrEmpty(x)&&x.Length<=192).Distinct(StringComparer.Ordinal).Take(32).ToArray();
            if(ids.SequenceEqual(old))return false;
            undoRoles?.Invoke(null,new object[]{pawn,old});
            if(ids.Length==0)roles.Remove(key);else roles[key]=ids;
            Flush("roles");return false;
        }
        private static bool ForgetPrefix(string templateId)
        {
            if(!Personal)return true;
            if(!LocalActor||!Ready("roles"))return false;
            foreach(var key in roles.Keys.ToList()){
                var ids=roles[key].Where(id=>id!=templateId).ToArray();
                if(ids.Length==0)roles.Remove(key);else roles[key]=ids;
            }
            Flush("roles");return false;
        }
        private static string KindOf(MethodBase original)=>original.DeclaringType.Namespace.EndsWith(".Architect",StringComparison.Ordinal)?"favorites":original.DeclaringType.Namespace.EndsWith(".Schedule",StringComparison.Ordinal)?"schedule":"work";
        private static bool MutationBegin(MethodBase __originalMethod,out IDisposable __state)
        {
            __state=null;
            string kind=KindOf(__originalMethod);
            if(!Personal)return kind!="favorites"||!Multiplayer.InSession;
            if(!LocalActor||!Ready(kind)||(kind=="favorites"&&!SamePlayer())){Log.WarningOnce("[MPCompat_PlayerPreferences] Wait for personal preferences to load before editing.",219568);return false;}
            __state=Multiplayer.LocalScope();mutationDepth++;return true;
        }
        private static void MutationEnd(MethodBase __originalMethod,IDisposable __state)
        {
            if(__state!=null&&mutationDepth==1)Flush(KindOf(__originalMethod));
        }
        private static Exception MutationFinally(Exception __exception,IDisposable __state)
        {
            if(__state!=null){mutationDepth--;__state.Dispose();}
            return __exception;
        }

        private static bool SamePlayer()=>game!=null&&ReferenceEquals(game,Current.Game)&&
            !string.IsNullOrEmpty(localKey)&&localKey==Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
        private static void SettingsWritten(ModSettings __instance)
        {
            if(!Personal||!LocalActor)return;
            foreach(var b in bindings.Values)
                if(b.Kind!="favorites"&&ReferenceEquals(b.Instance,__instance))Flush(b.Kind);
        }
        private static bool Ready(string kind)=>runtime.TryGetValue(kind,out var state)&&state.Ready;
        private static string KeyFor(int slot)
        {
            string key=Multiplayer.PlayerKey(slot);
            if(string.IsNullOrEmpty(key)||key.Length>512)throw new InvalidOperationException("Unknown player identity.");
            return key;
        }
        private static string[] Fetch(string kind)
        {
            if(!PreferenceCodec.Kind(kind)||Store==null)throw new InvalidOperationException("Unknown preference or store unavailable.");
            return PreferenceCodec.Pack(Store.Read(KeyFor(Multiplayer.CurrentPlayer),kind));
        }
        private static bool Save(string kind,string[] chunks)
        {
            if(Store==null)throw new InvalidOperationException("Preference store unavailable.");
            string payload=PreferenceCodec.Validate(kind,PreferenceCodec.Unpack(chunks));
            Store.Store(KeyFor(Multiplayer.CurrentPlayer),kind,payload);return true;
        }
        private static void Tick()
        {
            if(!Personal){if(runtime.ContainsKey("favorites"))ArchitectWheel.Reset();game=null;localKey=null;runtime.Clear();roles=new();return;}
            if(!LocalActor||Scribe.mode!=LoadSaveMode.Inactive||Current.Game==null||Store==null)return;
            string key=Multiplayer.PlayerKey(Multiplayer.LocalPlayer);
            if(!ReferenceEquals(game,Current.Game)||key!=localKey){
                if(bindings.ContainsKey("favorites"))ArchitectWheel.Reset();
                game=Current.Game;localKey=key;runtime.Clear();roles=new();nextPoll=0;
                if(string.IsNullOrEmpty(key))return;
                foreach(string kind in bindings.Keys)runtime[kind]=new();
                if(bindings.ContainsKey("work"))runtime["roles"]=new();
            }
            long now=Environment.TickCount64;if(now<nextPoll)return;nextPoll=now+1000;
            foreach(var pair in runtime.ToArray()){
                if(!pair.Value.Ready){if(!pair.Value.Loading&&now-pair.Value.LastAttempt>=1500)Load(pair.Key,pair.Value);continue;}
                Flush(pair.Key);
            }
        }
        private static void Load(string kind,Runtime state)
        {
            state.LastAttempt=Environment.TickCount64;state.Loading=true;
            var sentGame=game;string sentKey=localKey;
            void Complete(string payload){
                if(!ReferenceEquals(game,sentGame)||localKey!=sentKey||!runtime.TryGetValue(kind,out var current)||state!=current)return;
                state.Loading=false;
                try{
                    if(kind=="favorites"){
                        if(!Personal||!SamePlayer())return;
                        ArchitectWheel.Restore(payload);
                        state.LastSaved=ArchitectWheel.Capture();
                        state.Ready=true;
                        return;
                    }
                    if(payload!=null){string validated=PreferenceCodec.Validate(kind,payload);Apply(kind,validated);state.LastSaved=Capture(kind);}
                    else if(kind=="roles"){roles=new();}
                    state.Ready=true;Flush(kind);
                }catch(Exception e){Log.Warning("[MPCompat_PlayerPreferences] Restore failed ("+kind+"): "+e.Message);}
            }
            if(Multiplayer.IsHost){Complete(Store.Read(localKey,kind));return;}
            Multiplayer.RequestAction(fetchAction,Version,new object[]{kind},(status,result,reason)=>{
                if(status==ActionStatus.Pending)return;
                if(status==ActionStatus.Completed&&result is string[] chunks){try{Complete(PreferenceCodec.Unpack(chunks));}catch(Exception e){state.Loading=false;Log.Warning("[MPCompat_PlayerPreferences] Fetch decode: "+e.Message);}}
                else{state.Loading=false;Log.Warning("[MPCompat_PlayerPreferences] Fetch refused ("+kind+"): "+reason);}
            });
        }
        private static void Flush(string kind)
        {
            if(!Personal||!LocalActor||!runtime.TryGetValue(kind,out var state)||!state.Ready||state.Saving||Store==null)return;
            try{
                string payload=PreferenceCodec.Validate(kind,Capture(kind));if(payload==state.LastSaved)return;
                if(kind=="favorites"&&!SamePlayer())return;
                if(Multiplayer.IsHost){Store.Store(localKey,kind,payload);state.LastSaved=payload;return;}
                state.Saving=true;var sentGame=game;string sentKey=localKey;
                Multiplayer.RequestAction(saveAction,Version,new object[]{kind,PreferenceCodec.Pack(payload)},(status,_,reason)=>{
                    if(status==ActionStatus.Pending)return;
                    if(!ReferenceEquals(game,sentGame)||localKey!=sentKey||!runtime.TryGetValue(kind,out var current)||current!=state)return;
                    state.Saving=false;if(status==ActionStatus.Completed)state.LastSaved=payload;else Log.Warning("[MPCompat_PlayerPreferences] Save refused ("+kind+"): "+reason);
                });
            }catch(Exception e){state.Saving=false;Log.WarningOnce("[MPCompat_PlayerPreferences] Save failed ("+kind+"): "+e.Message,443320+kind.GetHashCode());}
        }
        private static object ReadField(object t,string name)=>AccessTools.Field(t.GetType(),name).GetValue(t);
        private static void PutField(object t,string name,object value)=>AccessTools.Field(t.GetType(),name).SetValue(t,value);
        private static string Capture(string kind)
        {
            if(kind=="favorites")return ArchitectWheel.Capture();
            if(kind=="roles")return JsonSerializer.Serialize(roles.OrderBy(x=>x.Key,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Value));
            var b=bindings[kind];var obj=b.Instance??throw new InvalidOperationException("Mod settings not ready.");
            var list=(IList)b.List.GetValue(obj);
            var d=new TemplateListData{Next=(int)b.Next.GetValue(obj)};
            foreach(object t in list){
                if(t==null)continue;
                var x=new TemplateData{Id=(string)ReadField(t,"id"),Label=(string)ReadField(t,"label"),Icon=(string)ReadField(t,"icon"),Color=(string)ReadField(t,"color"),Description=(string)ReadField(t,"description"),Hidden=(bool)ReadField(t,"hidden"),Order=(int)ReadField(t,"order")};
                if(kind=="schedule")x.Hours=new((List<string>)ReadField(t,"hours"));
                else{x.Work=new((Dictionary<string,int>)ReadField(t,"work"));x.Scale=(int)ReadField(t,"scale");x.AutoAssign=(bool)ReadField(t,"autoAssign");}
                d.Templates.Add(x);
            }
            return JsonSerializer.Serialize(d);
        }
        private static void Apply(string kind,string payload)
        {
            if(kind=="roles"){roles=JsonSerializer.Deserialize<Dictionary<string,string[]>>(payload);workDirty?.Invoke(null,null);return;}
            var b=bindings[kind];var obj=b.Instance??throw new InvalidOperationException("Mod settings not ready.");
            var list=(IList)Activator.CreateInstance(b.List.FieldType);
            var d=JsonSerializer.Deserialize<TemplateListData>(payload);
            foreach(var x in d.Templates){
                object t=Activator.CreateInstance(b.Template);
                PutField(t,"id",x.Id);PutField(t,"label",x.Label);PutField(t,"icon",x.Icon);PutField(t,"color",x.Color);PutField(t,"description",x.Description);PutField(t,"hidden",x.Hidden);PutField(t,"order",x.Order);
                if(kind=="schedule")PutField(t,"hours",x.Hours);
                else{PutField(t,"work",x.Work);PutField(t,"scale",x.Scale);PutField(t,"autoAssign",x.AutoAssign);}
                list.Add(t);
            }
            b.List.SetValue(obj,list);b.Next.SetValue(obj,d.Next);
            using(Multiplayer.LocalScope()){b.Dirty.Invoke(null,null);if(kind=="work")workDirty?.Invoke(null,null);}
        }
    }
}
