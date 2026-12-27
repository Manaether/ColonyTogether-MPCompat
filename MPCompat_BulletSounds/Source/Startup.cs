using System;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Senilia.BulletSounds;
using Verse;
using Verse.Sound;

namespace MPCompat_BulletSounds
{
    // ColonyTogether captures raw camera/positioned audio and replays it on clients.
    // Bullet Sounds is a local mix: keep raw events, not recursively emitted host mixes.
    [StaticConstructorOnStartup]
    public static class Startup
    {
        internal const string Marker = "mpcompat.bulletsounds.tail.v1";
        internal const string Tech = "mpcompat.bulletsounds.tech";
        internal const string Rapid = "mpcompat.bulletsounds.rapid";
        internal const string Weapon = "mpcompat.bulletsounds.weapon";
        private static Action<SoundDef, SoundInfo> recordSound;
        private static Func<bool> nestedTailPlay;
        [ThreadStatic] private static int depth;
        [ThreadStatic] private static bool parentTail;
        [ThreadStatic] private static bool suppressRecord;

        public struct SoundScope
        {
            internal bool Entered;
            internal int Depth;
            internal bool ParentTail, Suppress;
            internal GunTailContextState Context;
        }

        static Startup()
        {
            if (!Multiplayer.Available) return;
            var generic = AccessTools.TypeByName("ColonyTogether.GenericEffects");
            var recorder = AccessTools.TypeByName("ColonyTogether.GenericSoundRecord");
            if(generic==null || recorder==null)
            {
                Log.Warning("[MPCompat_BulletSounds] ColonyTogether native audio contracts unavailable.");
                return;
            }
            var nested = AccessTools.Field(typeof(SoundStarter_PlayOneShot_VacuumNoTail), "InNestedTailPlay");
            var camera = AccessTools.Method(generic, "CameraSound", new[]{typeof(SoundDef),typeof(Map),typeof(int)});
            var sound = AccessTools.Method(generic, "Sound", new[]{typeof(SoundDef),typeof(SoundInfo)});
            var rawPostfix = AccessTools.Method(recorder, "Postfix", new[]{typeof(SoundDef),typeof(SoundInfo)});
            var play = AccessTools.Method(typeof(SoundStarter), "PlayOneShot", new[]{typeof(SoundDef),typeof(SoundInfo)});
            if (generic == null || recorder == null || nested?.FieldType != typeof(bool) || camera == null || sound == null || rawPostfix == null || play == null)
            {
                Log.Warning("[MPCompat_BulletSounds] Native audio contracts changed; no hooks installed.");
                return;
            }
            recordSound = (Action<SoundDef, SoundInfo>)sound.CreateDelegate(typeof(Action<SoundDef, SoundInfo>));
            nestedTailPlay = () => (bool)nested.GetValue(null);
            var h = new Harmony("mpcompat.bulletsounds");
            var before = new HarmonyMethod(typeof(Startup),nameof(PlayPrefix)) {priority = Priority.First, before = new[]{"senilia.bulletsounds"}};
            try
            {
                h.Patch(play,prefix:before,finalizer:new HarmonyMethod(typeof(Startup),nameof(PlayFinalizer)));
                h.Patch(rawPostfix,prefix:new HarmonyMethod(typeof(Startup),nameof(RecordPrefix)));
                h.Patch(camera,prefix:new HarmonyMethod(typeof(Startup),nameof(CameraPrefix)));
                Multiplayer.RegisterCompatibilityFor(typeof(Startup),"senilia.bulletsounds");
            }
            catch(Exception ex)
            {
                h.UnpatchAll(h.Id);
                Log.Warning("[MPCompat_BulletSounds] Audio hooks not installed: "+ex.Message);
            }
        }

        internal static bool IsTail(SoundDef def) => def != null && (BulletSoundsMod.IsGunTailDef(def) || BulletSoundsMod.IsAnyGunTailDef(def));
        internal static bool IsNestedMix(int precedingDepth, bool nestedFlag, bool precedingTail, bool currentTail)
            => precedingDepth > 0 && (nestedFlag || (precedingTail && currentTail));

        // Restrict changed routing to non-player-specific camera tails with the actual
        // source map/cell supplied by Bullet Sounds itself. Never reroute UI alerts.
        internal static bool CanRoute(SoundDef def, Map map, int player, IntVec3 pos, Map sourceMap)
            => player < 0 && map != null && ReferenceEquals(map,sourceMap) && pos.IsValid && pos.InBounds(map) && IsTail(def);

        internal static SoundInfo Packet(IntVec3 pos, Map map, bool tech, bool rapid, ushort weapon)
        {
            var info = SoundInfo.InMap(new TargetInfo(pos,map));
            info.SetParameter(Marker, 1f);
            info.SetParameter(Tech, tech ? 1f : 0f);
            info.SetParameter(Rapid, rapid ? 1f : 0f);
            info.SetParameter(Weapon, weapon);
            return info;
        }

