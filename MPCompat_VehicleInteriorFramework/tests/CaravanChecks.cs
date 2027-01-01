using MPCompat_VehicleInteriorFramework;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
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
