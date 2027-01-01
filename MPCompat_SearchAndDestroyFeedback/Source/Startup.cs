using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_SearchAndDestroyFeedback
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        const string HarmonyId = "mpcompat.searchanddestroy.feedback";
        private sealed class Binding
        {
            internal FieldInfo PawnData, Drafter;
            internal MethodInfo Active, Toggle;
        }
        private static readonly Dictionary<Type,Binding> Bindings = new();
        private static readonly EchoLedger Ledger = new();
        private static Type storageType, dataType;
        private static FieldInfo storeField, enabledField;
        private static MethodInfo getData, nativeShown;
        private static WorldComponent pendingPublication;
        private static bool warned, echoWarned, readWarned;
        private sealed class SentState
        {
            internal int PawnId;
            internal bool Desired;
            internal string Id;
        }
        static Startup()
        {
            if (!Multiplayer.Available) return;
            storageType=AccessTools.TypeByName("SearchAndDestroy.Storage.ExtendedDataStorage");
            dataType=AccessTools.TypeByName("SearchAndDestroy.Storage.ExtendedPawnData");
            var factory=AccessTools.TypeByName("SearchAndDestroy.Harmony.Pawn_DraftController_GetGizmos");
            if (storageType==null || dataType==null || factory==null) return;
            storeField=AccessTools.Field(storageType,"_store");
            enabledField=AccessTools.Field(dataType,"SD_enabled");
            getData=AccessTools.Method(storageType,"GetExtendedDataFor",new[]{typeof(Pawn)});
            if (!typeof(WorldComponent).IsAssignableFrom(storageType) ||
                storeField?.FieldType!=typeof(Dictionary<,>).MakeGenericType(typeof(int),dataType) ||
                enabledField?.FieldType!=typeof(bool) || getData?.ReturnType!=dataType)
            {
                Log.Warning("[MPCompat_SearchAndDestroyFeedback] Native storage structure changed; no hooks installed.");
                return;
            }

            var harmony=new Harmony(HarmonyId);
            try
            {
                foreach(string kind in new[]{"Melee","Ranged"})
                {
                    var binding=Resolve(factory,kind,dataType,enabledField);
                    if(binding==null) throw new InvalidOperationException("Native "+kind+" toggle closure changed.");
                    Bindings.Add(binding.Active.DeclaringType,binding);
                }
                var update=AccessTools.Method(typeof(Game),"UpdatePlay",Type.EmptyTypes);
                if (update==null) throw new InvalidOperationException("Game update hook unavailable.");
                foreach (var binding in Bindings.Values)
                {
                    harmony.Patch(binding.Active,prefix:new HarmonyMethod(typeof(Startup),nameof(ActivePrefix)));
                    harmony.Patch(binding.Toggle,prefix:new HarmonyMethod(typeof(Startup),nameof(TogglePrefix)),
                        postfix:new HarmonyMethod(typeof(Startup),nameof(TogglePostfix)));
                }
                harmony.Patch(update,postfix:new HarmonyMethod(typeof(Startup),nameof(UpdatePostfix)));
                // This optional overlay only uses native send/ack events; no additional RPC.
                var echoHarmony=new Harmony(HarmonyId+".echo");
                try{InstallEcho(echoHarmony);}
                catch(Exception ex)
                {
                    echoHarmony.UnpatchAll(echoHarmony.Id);
                    Log.Warning("[MPCompat_SearchAndDestroyFeedback] Optional pawn echo unavailable; native echo retained: "+ex.Message);
                }
                Log.Message("[MPCompat_SearchAndDestroyFeedback] Live per-pawn toggle and host publication hooks installed.");
            }
            catch(Exception ex)
            {
                harmony.UnpatchAll(HarmonyId);
                Bindings.Clear();
                Log.Warning("[MPCompat_SearchAndDestroyFeedback] Hooks were not installed: "+ex.Message);
            }
        }

        private static Binding Resolve(Type factory,string kind,Type expectedData,FieldInfo expectedEnabled)
        {
            string getter="<CreateGizmo_SearchAndDestroy_"+kind+">b__0", setter="<CreateGizmo_SearchAndDestroy_"+kind+">b__1";
            foreach(Type nested in factory.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))
            {
                var active=AccessTools.DeclaredMethod(nested,getter,Type.EmptyTypes);
                var toggle=AccessTools.DeclaredMethod(nested,setter,Type.EmptyTypes);
                var p=AccessTools.Field(nested,"pawnData");
                var d=AccessTools.Field(nested,"__instance");
                if(active?.ReturnType!=typeof(bool) || active.IsStatic || toggle?.ReturnType!=typeof(void) ||
                    toggle.IsStatic || p?.FieldType!=expectedData || d?.FieldType!=typeof(Pawn_DraftController)) continue;
                if(!PatchProcessor.GetOriginalInstructions(active).Any(i=>i.opcode==OpCodes.Ldfld && Equals(i.operand,expectedEnabled)) ||
                    !PatchProcessor.GetOriginalInstructions(toggle).Any(i=>i.opcode==OpCodes.Stfld && Equals(i.operand,expectedEnabled))) continue;
                return new Binding{PawnData=p,Drafter=d,Active=active,Toggle=toggle};
            }
            return null;
        }

        private static Pawn Owner(object closure)
        {
            if(closure==null || !Bindings.TryGetValue(closure.GetType(),out var binding))return null;
            return (binding.Drafter.GetValue(closure) as Pawn_DraftController)?.pawn;
        }

        private static WorldComponent CurrentStorage()
            => Find.World?.GetComponent(storageType);

        // Querying an off-state must not insert a record or mutate the simulation.
        private static bool TryRead(WorldComponent storage,int pawnId,out bool state)
        {
            state=false;
            if(storage==null || storeField.GetValue(storage) is not IDictionary store) return false;
            if(!store.Contains(pawnId)) return true;
            object data=store[pawnId];
            if(data==null || !dataType.IsInstanceOfType(data)) return false;
            state=(bool)enabledField.GetValue(data);
            return true;
        }

        private static bool ActivePrefix(object __instance,ref bool __result)
        {
            if(!Multiplayer.InSession || Scribe.mode!=LoadSaveMode.Inactive) return true;
            try
            {
                var pawn=Owner(__instance);
                if(pawn==null || !TryRead(CurrentStorage(),pawn.thingIDNumber,out var actual))return true;
                __result=actual;
                return false;
            }
            catch(Exception ex)
            {
                if(!readWarned){readWarned=true;Log.Warning("[MPCompat_SearchAndDestroyFeedback] Native read retained: "+ex.Message);}
                return true;
            }
        }

        // Do not change any native command transport or authorization. The host command
        // still flips SD_enabled and terminates the current job in Search and Destroy.
        // Refresh its captured record immediately before the original action, because
        // a retained native command may refer to a superseded deep-Scribe record.
        private static void TogglePrefix(object __instance,out WorldComponent __state)
        {
            __state=null;
            if(!Multiplayer.InSession || !Multiplayer.IsHost || Scribe.mode!=LoadSaveMode.Inactive) return;
            try
            {
                var pawn=Owner(__instance);
                var storage=CurrentStorage();
                if(pawn==null || storage==null || !Bindings.TryGetValue(__instance.GetType(),out var binding))return;
                object data=getData.Invoke(storage,new object[]{pawn});
                if(data==null || !dataType.IsInstanceOfType(data)) return;
                binding.PawnData.SetValue(__instance,data);
                __state=storage;
            }
            catch(Exception ex)
            {
                if(!readWarned){readWarned=true;Log.Warning("[MPCompat_SearchAndDestroyFeedback] Native command retained: "+ex.Message);}
            }
        }

        private static void TogglePostfix(WorldComponent __state)
        {
            // Coalesce all toggles that run in the same frame/group, then send through
            // CT's public world-component replication on the next host update.
            if(__state!=null && Multiplayer.InSession && Multiplayer.IsHost)
                pendingPublication=__state;
        }

        private static bool ClientScope()
        {
            bool client=Multiplayer.InSession&&!Multiplayer.IsHost&&Current.Game!=null&&Scribe.mode==LoadSaveMode.Inactive;
            int slot = client ? Multiplayer.LocalPlayer : -1;
            var peer = slot >= 0 ? Multiplayer.Player(slot) : null;
            // A local slot survives a colony or role change. Pending UI must not.
            bool active = peer is { Connected: true, IsSpectator: false };
            Ledger.Scope(Current.Game, slot, active, Environment.TickCount64, peer?.Colony ?? -1);
            return active;
        }

        private static void UpdatePostfix()
        {
            if(Ledger.Count!=0)ClientScope();
            var storage=pendingPublication;
            pendingPublication=null;
            if(storage==null || !Multiplayer.InSession || !Multiplayer.IsHost ||
                Scribe.mode!=LoadSaveMode.Inactive || !ReferenceEquals(storage,CurrentStorage()))return;
            try
            {
                if(!Multiplayer.SendNow(storage) && !warned)
                {
                    warned=true;
                    Log.Warning("[MPCompat_SearchAndDestroyFeedback] Immediate publication not available; normal replication retained.");
                }
            }
            catch(Exception ex)
            {
                if(!warned){warned=true;Log.Warning("[MPCompat_SearchAndDestroyFeedback] Normal replication retained: "+ex.Message);}
            }
        }

        private static void InstallEcho(Harmony h)
        {
            var echo=AccessTools.TypeByName("ColonyTogether.OrderEcho");
            if(echo==null)return;
            nativeShown=AccessTools.Method(echo,"Shown",new[]{typeof(Command_Toggle)});
            var toggled=AccessTools.Method(echo,"Toggled",new[]{typeof(string),typeof(Command)});
            var answered=AccessTools.Method(echo,"Answered",new[]{typeof(string),typeof(bool),typeof(long)});
            var reset=AccessTools.Method(echo,"Reset",Type.EmptyTypes);
            if(nativeShown?.ReturnType!=typeof(bool?) || toggled?.ReturnType!=typeof(void) ||
                answered?.ReturnType!=typeof(void) || reset?.ReturnType!=typeof(void))
            {
                Log.Warning("[MPCompat_SearchAndDestroyFeedback] Native echo contract changed; retaining ordinary native echo.");
                return;
            }
            h.Patch(toggled,prefix:new HarmonyMethod(typeof(Startup),nameof(EchoSentPrefix)),
                postfix:new HarmonyMethod(typeof(Startup),nameof(EchoSentPostfix)));
            h.Patch(nativeShown,postfix:new HarmonyMethod(typeof(Startup),nameof(EchoShownPostfix)));
            h.Patch(answered,postfix:new HarmonyMethod(typeof(Startup),nameof(EchoAnsweredPostfix)));
            h.Patch(reset,postfix:new HarmonyMethod(typeof(Startup),nameof(EchoResetPostfix)));
        }

        private static Pawn SingleSelectedOwner(Command command)
        {
            if(command is not Command_Toggle toggle || toggle.toggleAction?.Target is not object closure ||
                !Bindings.TryGetValue(closure.GetType(),out var binding) || !Equals(toggle.toggleAction.Method,binding.Toggle))
                return null;
            var pawn=Owner(closure);
            if(pawn==null || !pawn.Spawned || Find.Selector==null) return null;
            // Group clicks retain all original CT grouping semantics. Supplement only a
            // demonstrably single-pawn command; never predict any other pawn's state.
            var selected=Find.Selector.SelectedObjects;
            return selected.Count==1 && ReferenceEquals(selected[0],pawn) ? pawn : null;
        }

        private static void EchoSentPrefix(string __0,Command __1,out SentState __state)
        {
            __state=null;
            if(string.IsNullOrEmpty(__0) || !ClientScope())return;
            try
            {
                var pawn=SingleSelectedOwner(__1);
                if(pawn==null || !Multiplayer.CanControl(Multiplayer.LocalPlayer,pawn) ||
                    !TryRead(CurrentStorage(),pawn.thingIDNumber,out bool actual))return;
                // CT will compute the same inverse of Shown/actual. Capture before it updates
                // its selection-keyed echo; our stable pawn-keyed state survives gizmo recreation.
                var shown=(bool?)nativeShown.Invoke(null,new object[]{(Command_Toggle)__1});
                __state=new SentState{PawnId=pawn.thingIDNumber,Id=__0,Desired=!(shown??actual)};
            }
            catch(Exception ex){WarnEcho(ex);}
        }

        private static void EchoSentPostfix(SentState __state)
        {
            if(__state!=null)
                Ledger.Sent(__state.PawnId,__state.Id,__state.Desired,Environment.TickCount64);
        }

        private static void EchoShownPostfix(Command_Toggle __0,ref bool? __result)
        {
            if(Ledger.Count==0 || !ClientScope())return;
            try
            {
                var pawn=SingleSelectedOwner(__0);
                if(pawn==null || !Multiplayer.CanControl(Multiplayer.LocalPlayer,pawn) ||
                    !TryRead(CurrentStorage(),pawn.thingIDNumber,out bool actual))return;
                var shown=Ledger.Shown(pawn.thingIDNumber,actual);
                if(shown.HasValue)__result=shown;
            }
            catch(Exception ex){WarnEcho(ex);}
        }

        private static void WarnEcho(Exception ex)
        {
            if(!echoWarned){echoWarned=true;Log.Warning("[MPCompat_SearchAndDestroyFeedback] Native echo retained: "+ex.Message);}
        }

        private static void EchoAnsweredPostfix(string __0,bool __1,long __2)
            => Ledger.Answer(__0,__1,__2);
        private static void EchoResetPostfix()
            => Ledger.Reset();
    }
}
