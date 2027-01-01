using System.Runtime.CompilerServices;
using HarmonyLib;
using MPCompat_VehicleInteriorFramework;
using RimWorld;
using Verse;

internal static class AccessChecks
{
    private static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static bool Online(ref bool __result) { __result = true; return false; }

    internal static void Selector(Harmony sandbox, bool lfs, Action<bool,string> check)
    {
        var widgets = CabinWidgets.Create();
        check((widgets is LfsCabinWidgets) == lfs, "cabin editor uses LFS Core only when loaded");
        if (lfs)
        {
            var calls = AccessTools.GetDeclaredMethods(typeof(LfsCabinWidgets))
                .SelectMany(m => PatchProcessor.GetOriginalInstructions(m))
                .Select(i => i.operand).OfType<System.Reflection.MethodInfo>()
                .Where(m => m.DeclaringType?.Assembly.GetName().Name == "UIRethemedCore")
                .Select(m => m.DeclaringType.Name + "." + m.Name).ToHashSet();
            check(new[] { "CoreWidgets.Card", "CoreWidgets.Tick", "CoreWidgets.Portrait", "CoreWidgets.Button",
                "SearchField.Draw", "Theme.BeginScroll", "Theme.EndScroll" }.All(calls.Contains),
                "LFS Core cabin controls resolve against the installed assembly");
        }
        CabinGroup Group(Intelligence intelligence, FleshTypeDef flesh)
        {
            var pawn = Empty<Pawn>();
            pawn.def = Empty<ThingDef>();
            pawn.def.race = new RaceProperties { intelligence = intelligence };
            AccessTools.Field(typeof(RaceProperties), "fleshType").SetValue(pawn.def.race, flesh);
            return CabinRow.Classify(pawn);
        }
        var organic = Empty<FleshTypeDef>();
        organic.isOrganic = true;
        var previous = FleshTypeDefOf.Mechanoid;
        // Avoid initializing the user's active mod list for the synthetic animal.
        var anomaly = AccessTools.PropertyGetter(typeof(RaceProperties), "IsAnomalyEntity");
        sandbox.Patch(anomaly, prefix: new HarmonyMethod(typeof(ProbeSession), nameof(ProbeSession.Off)));
        try
        {
            FleshTypeDefOf.Mechanoid = Empty<FleshTypeDef>();
            check(Group(Intelligence.Humanlike, organic) == CabinGroup.Pawns &&
                Group(Intelligence.Animal, organic) == CabinGroup.Animals &&
                Group(Intelligence.ToolUser, FleshTypeDefOf.Mechanoid) == CabinGroup.Mechs,
                "RimWorld race properties classify pawns, animals and mechs");
        }
        finally
        {
            FleshTypeDefOf.Mechanoid = previous;
            sandbox.Unpatch(anomaly, HarmonyPatchType.Prefix, sandbox.Id);
        }
        var muffalo = new ThingDef { defName = "Muffalo", label = "muffalo" };
        var otherMuffalo = new ThingDef { defName = "ModMuffalo", label = "muffalo" };
        var lifter = new ThingDef { defName = "Lifter", label = "lifter" };
        CabinRow Row(int id, string name, CabinGroup group, ThingDef race)
        {
            var pawn = Empty<Pawn>();
            pawn.def = race;
            return new(id, name, group, pawn);
        }
        var list = new CabinRoster(new CabinRow[] {
            Row(4, "Vaelor", CabinGroup.Pawns, muffalo),
            Row(6, "Blue", CabinGroup.Animals, muffalo),
            Row(8, "White", CabinGroup.Animals, muffalo),
            Row(10, "Pink", CabinGroup.Animals, otherMuffalo),
            Row(9, "Lifter A", CabinGroup.Mechs, lifter),
            Row(11, "Lifter B", CabinGroup.Mechs, lifter),
            new(7, "Violet", CabinGroup.Pawns)
        }, new[] { 9, 6, 12 });
        var animals = new CabinSection(CabinGroup.Animals);
        var species = new CabinSection(CabinGroup.Animals, muffalo);
        var modSpecies = new CabinSection(CabinGroup.Animals, otherMuffalo);
        var mechs = new CabinSection(CabinGroup.Mechs);
        var mechSpecies = new CabinSection(CabinGroup.Mechs, lifter);
        var away = new CabinSection(CabinGroup.Away);
        check(list.Lines.Where(line => line.IsHeader).Select(line => line.Section).ToHashSet().SetEquals(
            new[] { new CabinSection(CabinGroup.Pawns), animals, species, modSpecies, mechs, mechSpecies, away }) &&
            list.Lines.Any(line => !line.IsHeader && line.Row.Id == 4 && line.Section.Race == null),
            "animal and mech races group by definition and pawn rows are directly under Pawns");
        check(list.Tally(species) == (1, 2) && list.Tally(animals) == (1, 3) && list.Tally(mechSpecies) == (1, 2),
            "race and category counts include partial selections");
        check(!list.Shown(species) && !list.Shown(mechSpecies) && list.HiddenSelected == 2,
            "compact view initially shows species headings and direct pawn rows");
        list.Toggle(modSpecies);
        check(list.Visible.All(r => r.Id != 6) && list.Shown(modSpecies),
            "identically labeled species expand independently");
        list.Search("  BlUE  ");
        check(list.Visible.Single().Id == 6, "search reveals matching individuals in closed groups");
        list.Toggle(species);
        list.SetVisible(false);
        check(list.Snapshot().SequenceEqual(new[] { 6, 9, 12 }), "visible-only changes preserve collapsed assignments");
        list.Toggle(species);
        check(list.Visible.Single().Id == 6, "name filtering exposes only the matching member");
        list.ToggleSelection(species);
        check(list.Snapshot().SequenceEqual(new[] { 6, 8, 9, 12 }) && list.HiddenSelected == 3 &&
            list.Tally(species) == (2, 2), "species toggle fills a partial selection including hidden members");
        list.ToggleSelection(species);
        check(list.Snapshot().SequenceEqual(new[] { 9, 12 }), "fully checked species toggle clears only that race");
        list.Search("muffalo");
        check(list.Visible.Select(r => r.Id).Order().SequenceEqual(new[] { 6, 8, 10 }),
            "race label search finds its members even when named individually");
        list.Toggle(animals);
        list.ToggleSelection(animals);
        check(list.Snapshot().SequenceEqual(new[] { 6, 8, 9, 10, 12 }) && list.HiddenSelected == 5,
            "category toggle changes its entire collapsed group and preserves other categories");
        list.ToggleSelection(away);
        check(list.Snapshot().SequenceEqual(new[] { 6, 8, 9, 10 }) && list.Tally(away) == (0, 1),
            "away assignments remain individually removable within their own category");
        list.Search(" VaEL ");
        list.SetVisible(true);
        check(list.Visible.Single().Id == 4 && list.Snapshot().SequenceEqual(new[] { 4, 6, 8, 9, 10 }),
            "assign visible includes only matching names and submits all hidden assignments");
        list.SetVisible(false);
        check(list.Snapshot().SequenceEqual(new[] { 6, 8, 9, 10 }), "unassign visible preserves filtered assignments");
        list.Search("");
        check(!list.Shown(species) && list.Shown(modSpecies) && list.Shown(animals),
            "clearing search restores the previous expansion state");
        list.Clear();
        check(list.Snapshot().Length == 0 && list.HiddenSelected == 0, "clear list also clears hidden assignments");
    }

