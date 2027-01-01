using MPCompat_VehicleInteriorFramework;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;
using System.Collections;
using System.Runtime.CompilerServices;

internal static class CaravanChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var owner = AccessTools.Method(typeof(CaravanUtility), nameof(CaravanUtility.IsOwner), new[] { typeof(Pawn), typeof(RimWorld.Faction) });
        check(PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(CaravanBridge), "CanLead")).Any(i => i.Calls(owner)),
            "use CT's caravan ownership check even for an already boarded driver");
        check(new CaravanBridge.Bindings().Start.DeclaringType?.FullName ==
            "VehicleInteriorFramework.LordJob_PrepareInteriorCaravan", "bind installed host packing and ownership methods");
        CheckColonyActor(check);
        CheckSendRows(check);
        CheckHostRows(check);
        CheckReformPassengers(check);
        CheckDeparture(check);
        check(CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29, 30 }), "accept bounded caravan rows");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29, 12 }), "reject duplicate things across rows");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, 12, 4, 2, 29 }), "reject incomplete caravan rows");
        check(!CaravanBridge.ValidRows(new[] { 0, 1, 12 }), "reject zero requested amount");
        check(!CaravanBridge.ValidRows(new[] { 1, 1, -12 }), "reject invalid thing identities");
        check(!CaravanBridge.ValidRows(new[] { 1, int.MaxValue, 12 }), "reject oversized rows before arithmetic");
        check(!CaravanBridge.ValidRows(Array.Empty<int>()), "reject empty manifest");
        check(CaravanBridge.ValidSeats(new[] { 21, 12, 0, 22, 12, 0 }), "allow two pawn assignments to same role");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12, 0, 21, 12, 1 }), "reject multiple role assignments for the same pawn");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12 }), "reject incomplete seat assignment");
        check(!CaravanBridge.ValidSeats(new[] { 21, 12, -1 }), "reject invalid seat index");
    }
    private static void CheckSendRows(Action<bool, string> check)
    {
        var food = new ThingDef { defName="MealSimple", category=ThingCategory.Item };
        var first = new Thing { def=food, thingIDNumber=51, stackCount=2 };
        var last = new Thing { def=food, thingIDNumber=52, stackCount=5 };
        TransferableOneWay Row(Thing thing, int count)
        {
            var row = new TransferableOneWay();
            row.things.Add(thing);
            row.AdjustTo(count);
            return row;
        }
        var driver = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        driver.thingIDNumber=53;
        driver.def=new ThingDef { category=ThingCategory.Pawn };
        driver.stackCount=1;
        var crew=Row(driver,1);
        var stock=Row(last,5);
        stock.things.InsertRange(0,new Thing[] { first, null });
        var rows=new List<TransferableOneWay> { crew, new(), stock };
        check(CaravanBridge.PrepareSendRows(rows) && rows.SequenceEqual(new[]{crew,stock}) &&
            stock.things.SequenceEqual(new[]{first,last}) && stock.CountToTransfer==5 &&
            crew.things.Single()==driver && crew.CountToTransfer==1,
            "Send ignores missing stacks and empty unused rows while retaining outside driver, order and amounts");
        check(CaravanBridge.PrepareSendRows(rows), "a repeated Send check or warning confirmation is safe");
        stock.things[1]=null;
        check(!CaravanBridge.PrepareSendRows(rows) && stock.CountToTransfer==5 && stock.things.Count==2,
            "insufficient remaining supplies block departure without silently lowering the selection");
        stock.things[1]=last;
        crew.things[0]=null;
        check(!CaravanBridge.PrepareSendRows(rows), "a vanished driver blocks departure");
    }

    // Keep the vanilla TransferAsOne checks, without starting the DLC loader
    // for the final relic and ingredient comparison in Thing.CanStackWith.
    private sealed class Supply : Thing
    {
        public override bool CanStackWith(Thing other) => def == other.def;
    }

    private static void CheckHostRows(Action<bool, string> check)
    {
        var food = new ThingDef { defName = "MealSimple", category = ThingCategory.Item, stackLimit = 10 };
        var meal = new Supply { def = food, thingIDNumber = 23, stackCount = 5 };
        var extra = new Supply { def = food, thingIDNumber = 24, stackCount = 2 };
        var host = new Dictionary<int, Thing> { [23] = meal, [24] = extra };
        int Resolve(int[] wire, out TransferableOneWay row) =>
            CaravanBridge.ResolveRow(wire, 0, host, t => t != extra, out row);
        check(Resolve(new[] { 4, 3, 21, 23, 22 }, out var stock) == 1 &&
            stock.CountToTransfer == 4 && stock.things.SequenceEqual(new[] { meal }),
            "host can pack the full amount after spare stacks disappear or stay in another cabin");
        check(Resolve(new[] { 6, 2, 21, 23 }, out _) < 0 && Resolve(new[] { 1, 1, 21 }, out _) < 0,
            "missing stock cannot shrink the order or substitute an unlisted item");
        check(Resolve(new[] { 6, 2, 23, 24 }, out _) == -2, "forbidden or foreign cargo cannot fill the order");
        check(Resolve(new[] { 5, 2, 24, 23 }, out var allowed) == 1 && allowed.things.Single() == meal,
            "an inaccessible extra stack is excluded when permitted stock alone covers the full amount");
        check(CaravanBridge.ResolveRow(new[] { 6, 3, 23, 21, 24 }, 0, host, _ => true, out stock) == 1 &&
            stock.CountToTransfer == 6 && stock.things.SequenceEqual(new[] { meal, extra }),
            "host combines matching surviving stacks in dialog order");
        extra.def = new ThingDef { defName = "Steel", category = ThingCategory.Item };
        check(CaravanBridge.ResolveRow(new[] { 6, 2, 23, 24 }, 0, host, _ => true, out _) < 0,
            "mismatched cargo cannot fill a row");
        extra.def = food;
        Pawn Crew(int id)
        {
            var pawn = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            pawn.def = new ThingDef { category = ThingCategory.Pawn };
            pawn.thingIDNumber = id;
            pawn.stackCount = 1;
            return pawn;
        }
        var first = Crew(31);
        var second = Crew(32);
        var left = Crew(33);
        host.Add(31, first);
        check(Resolve(new[] { 1, 2, 21, 31 }, out _) < 0 && Resolve(new[] { 1, 2, 31, 23 }, out _) < 0,
            "host still requires exact, individual pawn rows");
        var crew = new TransferableOneWay();
        crew.things.AddRange(new[] { first, second, left });
        crew.AdjustTo(2);
        var cached = new List<Pawn> { first, second, left };
        CaravanBridge.LimitCrew(new() { crew, stock }, cached);
        check(cached.SequenceEqual(new[] { first, second }) && crew.things.Count == 3,
            "VF crew checks use the same selected animals without altering dialog rows");
        var seats = new[] { 31, 41, 0, 33, 41, 1, 32, 41, 2 };
        check(CaravanBridge.BuildSelection(new() { crew, stock }, seats, out var manifest, out var selected, out var defs) &&
            manifest.SequenceEqual(new[] { 1, 1, 31, 1, 1, 32, 6, 2, 23, 24 }) && defs.Count == 3 &&
            selected.SequenceEqual(new[] { 31, 41, 0, 32, 41, 2 }) && seats.Length == 9,
            "grouped pawns travel individually and deselected passengers leave no cached seats in the request");
        check(!CaravanBridge.BuildSelection(new() { crew }, new[] { 31, 41 }, out _, out _, out _),
            "truncated assignments are refused before filtering");
        check(CaravanBridge.Failure(CaravanBridge.UnavailableRow - 2, defs).Contains("MealSimple"),
            "a rejected stack identifies the selected item");
        crew.things[0] = null;
        check(!CaravanBridge.PrepareSendRows(new() { crew }) && crew.things[0] == null,
            "a missing selected animal cannot be replaced by an unticked member of its group");
        crew.things[0] = first;
        host.Add(32, second);
        host.Remove(24);
        stock.AdjustTo(5);
        check(CaravanBridge.BuildSelection(new() { crew, stock }, seats, out manifest, out selected, out defs) &&
            CaravanBridge.ResolveRow(manifest, 0, host, _ => false, out var a) == 1 && a.AnyThing == first &&
            CaravanBridge.ResolveRow(manifest, 3, host, _ => false, out var b) == 1 && b.AnyThing == second &&
            CaravanBridge.ResolveRow(manifest, 6, host, _ => true, out var cargo) == 1 &&
            cargo.CountToTransfer == 5 && cargo.things.Single() == meal,
            "guest manifest survives a spare stack reservation on the host without changing selected crew or amount");
        host.Remove(31);
        check(CaravanBridge.ResolveRow(manifest, 0, host, _ => true, out _) == CaravanBridge.UnavailableRow,
            "a missing host crew member still blocks departure");
    }

    private static void CheckReformPassengers(Action<bool, string> check)
    {
        var passenger = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        passenger.thingIDNumber = 31;
        passenger.inventory = new Pawn_InventoryTracker(passenger);
        var sword = new Supply { def = new ThingDef { defName = "MeleeWeapon_MonoSword", category = ThingCategory.Item },
            thingIDNumber = 301, stackCount = 1 };
        passenger.inventory.innerContainer.InnerListForReading.Add(sword);
        var leftBehind = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        leftBehind.thingIDNumber = 32;
        Pawn[] sendable = { passenger, leftBehind };
        // A selected pawn needs its own row. An ID in a multi-stack cargo row
        // must never grant access to that pawn's inventory.
        int[] manifest = { 1, 1, 301, 1, 1, 31, 1, 2, 302, 32 };
        IEnumerable<Pawn> Eligible(bool reform) => CaravanBridge.ReformPassengers(manifest, reform, sendable);
        var cargo = Eligible(true).Where(pawn => pawn.inventory != null).SelectMany(pawn => pawn.inventory.innerContainer)
            .ToDictionary(item => item.thingIDNumber);
        check(CaravanBridge.ResolveRow(manifest, 0, cargo, _ => true, out var swordRow) == 1 &&
            swordRow.CountToTransfer == 1 && swordRow.things.Single() == sword,
            "reform resolves the auto-selected monosword in the outside passenger's inventory");
        check(Eligible(true).Select(pawn => pawn.thingIDNumber).SequenceEqual(new[] { 31 }),
            "reform ignores an unselected pawn whose ID was supplied as a cargo candidate");
        check(CaravanBridge.ResolveRow(manifest, 0, cargo, _ => false, out _) == -2,
            "personal inventory still has to pass host permission checks");
        check(!Eligible(false).Any(), "ordinary formation keeps the existing inventory search scope");
    }

    private static void CheckDeparture(Action<bool, string> check)
    {
        check(!CaravanBridge.PackingStarted(ActionStatus.Pending, 1, false) &&
            !CaravanBridge.PackingStarted(ActionStatus.Completed, -3, false) &&
            !CaravanBridge.PackingStarted(ActionStatus.Completed, null, false) &&
            !CaravanBridge.PackingStarted(ActionStatus.Completed, 1, true) &&
            CaravanBridge.PackingStarted(ActionStatus.Completed, 1, false),
            "only a confirmed host packing job announces departure");
    }

    // Exercise the real CT ownership rule with a host roster whose slots and
    // settlement IDs differ. No network session or existing save is needed.
    private static void CheckColonyActor(Action<bool,string> check)
    {
        var hostField=AccessTools.Field(Bridge.Ct("Bridge"),"Host");
        var oldHost=hostField.GetValue(null);
        var host=RuntimeHelpers.GetUninitializedObject(hostField.FieldType);
        var component=AccessTools.Field(host.GetType(),"component");
        var game=RuntimeHelpers.GetUninitializedObject(component.FieldType);
        component.SetValue(host,game);
        var data=Activator.CreateInstance(Bridge.Ct("SettlementData"));
        AccessTools.Field(game.GetType(),"Settlements").SetValue(game,data);
        var sites=(IList)AccessTools.Field(data.GetType(),"Sites").GetValue(data);
        var members=(Dictionary<int,int>)AccessTools.Field(data.GetType(),"Members").GetValue(data);
        var owners=(Dictionary<Thing,int>)AccessTools.Field(data.GetType(),"Owners").GetValue(data);
        foreach(int id in new[]{2,4})
        {
            var site=Activator.CreateInstance(Bridge.Ct("SettlementRecord"));
            AccessTools.Field(site.GetType(),"Id").SetValue(site,id);
            AccessTools.Field(site.GetType(),"Founded").SetValue(site,true);
            sites.Add(site);
        }
        members[2]=4;
        members[4]=2;
        members[7]=4;
        var cargo=new Thing { thingIDNumber=300,def=new ThingDef { defName="Steel",category=ThingCategory.Item,
            stuffProps=new StuffProperties() } };
        owners[cargo]=4;
        var api=new CaravanBridge.Bindings();
        try
        {
            hostField.SetValue(null,host);
            check(api.Controls(2,cargo),"player slot 2 may pack supplies owned by its colony 4");
            check(!api.Controls(4,cargo),"slot matching a foreign colony ID cannot take that colony's cargo");
            check(api.Controls(7,cargo),"a second slot in the same colony can haul packing substitutes");
            var mule=(Pawn)RuntimeHelpers.GetUninitializedObject(api.Vehicle);
            mule.thingIDNumber=302;
            mule.def=new ThingDef { defName="VVE_Mule",category=ThingCategory.Pawn,
                race=new RaceProperties { intelligence=Intelligence.ToolUser } };
            mule.inventory=new Pawn_InventoryTracker(mule);
            api.Handlers.SetValue(mule,Activator.CreateInstance(api.Handlers.FieldType));
            owners[mule]=4;
            check(api.Controls(2,mule) && !api.Controls(4,mule),"the Mule uses the owning colony actor before loading");
            var driver=(Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
            driver.thingIDNumber=301;
            driver.def=new ThingDef { defName="Human",category=ThingCategory.Pawn,
                race=new RaceProperties { intelligence=Intelligence.Humanlike } };
            driver.inventory=new Pawn_InventoryTracker(driver);
            owners[driver]=4;
            check(api.Controls(2,driver) && !api.Controls(4,driver),"outside driver follows colony actor, not seat assignment");
            driver.inventory.innerContainer.InnerListForReading.Add(cargo);
            check(api.Controls(2,driver),"same-colony nested cargo follows its carrier");
            owners[cargo]=2;
            check(!api.Controls(2,driver),"foreign nested cargo prevents packing even on a controlled driver");
            owners[cargo]=4;
            check(!api.Controls(9,cargo),"an unassigned sender is refused in an active settlement game");
            sites.Clear();
            check(api.Controls(2,cargo),"inactive settlement mode preserves cooperative control");
        }
        finally { hostField.SetValue(null,oldHost); }
    }
}
