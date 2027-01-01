using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using Verse.AI;
using Verse.AI.Group;

internal static class ForceCommandChecks
{
    private const int Guest = 3, OtherGuest = 9, Colony = 4, OtherColony = 8;
    private static Session session;

    private sealed class FloorStack : Thing
    {
        public override bool CanStackWith(Thing other) => other.def == def;
    }

    private sealed class Session
    {
        internal readonly Map Origin = Empty<Map>();
        internal readonly Map Cabin = Empty<Map>();
        internal readonly Faction Faction = new() { def = new FactionDef { isPlayer = true }, loadID = 14 };
        internal readonly WindowStack Windows = Empty<WindowStack>();
        internal readonly Dictionary<Thing, int> Owners;
        internal readonly object Registry;
        internal Dialog_MessageBox Dialog;
        internal bool OnHost;
        internal int Sender = Guest;
        internal float Capacity = 30;
        internal List<object[]> Requests = new();
        internal Action<int, object, string> Completion;

        internal Session()
        {
            Registry = Activator.CreateInstance(Bridge.Ct("SettlementData"));
            Owners = (Dictionary<Thing, int>)AccessTools.Field(Registry.GetType(), "Owners").GetValue(Registry);
            var sites = (IList)AccessTools.Field(Registry.GetType(), "Sites").GetValue(Registry);
            AddSite(Colony, Faction.loadID, 42);
            AddSite(OtherColony, 18, 88);
            var members = (IDictionary)AccessTools.Field(Registry.GetType(), "Members").GetValue(Registry);
            members.Add(Guest, Colony);
            members.Add(OtherGuest, OtherColony);

            void AddSite(int id, int factionId, int mapId)
            {
                var site = Activator.CreateInstance(Bridge.Ct("SettlementRecord"));
                Set(site, "Id", id);
                Set(site, "FactionId", factionId);
                Set(site, "MapId", mapId);
                Set(site, "Founded", true);
                sites.Add(site);
            }
        }
    }

    // Stub the API transport below the facade so request encoding and the real host
    // handler remain in the test. The main thread manually delivers captured packets.
    private static bool Transport(string __0, object[] __1, ref object __result)
    {
        switch (__0)
        {
            case "InSession": __result = true; break;
            case "IsHost": __result = session.OnHost; break;
            case "CurrentPlayer": __result = session.Sender; break;
            case "Players":
                __result = new[] { "3\tGuest\t0\t0\t0\t1\t4", "9\tOther guest\t0\t0\t0\t1\t8" };
                break;
            case "ControlRefusal": __result = ""; break;
            case "ThingColony": __result = session.Owners.GetValueOrDefault((Thing)__1[0], -1); break;
            case "ColonyScope": break;
            case "RequestAction":
                session.Requests.Add(__1);
                session.Completion = (Action<int, object, string>)__1[3];
                break;
            default: return true;
        }
        return false;
    }

    private static bool RuntimeRole(ref string __result) { __result = session.OnHost ? "host" : "client"; return false; }
    private static bool PlayerFaction(ref Faction __result) { __result = session.Faction; return false; }
    private static bool Windows(ref WindowStack __result) { __result = session.Windows; return false; }
    private static bool Show(Window __0) { session.Dialog = (Dialog_MessageBox)__0; return false; }
    private static bool DeviceCapacity(ref float __result) { __result = session.Capacity; return false; }
    private static bool UnitMass(Thing __0, ref float __result)
    {
        if (__0 is not FloorStack) return true;
        __result = 2;
        return false;
    }
    private static bool Quiet() => false;
    private static bool Interrupt(Pawn_JobTracker __instance, JobCondition __0, bool __1)
    {
        if (__0 != JobCondition.InterruptForced || __1) throw new Exception("force started another pickup");
        __instance.curJob = null;
        return false;
    }

    internal static void Run(Harmony sandbox, Action<bool, string> check)
    {
        foreach (bool reform in new[]{ false, true })
            foreach (int actual in new[]{ 5, 10 })
                Scenario(sandbox, check, actual, reform);
    }

