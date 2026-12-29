using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

internal static partial class Behavior
{
    private static readonly List<string> registered = new();

    private static bool FakeRegistration(string __1, ref string __result)
    {
        registered.Add(__1);
        __result = "test." + __1;
        return false;
    }

    private static readonly List<(string Id, object[] Args)> requests = new();
    private static Map fakeMap;
    private static bool CurrentMap(ref Map __result)
    {
        __result = fakeMap;
        return false;
    }

    private static bool Send(string __0, object[] __2)
    {
        requests.Add((__0, __2));
        return false;
    }

    public static void Achtung()
    {
        string path = "730936602/1.7/Assemblies/";
        Load(path + "0MultiplayerAPI.dll");
        Load(path + "CrossPromotion.dll");
        Load(path + "ModFeatures.dll");
        var asm = Load(path + "Achtung.dll");
        Type Target(string name) => asm.GetType("AchtungMod." + name, true);
        var support = Target("MultiplayerSupport");
        var native = Mod("Achtung", "NativeOrders");
        var harmony = new Harmony("isolated.achtung.check");
        var register = AccessTools.GetDeclaredMethods(typeof(Multiplayer))
            .Single(m => m.Name == "RegisterAction" && m.GetParameters()[0].ParameterType == typeof(Type));
        harmony.Patch(register, prefix: new HarmonyMethod(typeof(Behavior), nameof(FakeRegistration)));
        try
        {
            // Exercise the real Achtung order methods. Intercept the outgoing request
            // inside this process before it can touch a running session.
            fakeMap = (Map)Dummy(typeof(Map));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Find), "CurrentMap"), prefix: new HarmonyMethod(typeof(Behavior), nameof(CurrentMap)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Thing), "Map"), prefix: new HarmonyMethod(typeof(Behavior), nameof(CurrentMap)));
            var send = AccessTools.GetDeclaredMethods(typeof(Multiplayer))
                .Single(m => m.Name == "RequestAction" && m.GetParameters().Length == 4);
            harmony.Patch(send, prefix: new HarmonyMethod(typeof(Behavior), nameof(Send)));
            AccessTools.Method(native, "Install").Invoke(null, new object[] { harmony });
            Check(registered.SequenceEqual(new[] { "ThoroughAction", "PortalAction" }), "Achtung extra host actions");
            var sync = AccessTools.GetDeclaredMethods(support)
                .Where(m => m.CustomAttributes.Any(a => a.AttributeType.Name == "SyncMethodAttribute"))
                .Select(m => m.Name).ToHashSet();
            Check(sync.SetEquals(new[] { "ApplySettings", "SetDraftStatus", "CancelDrafting", "OrderTo", "StartThoroughWork", "ForceWork", "EnterPortal" }), "Achtung native sync inventory");
            bool Patched(MethodBase m) => Harmony.GetPatchInfo(m)?.Owners.Contains(harmony.Id) == true;
            foreach (var name in new[] { "StartThoroughWork", "EnterPortal" })
                Check(Patched(AccessTools.Method(support, name)), "Achtung relay " + name);

            var branch = AccessTools.Method(native, "MultiplayerBranch");
            var active = AccessTools.PropertyGetter(support, "IsActive");
            foreach (var (type, name, count) in new[] {
                ("ForcedJob","ExposeData",1), ("ForcedWork","AllForcedJobs",1),
                ("ForcedWork","WorldComponentTick",2), ("FloatMenuOptionProvider_CleanRoom","StartWork",1),
                ("FloatMenuOptionProvider_FightFire","StartWork",1) })
            {
                var m = AccessTools.Method(Target(type), name);
                var il = PatchProcessor.GetCurrentInstructions(m);
                Check(Patched(m) && il.Count(i => i.Calls(branch)) == count && il.Count(i => i.Calls(active)) == count,
                      $"Achtung branch {type}.{name}");
            }
            var clicks = Target("FloatMenuOptionProvider_EnterMapPortal_GetSingleOptionFor_Patch")
                .GetNestedTypes(AccessTools.all).SelectMany(t => AccessTools.GetDeclaredMethods(t)).Where(Patched).ToList();
            Check(clicks.Count == 1 && PatchProcessor.GetCurrentInstructions(clicks[0]).Count(i => i.Calls(branch)) == 1, "Achtung portal button");
            Check(!Patched(active) && !Patched(AccessTools.Method(Target("Game_UpdatePlay_Patch"), "MultiplayerTick"))
                  && !Patched(AccessTools.Method(support, "ApplySharedSettings")), "No global Zetrith flag, duplicate tick or shared settings patch");
            var decide = branch.CreateDelegate<Func<bool, bool>>();
            Check(!decide(false) && decide(true), "Preserve native behavior outside ColonyTogether");
            TestStub.Session = true;
            Check(decide(false) && decide(true), "Select multiplayer branches inside ColonyTogether");
            var pawns = new List<Pawn> { (Pawn)Dummy(typeof(Pawn)) };
            var cell = new IntVec3(10, 0, 7);
            foreach (string kind in new[] { "CleanRoom", "FightFire" })
            {
                object mode = Enum.Parse(Target("ThoroughWorkType"), kind);
                AccessTools.Method(support, "StartThoroughWork").Invoke(null, new object[] { pawns, cell, mode });
                Check(requests.Count == 1, kind + " sent once");
                var sent = requests.Single();
                Check(sent.Id == "test.ThoroughAction" && sent.Args[1] == fakeMap && (IntVec3)sent.Args[2] == cell
                    && (int)sent.Args[3] == Convert.ToInt32(mode), "One client request for " + kind);
                requests.Clear();
            }
            var enterPortal = AccessTools.Method(support, "EnterPortal");
            var portal = Dummy(enterPortal.GetParameters()[1].ParameterType);
            enterPortal.Invoke(null, new object[] { pawns, portal });
            Check(requests.Count == 1 && requests[0].Id == "test.PortalAction"
                && requests[0].Args[1] == fakeMap && requests[0].Args[2] == portal, "One client request for portal entry");
            TestStub.Host = true;
            Check((bool)AccessTools.Method(native, "ThoroughPrefix").Invoke(null, new object[] { pawns, cell, 0 })
                && (bool)AccessTools.Method(native, "PortalPrefix").Invoke(null, new object[] { pawns, portal })
                && requests.Count == 1, "Host replay passes through without another send");
            Check(AccessTools.Field(native, "isEnterable").GetValue(null) is MethodInfo, "Native portal availability validator");
            TestStub.Session = false;
            Check(AccessTools.Method(Mod("Achtung", "Startup"), "ForceWorkAction").GetParameters()[1].ParameterType == typeof(Map), "Achtung force includes original map");
            AchtungQueue(harmony, Target);
        }
        finally
        {
            TestStub.Session = false;
            TestStub.Host = false;
            harmony.UnpatchAll(harmony.Id);
        }
    }
}