    internal static void Run(Harmony sandbox, Action<bool,string> check)
    {
        Type Vif(string type) => Bridge.Vif("VehicleInteriorFramework.ConnectedMaps." + type);
        var landing = AccessTools.DeclaredMethod(Vif("InteriorGraph"), "Landing");
        check(Harmony.GetPatchInfo(landing)?.Owners.Contains(Startup.Id) == true,
            "cabin access checks route discovery and entry before crossing");
        var portal = Bridge.Vif("SimplePortalLib.LoaderToil.EnterSimplePortalUtility");
        foreach (var method in new[] { AccessTools.Method(portal,"CanEnterPortal"), AccessTools.Method(portal,"HasJobOnPortal"),
            AccessTools.Method(Bridge.Vif("SimplePortalLib.LoaderToil.JobDriver_HaulToSimplePortal"),"TryAdd") })
            check(Harmony.GetPatchInfo(method)?.Owners.Contains(Startup.Id) == true,
                "portal checks installed on " + method.Name);

        var cabin = Empty<Map>();
        var access = new CabinAccess(cabin);
        cabin.components = new() { access };
        check(access.Admits(22) && access.Revision == 0 && !CabinEntry.SetCabinAccess(1, 2, 0, new[] { 22 }),
            "open cabin by default and offline changes rejected");
        check(AccessTools.Method(Bridge.Ct("GenericManagers"), "SharedComponent").Invoke(null, new object[] { access }) is true,
            "CT includes cabin access in shared components");
        var local = new HashSet<int> { 11, 33 };
        check(access.Replace(0, new[] { 33, 11 }, local) && access.Admits(11) && !access.Admits(22) &&
            new CabinAccess(Empty<Map>()).Admits(22), "access list scoped to one cabin");
        check(!access.Replace(0, Array.Empty<int>(), local) && !access.Replace(1, new[] { 11, 11 }, local) &&
            !access.Replace(1, new[] { 22 }, local) && !access.Replace(1, null, local) &&
            !access.Replace(1, new int[CabinAccess.Limit + 1], local) && access.Revision == 1 && !access.Admits(22),
            "stale and malformed access list edits cannot open the cabin");
        check(access.Replace(1, new[] { 11 }, new()) && access.Admits(11) && !access.Admits(33),
            "absent assigned pawn can stay assigned or be removed");

        string file = Path.Combine(GenFilePaths.SaveDataFolderPath, "cabin.xml");
        var restored = new CabinAccess(Empty<Map>());
        var verbose = AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose");
        sandbox.Patch(verbose, prefix: new HarmonyMethod(typeof(ProbeSession), nameof(ProbeSession.Off)));
        try
        {
            Scribe.saver.InitSaving(file, "root");
            access.ExposeData();
            Scribe.saver.FinalizeSaving();
            Scribe.loader.InitLoading(file);
            restored.ExposeData();
            Scribe.loader.FinalizeLoading();
            check(restored.Revision == 2 && restored.Admits(11) && !restored.Admits(22),
                "access list survives a RimWorld save and load");
        }
        finally
        {
            if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
            sandbox.Unpatch(verbose, HarmonyPatchType.Prefix, sandbox.Id);
        }

        var mule = (Pawn)RuntimeHelpers.GetUninitializedObject(Bridge.Vf("Vehicles.VehiclePawn"));
        var link = (ThingComp)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("RVwithPD.CompRVwithPD"));
        link.parent = mule;
        AccessTools.Field(link.GetType(), "interiorSpaceMap").SetValue(link, cabin);
        AccessTools.Field(typeof(ThingWithComps), "comps").SetValue(mule, new List<ThingComp> { link });
        var entrance = (ThingComp)RuntimeHelpers.GetUninitializedObject(Bridge.Vif("SimplePortalLib.CompSimplePortal"));
        entrance.parent = mule;
        var edge = Activator.CreateInstance(Vif("Connection"));
        AccessTools.Field(edge.GetType(), "departure").SetValue(edge, mule);
        var worker = Empty<Pawn>();
        worker.thingIDNumber = 11;
        var visitor = Empty<Pawn>();
        visitor.thingIDNumber = 22;
        var owner = Empty<Faction>();
        var faction = AccessTools.Field(typeof(Thing), "factionInt");
        foreach (var p in new[] { worker, visitor, mule }) faction.SetValue(p, owner);
        check(CabinEntry.Allowed(mule, visitor), "offline entry rules are unchanged");
        var active = AccessTools.PropertyGetter(typeof(Bridge), "Active");
        sandbox.Patch(active, prefix: new HarmonyMethod(typeof(AccessChecks), nameof(Online)));
        try
        {
            check(CabinEntry.Allowed(mule, worker) && !CabinEntry.Allowed(mule, visitor) &&
                CabinEntry.Allowed(Empty<Building>(), visitor), "assigned pawn may enter and exits stay open");
            faction.SetValue(worker, Empty<Faction>());
            check(!CabinEntry.Allowed(mule, worker), "assigned pawn changing faction loses access");
            faction.SetValue(worker, owner);
            foreach (bool manual in new[] { true, false })
            {
                var args = new object[] { edge, visitor, IntVec3.Zero, manual };
                check(landing.Invoke(null, args) is false && (IntVec3)args[2] == IntVec3.Invalid,
                    "unassigned entry blocked by VIF Landing for " + (manual ? "manual orders" : "automatic work"));
            }
            var report = (AcceptanceReport)AccessTools.Method(portal, "CanEnterPortal")
                .Invoke(null, new object[] { visitor, entrance });
            check(!report.Accepted && !string.IsNullOrEmpty(report.Reason), "portal rejects unassigned manual orders with reason");
            Type seat = Bridge.Vif("RVwithPD.RemoteBox.RemoteSeat_Building");
            var unload = AccessTools.DeclaredMethod(seat, "UnloadPawn");
            check(Harmony.GetPatchInfo(unload)?.Owners.Contains(Startup.Id) == true &&
                unload.Invoke(RuntimeHelpers.GetUninitializedObject(seat), new object[] { mule, null, visitor, true }) is false,
                "unassigned passenger cannot bypass the list by disembarking directly into the cabin");
            var job = Bridge.Vif("SimplePortalLib.LoaderToil.JobDriver_HaulToSimplePortal");
            check(AccessTools.Method(portal, "HasJobOnPortal").Invoke(null, new object[] { worker, entrance, visitor }) is false &&
                AccessTools.Method(job, "TryAdd").Invoke(RuntimeHelpers.GetUninitializedObject(job),
                    new object[] { entrance, visitor, false }) is false, "direct pawn haul job blocked at selection and delivery");
            worker.carryTracker = new Pawn_CarryTracker(worker);
            worker.carryTracker.innerContainer.InnerListForReading.Add(visitor);
            check(!CabinEntry.Allowed(mule, worker), "carried pawn also requires access");
            check(access.Replace(2, Array.Empty<int>(), new()) && CabinEntry.Allowed(mule, worker) &&
                CabinEntry.Allowed(mule, visitor), "clearing access list reopens the cabin");
        }
        finally { sandbox.Unpatch(active, HarmonyPatchType.Prefix, sandbox.Id); }
    }
}