    private static void Scenario(Harmony sandbox, Action<bool,string> check, int actual, bool reform)
    {
        // Use a separate owner so cleanup cannot remove another probe's setup.
        var fixture = new Harmony(sandbox.Id + ".force-command");
        var api = new CaravanBridge.Bindings();
        var planType = api.Start.DeclaringType;
        var s = session = new Session();
        var game = Current.Game;
        var state = Current.ProgramState;
        var thread = AccessTools.Field(typeof(UnityData), "mainThreadId");
        var oldThread = thread.GetValue(null);
        var hostField = AccessTools.Field(Bridge.Ct("Bridge"), "Host");
        var oldHost = hostField.GetValue(null);
        var storedHook = AccessTools.Field(Bridge.Ct("NeutralLoot"), "StoredForTests");
        var oldStored = storedHook.GetValue(null);
        var authority = RuntimeHelpers.GetUninitializedObject(hostField.FieldType);
        var component = AccessTools.Field(authority.GetType(), "component");
        var hostGame = RuntimeHelpers.GetUninitializedObject(component.FieldType);
        Set(hostGame, "Settlements", s.Registry);
        component.SetValue(authority, hostGame);

        try
        {
            Patch(AccessTools.DeclaredMethod(typeof(Multiplayer), "Call"), nameof(Transport));
            Patch(AccessTools.PropertyGetter(Bridge.Ct("Options"), "Role"), nameof(RuntimeRole));
            Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)), nameof(PlayerFaction));
            Patch(AccessTools.PropertyGetter(typeof(Find), nameof(Find.WindowStack)), nameof(Windows));
            Patch(AccessTools.DeclaredMethod(typeof(WindowStack), nameof(WindowStack.Add), new[] { typeof(Window) }), nameof(Show));
            Patch(AccessTools.DeclaredMethod(api.Vehicle, "GetStatValue",
                new[] { Bridge.Vf("Vehicles.VehicleStatDef") }), nameof(DeviceCapacity));
            Patch(AccessTools.DeclaredMethod(typeof(StatExtension), "GetStatValue",
                new[] { typeof(Thing), typeof(StatDef), typeof(bool), typeof(int) }), nameof(UnitMass));
            Patch(AccessTools.DeclaredMethod(typeof(Messages), nameof(Messages.Message),
                new[] { typeof(string), typeof(MessageTypeDef), typeof(bool) }), nameof(Quiet));

            Current.Game = Empty<Game>();
            Set(Current.Game,"components",new List<GameComponent>());
            Current.ProgramState = ProgramState.Playing;
            thread.SetValue(null, Environment.CurrentManagedThreadId);
            Set(Current.Game, "maps", new List<Map> { s.Origin, s.Cabin });
            hostField.SetValue(null, authority);
            s.Origin.uniqueID = 42;
            var parent = Empty<Settlement>();
            Set(parent, "factionInt", s.Faction);
            s.Origin.info = new MapInfo { parent = parent };
            Patch(AccessTools.PropertyGetter(typeof(WorldObject), nameof(WorldObject.Spawned)), nameof(ParentSpawned));
            Patch(AccessTools.PropertyGetter(typeof(MapParent), nameof(MapParent.Map)), nameof(ParentMap));
            s.Origin.mapPawns = new MapPawns(s.Origin);
            s.Origin.components = new();
            s.Origin.lordManager = Empty<LordManager>();
            s.Origin.lordManager.map = s.Origin;
            s.Origin.lordManager.lords = new();
            s.Cabin.uniqueID = 43;
            s.Cabin.info = new MapInfo { isPocketMap = true };
            s.Cabin.mapPawns = new MapPawns(s.Cabin);
            s.Cabin.listerThings = new ListerThings(default);
            s.Cabin.components = new();

            var mule = MakePawn(api.Vehicle, "ForceProbeMule", 71);
            var driver = MakePawn(typeof(Pawn), "ForceProbeDriver", 72);
            Set(mule, "comps", new List<ThingComp>());
            Set(driver, "comps", new List<ThingComp>());
            api.Handlers.SetValue(mule, Activator.CreateInstance(api.Handlers.FieldType));
            var aboard = new List<Pawn>();
            api.Aboard.SetValue(mule, aboard);
            var cabinComp = (ThingComp)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("RVwithPD.CompRVwithPD"));
            cabinComp.parent = mule;
            Set(cabinComp, "interiorSpaceMap", s.Cabin);
            mule.AllComps.Add(cabinComp);
            var cabinLink = (MapComponent)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("RVwithPD.InteriorSpaceMapComponent"));
            Set(cabinLink, "ownerThing", mule);
            s.Cabin.components.Add(cabinLink);
            var layout = new VehicleLayoutDef { defName = "AEVIF_ForceProbeMule" };
            if (DefDatabase<VehicleLayoutDef>.GetNamedSilentFail(layout.defName)==null)
                DefDatabase<VehicleLayoutDef>.Add(layout);
            var plan = (LordJob_FormAndSendCaravan)RuntimeHelpers.GetUninitializedObject(planType);
            var lord = new Lord { loadID = 51, faction = s.Faction, lordManager = s.Origin.lordManager };
            lord.ownedPawns.AddRange(new[] { mule, driver });
            mule.lord = driver.lord = lord;
            s.Origin.lordManager.lords.Add(lord);
            plan.lord = lord;
            Set(lord, "curJob", plan);
            var vehicles = (IList)Activator.CreateInstance(api.JobVehicles.FieldType);
            vehicles.Add(mule);
            api.JobVehicles.SetValue(plan, vehicles);
            api.JobPassengers.SetValue(plan, new List<Pawn> { driver });
            var seats = AccessTools.Field(planType, "seats");
            seats.SetValue(plan, Activator.CreateInstance(seats.FieldType));
            var stack = new FloorStack { def = new ThingDef { defName = "ForceProbeSupplies", label = "supplies",
                category = ThingCategory.Item, stackLimit = 75 }, stackCount = 8, thingIDNumber = 73 };
            Set(stack, "mapIndexOrState", (sbyte)1);
            s.Owners.Add(stack, Colony);
            s.Cabin.listerThings.AllThings.Add(stack);
            var row = new TransferableOneWay();
            row.things.Add(stack);
            row.AdjustTo(8);
            Set(plan, "reform", reform);
            stack.stackCount = actual;
            plan.transferables = new() { row };
            var ready = AccessTools.DeclaredMethod(planType, "ReadyToLeave");
            var force = AccessTools.DeclaredMethod(typeof(CaravanFormingUtility), nameof(CaravanFormingUtility.ForceCaravanDepart));
            var vIfPrefix = AccessTools.DeclaredMethod(Bridge.Vif("VehicleInteriorFramework.InteriorCaravanSelection"), "ForceDepart");
            fixture.Patch(force, prefix: new HarmonyMethod(vIfPrefix));

            var command = CaravanFormingUtility.GetGizmos(mule).OfType<Command_Action>()
                .Single(c => c.defaultLabel == "CommandForceCaravanDepart".Translate().ToString());
            command.action();
            check(s.Dialog?.buttonAAction != null && s.Requests.Count == 0 && !CaravanBridge.ForceApproved(plan),
                "guest Force opens a confirmation without sending or changing the packing plan");
            s.Dialog.buttonBAction?.Invoke();
            check(s.Requests.Count == 0 && !CaravanBridge.ForceApproved(plan), "cancelled guest Force never reaches the host");

            command.action();
            s.Dialog.buttonAAction();
            check(s.Requests.Count == 1 && s.Requests[0][0] is string action && action.Contains("ForceOnHost") &&
                s.Requests[0][1] is 1 && ((object[])s.Requests[0][2]).SequenceEqual(new object[] { 42, 51, 71 }) &&
                !CaravanBridge.ForceApproved(plan), "confirmed guest Force sends just the live map, lord and lead vehicle IDs");
            var ids = ((object[])s.Requests[0][2]).Cast<int>().ToArray();
            s.OnHost = true;
            s.Sender = OtherGuest;
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2]) == -2 && !CaravanBridge.ForceApproved(plan),
                "the host refuses the other colony's identical request");
            s.Sender = Guest;
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2] + 1) < 0 && !CaravanBridge.ForceApproved(plan),
                "the host refuses a stale lead vehicle ID");
            s.Owners[stack] = OtherColony;
            storedHook.SetValue(null, (Func<Thing, bool>)(thing => thing == stack));
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2]) < 0 && !CaravanBridge.ForceApproved(plan),
                "CT's real ownership rule refuses another colony's cabin cargo");
            s.Owners[stack] = Colony;
            storedHook.SetValue(null, oldStored);
            s.Capacity = actual * 2 - 1;
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2]) == -6 && !CaravanBridge.ForceApproved(plan),
                "the host refuses physical cargo one unit over capacity");
            var second = MakePawn(api.Vehicle, "ForceProbeNoCabin", 77);
            Set(second, "comps", new List<ThingComp>());
            api.Aboard.SetValue(second, new List<Pawn>());
            check(!Payload.DepartureFits(second,new[] {stack}), "a second vehicle without a cabin still has a mass limit");
            s.Capacity = 30;
            var hands = new FloorStack {def=stack.def, stackCount=12, thingIDNumber=74};
            s.Owners[hands] = Colony;
            driver.carryTracker = new Pawn_CarryTracker(driver);
            driver.carryTracker.innerContainer.InnerListForReading.Add(hands);
            hands.holdingOwner = driver.carryTracker.innerContainer;
            Set(driver,"mapIndexOrState",(sbyte)1);
            var residents = (IList<Pawn>)s.Cabin.mapPawns.AllPawnsSpawned;
            residents.Add(driver);
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2])==-6 && !CaravanBridge.ForceApproved(plan),
                "goods carried inside a cabin still count against capacity during an unload");
            residents.Remove(driver);
            Set(driver,"mapIndexOrState",(sbyte)0);
            driver.carryTracker.innerContainer.InnerListForReading.Clear();
            hands.holdingOwner = null;
            Patch(AccessTools.Method(typeof(Pawn_JobTracker),"EndCurrentJob"), nameof(Interrupt));
            driver.jobs = Empty<Pawn_JobTracker>();
            driver.jobs.curJob = new Job {def=new JobDef {defName="VIF_CaravanHaul"}, lord=lord, targetC=stack};
            int result = CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2]);
            check(driver.CurJob == null, "approval interrupts a pending item pickup before replying to the guest");
            check(result == 1 && CaravanBridge.ForceApproved(plan) && stack.stackCount == actual && row.CountToTransfer == 8,
                $"authorized force preserves {actual}/8 on reform={reform}");
            s.OnHost = false;
            s.Completion((int)ActionStatus.Completed, result, "");
            s.OnHost = true;
            check(CaravanBridge.ForceOnHost(ids[0], ids[1], ids[2])==1 &&
                stack.stackCount==actual && row.CountToTransfer==8, "repeated force is idempotent while boarding");
            check(ready.Invoke(plan, null) is false, "Force cannot skip boarding the driver");
            aboard.Add(driver);
            check(ready.Invoke(plan, null) is true, "native VIF is ready after the forced driver's boarding");
            s.Sender = OtherGuest;
            check(ready.Invoke(plan, null) is true, "another client's turn does not change the authorized packing colony");
            s.Owners[stack] = OtherColony;
            storedHook.SetValue(null, (Func<Thing, bool>)(thing => thing == stack));
            check(ready.Invoke(plan, null) is false, "cargo transferred to another colony after force approval blocks exit");
            check(CaravanStatus.Describe(plan).Contains(CaravanBridge.ForceFailure(-9)), "status identifies the changed cargo permission");
            storedHook.SetValue(null, oldStored);
            s.Owners[stack] = Colony;
            s.Sender = Guest;
            check(ready.Invoke(plan, null) is true, "the live check recovers when the cargo is allowed again");
            ForceExitChecks.Run(plan, mule, driver, check, reform);
        }
        finally
        {
            fixture.UnpatchAll(fixture.Id);
            hostField.SetValue(null, oldHost);
            storedHook.SetValue(null, oldStored);
            Current.Game = game;
            Current.ProgramState = state;
            thread.SetValue(null, oldThread);
            session = null;
        }

        Pawn MakePawn(Type type, string name, int id)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(type);
            pawn.def = new ThingDef { defName = name, category = ThingCategory.Pawn, race = new RaceProperties { intelligence = Intelligence.Humanlike } };
            Set(pawn.def.race, "fleshType", new FleshTypeDef());
            pawn.thingIDNumber = id;
            pawn.stackCount = 1;
            pawn.inventory = new Pawn_InventoryTracker(pawn);
            pawn.health = new Pawn_HealthTracker(pawn);
            pawn.mindState = new Verse.AI.Pawn_MindState { pawn = pawn, mentalStateHandler = new Verse.AI.MentalStateHandler(pawn) };
            pawn.guest = new Pawn_GuestTracker(pawn);
            Set(pawn, "factionInt", s.Faction);
            Set(pawn, "mapIndexOrState", (sbyte)0);
            s.Owners.Add(pawn, Colony);
            return pawn;
        }

        void Patch(MethodBase method, string prefix) =>
            fixture.Patch(method, prefix: new HarmonyMethod(typeof(ForceCommandChecks), prefix));
    }

    private static bool ParentSpawned(ref bool __result) { __result = true; return false; }
    private static bool ParentMap(ref Map __result) { __result = session.Origin; return false; }
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Set(object target, string field, object value) =>
        AccessTools.Field(target.GetType(), field).SetValue(target, value);
}
