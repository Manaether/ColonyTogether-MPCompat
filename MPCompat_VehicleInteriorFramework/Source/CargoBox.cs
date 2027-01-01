using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

public sealed partial class CargoBox : AdaptiveStorage.ThingClass
{
    private const string DefName = "AE_VIF_CargoBox";
    private static ThingDef BoxDef => DefDatabase<ThingDef>.GetNamedSilentFail(DefName);
    private static string transferAction;
    private static MethodInfo markDirty;
    private static MethodInfo validInterior;
    private static FieldInfo itemsShared;
    private static CaravanBridge.Bindings caravan;

    internal static void Install(Harmony harmony)
    {
        var cargo = Bridge.Vif("VehicleInteriorFramework.InteriorCargo");
        var vehicle = Bridge.Vf("Vehicles.VehiclePawn");
        var sync = AccessTools.Method(cargo, "Synchronize", new[] { vehicle, typeof(Map) });
        validInterior = AccessTools.Method(cargo, "TryGetMap", new[] { vehicle, typeof(Map).MakeByRefType() });
        markDirty = AccessTools.Method(Bridge.Ct("NativeJournal"), "MarkDirty", new[] { typeof(IEnumerable<Thing>) });
        itemsShared = AccessTools.DeclaredField(Bridge.Ct("SettlementData"), "ItemsShared");
        if (BoxDef?.thingClass != typeof(CargoBox) || sync == null || validInterior == null ||
            markDirty == null || itemsShared?.FieldType != typeof(bool))
            throw new MissingMemberException("Cargo box integration");
        InstallShelf(harmony);
        InstallRendering(harmony);
        InstallCollect();
        caravan = new CaravanBridge.Bindings();
        Bridge.Require(Multiplayer.RegisterLocalMethod(typeof(CargoBox), nameof(OpenTransfers)), "cargo box menu");
        Bridge.Require(Multiplayer.RegisterWindowRule(typeof(CargoMenu), "local"), "cargo box menu window");
        transferAction = Multiplayer.RegisterAction(typeof(CargoBox), nameof(Transfer), 1, ActionPolicy.None);
        Bridge.Require(transferAction, "cargo box transfers");
        harmony.Patch(sync, prefix: new HarmonyMethod(typeof(CargoBox), nameof(AllowLegacySync)));
    }

    // Some VIF save-load callbacks run before CT reports an active session. The fixture itself marks
    // this interior as using the real exterior inventory and protects it during those callbacks too.
    private static bool AllowLegacySync(Pawn __0, Map __1) =>
        __0 == null || __1 == null || Bridge.Interior(__0) != __1 || Bridge.Vehicle(__1) != __0 || !Present(__1);

    internal static bool Present(Map interior) => Boxes(interior).Any();

    internal static IEnumerable<CargoBox> Boxes(Map interior)
    {
        if (interior == null || interior.Disposed || BoxDef is not { } def)
            return Enumerable.Empty<CargoBox>();
        return interior.listerThings.ThingsOfDef(def).OfType<CargoBox>().Where(box => box.Spawned);
    }

    internal static bool CanPlace(Map interior, IntVec3 cell) =>
        BoxDef is { } def && interior != null && !interior.Disposed && cell.InBounds(interior) && !cell.OnEdge(interior) &&
        cell.Standable(interior) && !cell.GetThingList(interior).Any(thing =>
            thing is Building or Pawn || thing.def.category == ThingCategory.Item ||
            thing.def.IsBlueprint || thing.def.IsFrame || GenSpawn.SpawningWipes(def, thing.def));