        internal static bool TryPacket(SoundInfo info, out bool tech, out bool rapid, out ushort weapon)
        {
            bool marked=false;
            tech=rapid=false; weapon=0;
            foreach(var pair in info.DefinedParameters)
            {
                switch(pair.Key)
                {
                    case Marker: marked=pair.Value==1f; break;
                    case Tech: tech=pair.Value==1f; break;
                    case Rapid: rapid=pair.Value==1f; break;
                    case Weapon:
                        if(float.IsFinite(pair.Value) && pair.Value>=0 && pair.Value<=ushort.MaxValue && pair.Value==(int)pair.Value)
                            weapon=(ushort)pair.Value;
                        break;
                }
            }
            return marked && !info.IsOnCamera && info.Maker.IsValid && info.Maker.Map!=null;
        }

        internal static SoundInfo LocalCameraInfo(SoundInfo packet)
        {
            var local=SoundInfo.OnCamera(packet.Maintenance);
            local.volumeFactor=packet.volumeFactor;
            local.pitchFactor=packet.pitchFactor;
            foreach(var pair in packet.DefinedParameters)
                if(pair.Key!=Marker && pair.Key!=Tech && pair.Key!=Rapid && pair.Key!=Weapon)
                    local.SetParameter(pair.Key,pair.Value);
            return local;
        }

        internal static GunTailContextState SaveContext() => new GunTailContextState
        {
            ShooterPos=GunTailContext.ShooterPos, ShooterMap=GunTailContext.ShooterMap,
            IsHighTechWeapon=GunTailContext.IsHighTechWeapon, WeaponDefName=GunTailContext.WeaponDefName,
            RapidFire=GunTailContext.RapidFire
        };
        internal static void RestoreContext(GunTailContextState state)
        {
            if(state==null)return;
            GunTailContext.ShooterPos=state.ShooterPos;
            GunTailContext.ShooterMap=state.ShooterMap;
            GunTailContext.IsHighTechWeapon=state.IsHighTechWeapon;
            GunTailContext.WeaponDefName=state.WeaponDefName;
            GunTailContext.RapidFire=state.RapidFire;
        }

        private static bool CameraPrefix(SoundDef __0, Map __1, int __2)
        {
            if(!Multiplayer.InSession || !Multiplayer.IsHost ||
                !CanRoute(__0,__1,__2,GunTailContext.ShooterPos,GunTailContext.ShooterMap))return true;
            ushort weapon=0;
            if(!string.IsNullOrEmpty(GunTailContext.WeaponDefName))
                weapon=DefDatabase<ThingDef>.GetNamedSilentFail(GunTailContext.WeaponDefName)?.shortHash ?? 0;
            // Keep the native map/event queue and clock semantics. Only the packet's
            // source/metadata is changed. The host still performs its own original sound.
            try
            {
                recordSound(__0,Packet(GunTailContext.ShooterPos,__1,GunTailContext.IsHighTechWeapon,GunTailContext.RapidFire,weapon));
                return false;
            }
            catch(Exception ex)
            {
                Log.WarningOnce("[MPCompat_BulletSounds] Native positional audio routing failed; retaining camera event: "+ex.Message, 177133130);
                return true;
            }
        }

        private static bool PlayPrefix(SoundDef __0, ref SoundInfo __1, out SoundScope __state)
        {
            __state=default;
            if(!Multiplayer.InSession)return true;
            bool tail=IsTail(__0);
            __state.Entered=true;
            __state.Depth=depth;
            __state.ParentTail=parentTail;
            __state.Suppress=suppressRecord;
            suppressRecord=Multiplayer.IsHost && IsNestedMix(depth,nestedTailPlay(),parentTail,tail);
            depth++;
            parentTail=tail;
            if(Multiplayer.IsHost || !tail || !TryPacket(__1,out var tech,out var rapid,out var weapon))return true;
            var maker=__1.Maker;
            if(maker.Map!=Find.CurrentMap || !maker.Cell.InBounds(maker.Map))return false;
            __state.Context=SaveContext();
            GunTailContext.ShooterPos=maker.Cell;
            GunTailContext.ShooterMap=maker.Map;
            GunTailContext.IsHighTechWeapon=tech;
            GunTailContext.RapidFire=rapid;
            GunTailContext.WeaponDefName=weapon==0?null:DefDatabase<ThingDef>.GetByShortHash(weapon)?.defName;
            __1=LocalCameraInfo(__1);
            return true;
        }

        private static Exception PlayFinalizer(Exception __exception, SoundScope __state)
        {
            if(__state.Entered)
            {
                depth=__state.Depth;
                parentTail=__state.ParentTail;
                suppressRecord=__state.Suppress;
                RestoreContext(__state.Context);
            }
            return __exception;
        }

        private static bool RecordPrefix() => !suppressRecord;
    }
}
