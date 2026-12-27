using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using Verse;
internal static partial class Behavior
{
    static object Dummy(Type type) => RuntimeHelpers.GetUninitializedObject(type);
    static Assembly Load(string path) => Assembly.LoadFrom(Path.Combine(Environment.GetEnvironmentVariable("RW_WS"), path));
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("OK " + message); }
    static Type Mod(string mod, string t) => Assembly.LoadFrom($"MPCompat_{mod}/Assemblies/MPCompat_{mod}.dll").GetType($"MPCompat_{mod}.{t}", true);
    public static void Ownership()
    {
        var plants = Mod("LfsPlants", "Startup");
        var batches = AccessTools.Method(plants, "Batches").MakeGenericMethod(typeof(int));
        foreach (int n in new[] { 0, 1, 128, 129, 257 })
        {
            var vals = Enumerable.Range(0, n).ToList();
            var lists = ((IEnumerable<List<int>>)batches.Invoke(null, [vals])).ToArray();
            Check(lists.Length == (n + 127) / 128 && lists.All(x => x.Count <= 128) && lists.SelectMany(x => x).SequenceEqual(vals), "ordered batch size " + n);
        }
        var q = Mod("LfsQuests", "QuestBridge");
        var quest = (Quest)Dummy(typeof(Quest));
        bool Dismiss() => (bool)AccessTools.Method(q, "CanDismiss").Invoke(null, [quest]);
        Check(!Dismiss(), "quest unavailable bridge");
        AccessTools.PropertySetter(q, "HasBridge").Invoke(null, [true]);
        void Set(string field, object value) => AccessTools.Field(q, field).SetValue(null, value);
        Set("colonyFactionsActiveGetter", (Func<bool>)(() => true));
        Check(!Dismiss(), "quest missing permission members");
        Set("canManageMethod", (Func<Quest, bool>)(_ => true));
        Set("mayDismissMethod", (Func<Quest, int, bool>)((_, actor) => actor == 1));
        Set("actingColonyGetter", (Func<int>)(() => 1));
        Check(Dismiss(), "quest authorized");
        Set("actingColonyGetter", (Func<int>)(() => 2));
        Check(!Dismiss(), "quest foreign");
        Set("colonyFactionsActiveGetter", (Func<bool>)(() => false));
        Check(Dismiss(), "quest shared colony inactive");
        var questStartup = Mod("LfsQuests", "Startup");
        var initialize = AccessTools.Method(questStartup, "InitializeFilter").CreateDelegate<Action<Game>>();
        var game = (Game)Dummy(typeof(Game));
        bool ownOnly = false;
        int writes = 0;
        Set("ownOnlyGetter", (Func<bool>)(() => ownOnly));
        Set("ownOnlySetter", (Action<bool>)(value => { ownOnly = value; writes++; }));
        Set("colonyFactionsActiveGetter", (Func<bool>)(() => true));
        initialize(game);
        Check(writes == 0, "Single-player quest view unchanged");
        TestStub.Session = true;
        try
        {
            Set("colonyFactionsActiveGetter", (Func<bool>)(() => false));
            initialize(game);
            Check(writes == 0, "No quest preference until colony factions are active");
            Set("colonyFactionsActiveGetter", (Func<bool>)(() => true));
            initialize(game);
            Check(ownOnly && writes == 1, "My colony starts enabled");
            ownOnly = false;
            initialize(game);
            initialize(game);
            Check(!ownOnly && writes == 1, "Reopening Quests preserves manual opt-out");
            initialize((Game)Dummy(typeof(Game)));
            Check(ownOnly && writes == 2, "New game restores My colony default");
        }
        finally
        {
            TestStub.Session = false;
        }

        Load("3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll");
        var questData = Load("3829391880/Versions/1.7/Assemblies/UIRethemedQuests.dll").GetType("UIRethemed.Quests.QuestData", true);
        var refresh = AccessTools.Method(questData, "Refresh", Type.EmptyTypes);
        var questPatch = new Harmony("isolated.quests.default");
        questPatch.Patch(refresh, prefix: new HarmonyMethod(questStartup, "QuestDataRefresh_Prefix"));
        Check(Harmony.GetPatchInfo(refresh).Owners.Contains(questPatch.Id), "Quests default runs before page refresh");
        questPatch.UnpatchAll(questPatch.Id);
        var fac = Load("3832850311/Versions/1.7/Assemblies/UIRethemedFactions.dll").GetType("UIRethemed.Factions.FactionCentre", true);
        var relations = AccessTools.Method(fac, "BuildRelations");
        var shim = Mod("LfsFactions", "Startup");
        var original = PatchProcessor.GetOriginalInstructions(relations);
        var rewritten = ((IEnumerable<CodeInstruction>)AccessTools.Method(shim, "ReplaceIsPlayer_Transpiler").Invoke(null, [original])).ToList();
        Check(rewritten.Count(i => i.Calls(AccessTools.Method(shim, "IsOwnColony"))) == 2, "Factions BuildRelations switches both comparisons");
        var ct = Load("3825809806/Assemblies/ColonyTogether.Prototype.dll");
        foreach (var m in new[] { "Plants", "Wildlife" })
        {
            var o = Mod("Lfs" + m, "Startup+Ownership");
            foreach (var f in o.GetFields(BindingFlags.Static | BindingFlags.NonPublic))
            {
                Check(f.GetValue(null) is MethodInfo, m + " target " + f.Name);
            }
        }
        var pending = Mod("LfsPlants", "Startup+OptimisticPlant");
        var current = Dummy(pending);
        var old = Dummy(pending);
        var selection = (System.Collections.IDictionary)AccessTools.Field(plants, "optimisticPlants").GetValue(null);
        var first = (Zone_Growing)Dummy(typeof(Zone_Growing));
        var second = (Zone_Growing)Dummy(typeof(Zone_Growing));
        var third = (Zone_Growing)Dummy(typeof(Zone_Growing));
        selection[first] = current; selection[second] = old; selection[third] = old;
        var clear = AccessTools.Method(plants, "ClearOptimistic").MakeGenericMethod(typeof(Zone));
        clear.Invoke(null, [new List<Zone> { first, second }, old]);
        Check(selection.Count == 2 && selection[first] == current && selection[third] == old, "crop rollback keeps newer request and separate batch");
        var dataType = ct.GetType("ColonyTogether.SettlementData", true);
        var data = Activator.CreateInstance(dataType);
        var siteType = ct.GetType("ColonyTogether.SettlementRecord", true);
        var sites = (System.Collections.IList)AccessTools.Field(dataType, "Sites").GetValue(data);
        void Add(int id, int faction) { var site = Activator.CreateInstance(siteType); AccessTools.Field(siteType, "Id").SetValue(site, id); AccessTools.Field(siteType, "FactionId").SetValue(site, faction); sites.Add(site); }
        Add(1, 0); Add(2, 1);
        var owner = (Faction)Dummy(typeof(Faction));
        owner.loadID = 0;
        var allies = (Dictionary<string, bool>)AccessTools.Field(dataType, "Allies").GetValue(data);
        foreach (var m in new[] { "Plants", "Wildlife" })
        {
            var o = Mod("Lfs" + m, "Startup+Ownership");
            bool Shared(int seat) => (bool)AccessTools.Method(o, "Shared").Invoke(null, [data, seat, owner, m == "Plants" ? "Zones" : "Hunting"]);
            allies.Clear();
            Check(!Shared(0), m + " unassigned seat cannot share");
            Check(!Shared(2), m + " foreign colony cannot share");
            allies["1:2"] = true;
            Check(Shared(2), m + " explicit shared access");
        }

        Set("colonyFactionsActiveGetter", (Func<bool>)(() => throw new InvalidOperationException("test failure")));
        Check(!Dismiss(), "quest throwing permission bridge");

    }
    public static void Work()
    {
        Load("3832843406/Versions/1.7/Assemblies/UIRethemedCore.dll");
        var w = Load("3835296643/Versions/1.7/Assemblies/UIRethemedWork.dll");
        var inspector = Load("3825029855/Versions/1.7/Assemblies/UIRethemed.dll");
        var st = Mod("LfsWork", "Startup");
        var valid = AccessTools.Method(st, "ValidDay").CreateDelegate<Func<int[], bool>>();
        var uniform = AccessTools.Method(st, "UniformDay").CreateDelegate<Func<int, int[]>>();
        var day = uniform(3);
        Check(valid(day) && day.All(i => i == 3) && valid(uniform(0)) && valid(uniform(9)), "Work validates 0..9 days");
        Check(!valid(null) && !valid(new int[23]) && !valid(new int[25]) && !valid(uniform(10)) && !valid(uniform(-1)), "Work rejects invalid days");
        Type W(string type) => w.GetType("UIRethemed.Work." + type, true);
        var hours = W("Hours");
        var priorities = W("Priorities");
        var schedules = W("WorkSchedules");
        var uniformNative = AccessTools.Method(hours, "Uniform").CreateDelegate<Func<int[], bool>>();
        Check(uniformNative(day), "Native Hours recognizes uniform day to remove schedule");
        day[22] = 5;
        Check(!uniformNative(day), "Native Hours recognizes future-only change");
        var ct = Load("3825809806/Assemblies/ColonyTogether.Prototype.dll").GetType("ColonyTogether.ModActionValues", true);
        var encode = AccessTools.Method(ct, "Encode");
        var decode = AccessTools.Method(ct, "Decode");
        object RoundTrip(object input, Type t) => decode.Invoke(null, [encode.Invoke(null, [input, t, 0]), t, 0]);
        Check(((int[])RoundTrip(day, typeof(int[]))).SequenceEqual(day), "24-hour day round-trip");
        Check(((string)RoundTrip("14,56", typeof(string))) == "14,56", "Portrait accepted subset round-trip");
        var portrait = Mod("LfsColonistPortrait", "PawnOrderSync");
        Check(AccessTools.Method(portrait, "SetPawnDisplayOrdersAction").ReturnType == typeof(string), "Portrait action returns subset");
        var draft = Mod("Achtung", "DraftOrderSync");
        var max = (int)AccessTools.Field(draft, "MaxBatchPawns").GetRawConstantValue();
        Check(max == 128 && ((int[])RoundTrip(new int[max], typeof(int[]))).Length == 128, "Achtung bound equals CT list max");
        try { RoundTrip(new int[max + 1], typeof(int[])); throw new Exception("allowed oversize"); } catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { Check(true, "CT rejects 129 entries"); }
        var gear = inspector.GetType("UIRethemed.InspectorTabs.GearStrip", true);
        var kind = inspector.GetType("UIRethemed.InspectorTabs.GearStripKind", true);
        Check(Enum.IsDefined(kind, "Everything") && AccessTools.Method(gear, "WhyNot", [typeof(Pawn)]).ReturnType == typeof(string) && AccessTools.Method(gear, "Takes", [typeof(Pawn), typeof(Thing), kind]).ReturnType == typeof(bool), "GearStrip precondition signatures");
        var harmony = new Harmony("work.test");
        foreach (var (type, name, prefix) in new[] { (hours, "Day", "Day"), (hours, "Write", "Write"), (hours, "WriteDay", "WriteDay"), (hours, "Restore", "Restore"), (hours, "Remove", "Remove"), (schedules, "Rescale", "RescaleDays"), (priorities, "Raw", "Raw"), (priorities, "Get", "Get") })
        {
            harmony.Patch(AccessTools.Method(type, name), prefix: new HarmonyMethod(st, prefix + "_Prefix"));
            Check(true, $"Installed {type.Name}.{name} prefix");
        }
        harmony.Patch(AccessTools.Method(priorities, "Rescale"), transpiler: new HarmonyMethod(st, "RelaySetPriority_Transpiler"));
        Check(true, "Priorities.Rescale transpiler");
        foreach (var (type, name, func) in new[] { (hours, "DayOf", typeof(Func<Pawn, WorkTypeDef, int[]>)), (hours, "DayCopy", typeof(Func<Pawn, WorkTypeDef, int[]>)), (hours, "Viewed", typeof(Func<int, bool>)), (hours, "Ready", typeof(Action)), (priorities, "PlayerPawns", typeof(Func<IEnumerable<Pawn>>)), (priorities, "Remap", typeof(Func<int, int, int, int>)), (W("WorkData"), "SetDirty", typeof(Action)), (W("PriorityJournal"), "Note", typeof(Action<Pawn, WorkTypeDef>)) })
        {
            var f = AccessTools.Method(st, "Bind").MakeGenericMethod(func).Invoke(null, [type, name]);
            Check(f != null, $"{type.Name}.{name} delegate");
        }

    }
}