    internal static void Place(Pawn vehicle, Map interior, IntVec3 cell)
    {
        if (!Bridge.Host || vehicle?.Faction?.def?.isPlayer != true ||
            Bridge.Vehicle(interior) != vehicle || Bridge.Interior(vehicle) != interior ||
            Present(interior) || !CanPlace(interior, cell))
            return;

        var fixture = (CargoBox)ThingMaker.MakeThing(BoxDef);
        fixture.SetFaction(vehicle.Faction);
        GenSpawn.Spawn(fixture, cell, interior);
        MarkDirty(vehicle, fixture);
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (var gizmo in base.GetGizmos())
            yield return gizmo;
        if (!Startup.Ready || !Bridge.Active || LiveVehicle() is not { } vehicle ||
            vehicle.Faction != Faction.OfPlayer) yield break;

        var command = new Command_Action
        {
            defaultLabel = Text("Cargo box", "Coffre de chargement"),
            defaultDesc = Text("Deposit loose stacks from the adjacent floor or withdraw vehicle cargo onto it.",
                "Déposez des piles posées au sol à côté du coffre ou retirez le chargement du véhicule sur une case voisine."),
            icon = def.uiIcon,
            action = OpenTransfers
        };
        if (!vehicle.Spawned)
            command.Disable(Text("The vehicle must be on a map.", "Le véhicule doit se trouver sur une carte."));
        else if (Packing(vehicle))
            command.Disable(Text("Wait for caravan packing to end.", "Attendez la fin de la préparation de la caravane."));
        yield return command;
        yield return CollectCommand(vehicle);
    }

    private Pawn LiveVehicle()
    {
        if (!Spawned || Map.Disposed || Bridge.Vehicle(Map) is not { } vehicle || Bridge.Interior(vehicle) != Map)
            return null;
        return Open(vehicle, Map) ? vehicle : null;
    }

    internal static bool Open(Pawn vehicle, Map map)
    {
        var arguments = new object[] { vehicle, null };
        return validInterior.Invoke(null, arguments) is true && arguments[1] == map;
    }

    private sealed class CargoMenu : FloatMenu
    {
        internal CargoMenu(List<FloatMenuOption> options) : base(options) { }
    }

    private void OpenTransfers()
    {
        if (!Startup.Ready || !Bridge.Active || LiveVehicle() is not { Spawned: true } vehicle ||
            vehicle.Faction != Faction.OfPlayer || Packing(vehicle) ||
            vehicle.inventory?.innerContainer is not { } inventory)
            return;

        float used = Payload.Used(vehicle), capacity = Payload.Capacity(vehicle);
        var options = new List<FloatMenuOption>
        {
            new FloatMenuOption(Text($"Cargo load: {used:0.##} / {capacity:0.##} kg",
                $"Chargement : {used:0.##} / {capacity:0.##} kg"), null)
        };
        bool fits = CanDeposit(used, capacity);
        var staged = NearbyCells().SelectMany(cell => cell.GetThingList(Map)).Where(t => Staged(t) && GetParentStoreSettings().AllowedToAccept(t)).ToArray();
        foreach (var thing in staged)
            options.Add(TransferOption(thing, true, fits));
        if (staged.Length == 0)
            options.Add(new FloatMenuOption(Text("Place a loose stack beside the box to deposit it.",
                "Posez une pile au sol à côté du coffre pour la déposer."), null));
        else if (!fits)
            options.Add(new FloatMenuOption(Text("Reduce the load before depositing cargo.",
                "Réduisez le chargement avant de déposer une pile."), null));

        bool space = NearbyCells().Any(ClearDropCell);
        var available = Position.GetThingList(Map).Where(Staged).Concat(inventory.Where(Eligible)).ToArray();
        foreach (var thing in available)
            options.Add(TransferOption(thing, false, space));
        if (available.Length == 0)
            options.Add(new FloatMenuOption(Text("No cargo stacks to withdraw.", "Aucune pile à retirer."), null));
        else if (!space)
            options.Add(new FloatMenuOption(Text("Clear an adjacent floor tile to withdraw cargo.",
                "Libérez une case à côté du coffre pour retirer une pile."), null));
        Find.WindowStack.Add(new CargoMenu(options));
    }

