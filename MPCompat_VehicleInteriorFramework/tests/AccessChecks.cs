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
            check(new[] { "CoreWidgets.Toggle", "CoreWidgets.Tick", "CoreWidgets.Portrait", "CoreWidgets.Button",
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
        var list = new CabinRoster(new CabinRow[] {
            new(4, "Vaelor", CabinGroup.Pawns), new(6, "Muffalo", CabinGroup.Animals),
            new(9, "Lifter", CabinGroup.Mechs), new(7, "Violet", CabinGroup.Pawns)
        }, new[] { 9, 6, 12 });
        check(list.Visible.Count == 5 && list.Count(CabinGroup.Away) == 1, "all groups including absent assignments visible initially");
        list.Toggle(CabinGroup.Animals);
        list.Toggle(CabinGroup.Mechs);
        list.Toggle(CabinGroup.Away);
        check(list.Visible.Select(r => r.Id).SequenceEqual(new[]{4,7}) && list.HiddenSelected == 3,
            "independent filters hide animals, mechs and away entries without revoking access");
        list.Search("  VaEL ");
        list.SetVisible(true);
        check(list.Visible.Single().Id == 4 && list.Snapshot().SequenceEqual(new[]{4,6,9,12}),
            "assign visible includes only matching names and submits all hidden assignments");
        list.Search("");
        list.Toggle(CabinGroup.Mechs);
        list.SetVisible(false);
        check(list.Snapshot().SequenceEqual(new[]{6,12}), "unassign visible preserves filtered assignments");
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