    private FloatMenuOption TransferOption(Thing stack, bool deposit, bool enabled)
    {
        int map = Map.uniqueID, box = thingIDNumber, item = stack.thingIDNumber, count = stack.stackCount;
        var game = Current.Game;
        Action submit = () =>
        {
            if (Current.Game != game || !Bridge.Active) return;
            Multiplayer.RequestAction(transferAction, 1, new object[] { map, box, item, count, deposit },
                (status, result, reason) =>
                {
                    if (Current.Game != game || status == ActionStatus.Pending) return;
                    if (status != ActionStatus.Completed || result is not true)
                        Messages.Message(Text("Cargo transfer could not be confirmed. Check the stack, cargo load and nearby floor.",
                            "Transfert non confirmé. Vérifiez la pile, le chargement et les cases voisines."),
                            MessageTypeDefOf.RejectInput, historical: false);
                });
        };
        return new FloatMenuOption((deposit ? Text("Deposit ", "Déposer ") : Text("Withdraw ", "Retirer ")) +
            stack.LabelCap, enabled ? submit : null);
    }

    internal static string Text(string en, string fr) =>
        LanguageDatabase.activeLanguage?.folderName?.StartsWith("French", StringComparison.OrdinalIgnoreCase) == true ? fr : en;

    private IEnumerable<IntVec3> NearbyCells() =>
        GenAdj.CardinalDirections.Select(direction => Position + direction)
            .Where(cell => cell.InBounds(Map) && !cell.OnEdge(Map) && cell.Standable(Map));

    private bool ClearDropCell(IntVec3 cell) => !cell.GetThingList(Map).Any(thing =>
        thing is Building or Pawn || thing.def.category == ThingCategory.Item ||
        thing.def.IsBlueprint || thing.def.IsFrame);

    private bool Staged(Thing thing) =>
        Eligible(thing) && thing.Spawned && thing.Map == Map && thing.holdingOwner == Map.spawnedThings && thing.stackCount <= thing.def.stackLimit &&
        (thing.Faction == null || thing.Faction == Faction) && !thing.IsForbidden(Faction) &&
        !Map.reservationManager.IsReserved(thing) && !Map.physicalInteractionReservationManager.IsReserved(thing);

    internal static bool Eligible(Thing thing) =>
        !thing.Destroyed && thing.stackCount > 0 && thing.def.category == ThingCategory.Item &&
        thing is not IThingHolder && thing is not Pawn &&
        (thing is not ThingWithComps item || item.AllComps?.Any(comp => comp is IThingHolder) != true);

    internal static bool Packing(Pawn vehicle) => CaravanFormingUtility.IsFormingCaravan(vehicle) ||
        vehicle.Map.lordManager.lords.Any(lord => lord.LordJob is { } job &&
            caravan.JobVehicles.DeclaringType.IsInstanceOfType(job) &&
            caravan.JobVehicles.GetValue(job) is IList vehicles && vehicles.Contains(vehicle));

    // Floor stacks already count towards the vehicle payload. Moving one into the inventory does
    // not add its weight a second time. Always allow withdrawal when there is a clear floor tile.
    internal static bool CanDeposit(float used, float capacity) =>
        float.IsFinite(used) && float.IsFinite(capacity) && used >= 0f && capacity >= 0f && used <= capacity;

    internal static bool CurrentStackCount(int expected, int actual) => expected > 0 && expected == actual;

    internal static bool AllowedOwner(int owner, int colony, bool shared) => owner <= 0 || owner == colony || shared;

    internal static bool CanMove(int sender, int colony, Thing stack) =>
        AllowedOwner(Multiplayer.ThingColony(stack), colony, itemsShared.GetValue(null) is true) &&
        caravan.Controls(sender, stack);

    internal static bool Transfer(int mapId, int boxId, int itemId, int count, bool deposit)
    {
        if (!Startup.Ready || !Bridge.Host || !UnityData.IsInMainThread ||
            Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive ||
            MapGenerator.mapBeingGenerated != null || LongEventHandler.AnyEventNowOrWaiting || count <= 0)
            return false;

        var map = Find.Maps.SingleOrDefault(candidate => candidate.uniqueID == mapId && candidate.IsPocketMap && !candidate.Disposed);
        var boxes = Boxes(map).Take(2).ToArray();
        int sender = Multiplayer.CurrentPlayer;
        if (boxes.Length != 1 || boxes[0] is not { } box || box.thingIDNumber != boxId ||
            box.LiveVehicle() is not { Spawned: true } vehicle || box.Faction != vehicle.Faction ||
            vehicle.inventory?.innerContainer is not { } inventory ||
            !Bridge.Authorized(sender, vehicle, out int colony) ||
            !Bridge.MapAllowed(vehicle.Map, vehicle.Faction, colony))
            return false;

        using var scope = Multiplayer.ColonyScope(vehicle.Faction);
        if (Faction.OfPlayer != vehicle.Faction || Packing(vehicle)) return false;

        if (deposit)
        {
            var stack = box.NearbyCells().SelectMany(cell => cell.GetThingList(map))
                .SingleOrDefault(thing => thing.thingIDNumber == itemId && box.Staged(thing));
            if (stack == null || !CurrentStackCount(count, stack.stackCount) || !CanMove(sender, colony, stack) ||
                !box.GetParentStoreSettings().AllowedToAccept(stack) ||
                !CanDeposit(Payload.Used(vehicle), Payload.Capacity(vehicle))) return false;
            if (StackGap.Fits(box, stack) < count) return false;
            box.Enable(stack.def);
            return box.SettingsAllow(stack) && MoveStack(stack, box.Position, vehicle, box);
        }

        var stored = box.Position.GetThingList(map).SingleOrDefault(t => t.thingIDNumber == itemId && box.Staged(t));
        if (stored != null)
        {
            if (!CurrentStackCount(count, stored.stackCount) || !CanMove(sender, colony, stored)) return false;
            foreach (var cell in box.NearbyCells().Where(box.ClearDropCell))
                return MoveStack(stored, cell, vehicle, box);
            return false;
        }
        var held = inventory.SingleOrDefault(thing => thing.thingIDNumber == itemId && Eligible(thing) &&
            !thing.Spawned && thing.holdingOwner == inventory &&
            (thing.Faction == null || thing.Faction == vehicle.Faction));
        if (held == null || !CurrentStackCount(count, held.stackCount) || !CanMove(sender, colony, held)) return false;
        foreach (var cell in box.NearbyCells().Where(box.ClearDropCell))
        {
            if (!inventory.TryDrop(held, cell, map, ThingPlaceMode.Direct, out var dropped)) continue;
            MarkDirty(vehicle, box, dropped);
            return true;
        }
        return false;
    }

    private static bool MoveStack(Thing stack, IntVec3 cell, Pawn vehicle, CargoBox box)
    {
        if (stack.Map != box.Map || stack.holdingOwner != box.Map.spawnedThings) return false;
        try { Relocate(stack, cell); return true; }
        finally { MarkDirty(vehicle, box, stack); }
    }

    // Moving a spawned storage building by Position alone leaves both the slot
    // group and the ASF cell cache at the old location. Re-register the same
    // objects, with no stack merge, conversion, or destruction of other items.
    internal static void Relocate(Thing thing, IntVec3 destination)
        => Relocate(thing, destination, thing.Map);

    internal static void Relocate(Thing thing, IntVec3 destination, Map target)
    {
        var map = thing.Map;
        var origin = thing.Position;
        thing.DeSpawn();
        try
        {
            thing.Position = destination;
            thing.SpawnSetup(target, false);
        }
        catch
        {
            if (!thing.Spawned && !thing.Destroyed && thing.holdingOwner == null)
            {
                thing.Position = origin;
                thing.SpawnSetup(map, false);
            }
            throw;
        }
    }

    internal static void MarkDirty(params Thing[] things) => markDirty.Invoke(null, new object[] { things });
}
