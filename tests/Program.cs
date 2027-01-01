using System.Reflection;
using System.Xml.Linq;
using System.Xml.XPath;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RimWorld;
using RimWorld.Planet;
using Verse;
using HarmonyLib;

var game = Environment.GetEnvironmentVariable("RW_GAME") ?? throw new InvalidOperationException("Set RW_GAME to the RimWorld directory.");
var ws = Environment.GetEnvironmentVariable("RW_WS") ?? throw new InvalidOperationException("Set RW_WS to the Workshop content directory for app 294100.");
AssemblyLoadContext.Default.Resolving += (ctx, n) => File.Exists(Path.Combine(game, n.Name + ".dll")) ? ctx.LoadFromAssemblyPath(Path.Combine(game, n.Name + ".dll")) : null;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("OK " + message); }
Type Mod(string mod, string t) => Assembly.LoadFrom($"MPCompat_{mod}/Assemblies/MPCompat_{mod}.dll").GetType($"MPCompat_{mod}.{t}", true);
object Dummy(Type type) => RuntimeHelpers.GetUninitializedObject(type);
// Never initialize ColonyTogether's live session or menu in a standalone process.
var sandbox = new Harmony("isolated.compat.probe");
foreach (var key in new[] { "Available", "InSession", "IsHost" })
    sandbox.Patch(AccessTools.PropertyGetter(typeof(RimworldMultiplayer.Api.Multiplayer), key), prefix: new HarmonyMethod(AccessTools.Method(typeof(TestStub), "Offline")));
if (args.Contains("--policies")) { PolicyMenus.Run(); return; }
if (args.Contains("--three-colonies")) { Behavior.ThreeColonies(); return; }
if (args.Contains("--achtung")) { Behavior.Achtung(); return; }
// Exercise the shipped XPath against both pack configurations. Actual def
// loading and cross-references still need a clean game startup.
var fallback = XDocument.Load("MPCompat_ProgressionRobotics/Patches/FernySpacerStart.xml")
    .Root.Elements("Operation").Single();
var addTag = fallback.Element("nomatch");
var added = addTag.Element("value").Elements().Single();
Check((string)fallback.Attribute("Class")=="PatchOperationConditional" && fallback.Element("match")==null &&
    (string)addTag.Attribute("Class")=="PatchOperationAdd" &&
    XNode.DeepEquals(added,XElement.Parse("<ResearchProjectTagDef><defName>FernySpacerStart</defName></ResearchProjectTagDef>")),
    "Robotics adds only a research tag with no research grants");
foreach(bool exists in new[]{false,true})
{
    var defs = XDocument.Parse("<Defs><ResearchProjectTagDef><defName>Unrelated</defName></ResearchProjectTagDef></Defs>");
    if(exists) defs.Root.Add(new XElement(added));
    var match = defs.XPathSelectElement(fallback.Element("xpath").Value);
    Check((match!=null)==exists && defs.XPathSelectElement(addTag.Element("xpath").Value)==defs.Root,
        "Robotics fallback respects existing tag="+exists);
}
var shim = Assembly.LoadFrom("MPCompat_RealisticWater/Assemblies/MPCompat_RealisticWater.dll").GetType("MPCompat_RealisticWater.Startup", true);
var river = Assembly.LoadFrom(Path.Combine(ws, "3836456822/1.7/Assemblies/RealisticRivers.dll")).GetType("RealisticRivers.MapComponent_Rivers", true);
var check = AccessTools.Method(shim, "IsCoreTextureMissing");
var comp = Dummy(river);
var tex = Dummy(typeof(UnityEngine.Texture2D));
Check((UnityEngine.Object)tex != null, "Texture placeholder");
foreach (string name in new[] { "field", "flow", "cells", "bed" })
{
    var f = AccessTools.Field(river, name);
    AccessTools.Field(shim, name + "TexField").SetValue(null, f);
    f.SetValue(comp, tex);
}
AccessTools.Field(shim, "anyRiverField").SetValue(null, AccessTools.Field(river, "anyRiver"));
AccessTools.Field(shim, "floodFlowField").SetValue(null, AccessTools.Field(river, "prevHasFlowFlood"));
void Water(string name, bool anyRiver, object flow, object bed, bool expected)
{
    AccessTools.Field(river, "anyRiver").SetValue(comp, anyRiver);
    AccessTools.Field(river, "anyWater").SetValue(comp, true);
    AccessTools.Field(river, "flow").SetValue(comp, flow);
    AccessTools.Field(river, "bed").SetValue(comp, bed);
    bool actual = (bool)check.Invoke(null, new[] { comp });
    Check(actual == expected, name + " recovery=" + actual);
}
Water("Normal river", true, tex, tex, false);
Water("Still water", false, null, tex, false);
Water("River missing bed", true, tex, null, true);
Water("River missing flow", true, null, tex, true);
AccessTools.Field(river, "prevHasFlowFlood").SetValue(comp, true);
Water("Flood missing flow", false, null, tex, true);
Water("Flood with flow", false, tex, tex, false);
AccessTools.Field(river, "prevHasFlowFlood").SetValue(comp, false);
Water("Flood ended", false, null, tex, false);
// A failed rebuild can only retry after a genuine invalidation.
foreach (string name in new[] { "dirty", "anyWater", "hasBuiltOnce", "buildJob", "cellSig", "paintSig", "lastBuild", "globalsDirty" })
    AccessTools.Field(shim, name + "Field").SetValue(null, AccessTools.Field(river, name));
AccessTools.Field(shim, "markDirtyMethod").SetValue(null, AccessTools.Method(river, "MarkDirty"));
AccessTools.Field(river, "map").SetValue(comp, Dummy(typeof(Map)));
AccessTools.Field(river, "field").SetValue(comp, null);
var dirty = AccessTools.Field(river, "dirty");
var recover = AccessTools.Method(shim, "CheckRecovery");
void Recover(float now) => recover.Invoke(null, new object[] { comp, now });
Recover(1);
Check(!(bool)dirty.GetValue(comp), "Water waits for first paint");
AccessTools.Field(river, "hasBuiltOnce").SetValue(comp, true);
Recover(2);
Check((bool)dirty.GetValue(comp), "Water queues one full rebuild");
dirty.SetValue(comp, false);
Recover(3);
Check(!(bool)dirty.GetValue(comp), "Water respects cooldown");
Recover(8);
Check(!(bool)dirty.GetValue(comp), "Water prevents endless retry");
AccessTools.Field(river, "anyWater").SetValue(comp, false);
Recover(9);
AccessTools.Field(river, "anyWater").SetValue(comp, true);
Recover(10);
Check((bool)dirty.GetValue(comp), "New wet period may recover");
if (args.Contains("--water")) return;
// The drag probe loads CT itself. Exercise standalone registration before CT is present.
Behavior.Gameplay();
Behavior.Achtung();
var ct = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Assemblies/ColonyTogether.Prototype.dll"));
Type Lfs(string mod, string type)
{
    var j = System.Text.Json.JsonDocument.Parse(File.ReadAllText($"MPCompat_Lfs{mod}/compat.json"));
    var id = j.RootElement.GetProperty("workshop").GetString();
    string path = Path.Combine(ws, id, "Versions/1.7/Assemblies", mod == "InspectorTabs" ? "UIRethemed.dll" : $"UIRethemed{mod}.dll");
    return Assembly.LoadFrom(path).GetType($"UIRethemed.{mod}.{type}", true);
}
void CheckBridge(string mod, string type, string property, params string[] members)
{
    var t = Mod(mod, type);
    AccessTools.Method(t, "Init").Invoke(null, null);
    Check((bool)AccessTools.Property(t, property).GetValue(null) && members.All(n => AccessTools.Field(t, n).GetValue(null) != null), mod + " bridge");
}
var core = Lfs("Core", "HoverCard");
Check(AccessTools.GetDeclaredMethods(core).Any(m => m.Name == "Request" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(object)), "Core hover key contract");
var hover = AccessTools.DeclaredMethod(Mod("LfsCore","Startup"), "StabilizeHoverKey").CreateDelegate<Func<object,object>>();
object HoverFor(int pawnId)
{
    var owner = (Pawn)Dummy(typeof(Pawn));
    owner.thingIDNumber = pawnId;
    var health = (Pawn_HealthTracker)Dummy(typeof(Pawn_HealthTracker));
    AccessTools.Field(typeof(Pawn_HealthTracker), "pawn").SetValue(health,owner);
    return hover(("card", health));
}
Check(HoverFor(41).Equals(HoverFor(41)) && !HoverFor(41).Equals(HoverFor(42)),
    "Core hover survives replica replacement and resets on another pawn");
foreach (var mod in new[] { "LfsAnimals", "LfsAssign", "LfsColonistCard", "LfsInspectorTabs" })
{
    CheckBridge(mod, "PolicyBridge", "HasBridge", "ownerFunc", "currentDefaultFunc");
    var source = CSharpSyntaxTree.ParseText(File.ReadAllText($"MPCompat_{mod}/Source/PolicyBridge.cs")).GetRoot();
    var filter = source.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "FilterPolicies");
    var reference = CSharpSyntaxTree.ParseText(File.ReadAllText("MPCompat_LfsAnimals/Source/PolicyBridge.cs")).GetRoot();
    Check(filter.IsEquivalentTo(reference.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "FilterPolicies")), mod + " policy filter parity");
}
foreach (var kind in new[] { "Apparel", "Food", "Drug", "Reading" })
    Check(AccessTools.PropertyGetter(Lfs("Assign", "PolicyKind+" + kind + "Kind"), "Policies") != null, kind + " policies");
foreach (var window in new[] { "AnimalsHelp", "AutoSlaughterWindow", "RenameWindow" })
    Check(typeof(Window).IsAssignableFrom(Lfs("Animals", window)), window + " local window");
var card = Mod("LfsColonistCard", "Startup");
var sections = AccessTools.Method(Lfs("ColonistCard", "PolicyMenu"), "Sections", new[] { typeof(Pawn), typeof(string) });
Check(sections != null && sections.IsStatic, "Policy menu receives inspected pawn");
var outerPawn = (Pawn)Dummy(typeof(Pawn));
var b = (Pawn)Dummy(typeof(Pawn));
var pawnField = AccessTools.Field(card, "policyPawn");
object[] first = { outerPawn, null }, nested = { b, null };
var enter = AccessTools.Method(card, "Sections_Prefix");
var leave = AccessTools.Method(card, "Sections_Finalizer");
enter.Invoke(null, first); enter.Invoke(null, nested);
Check(ReferenceEquals(pawnField.GetValue(null), b), "Nested policy menu uses inspected pawn");
leave.Invoke(null, new[] { nested[1] });
Check(ReferenceEquals(pawnField.GetValue(null), outerPawn), "Outer policy pawn restored");
leave.Invoke(null, new[] { first[1] });
Check(pawnField.GetValue(null) == null, "Policy scope cleared");
CheckBridge("ManaOdysseyOwnClocks", "ClockBridge", "HasClocksBridge");
CheckBridge("LfsMainBar", "ClockSpeedBridge", "HasBridge");
CheckBridge("LfsNotifications", "NotificationBridge", "HasInternalBridge", "alertVisibilityBegin", "alertVisibilityRestore", "messageShown", "ownAlertTarget", "questVisible");
Check(AccessTools.Method(Lfs("MainBar", "DateCard"), "Set", new[] { typeof(long), typeof(UnityEngine.Vector2) }) != null && AccessTools.Method(Lfs("MainBar", "BarControls"), "DateTip", Type.EmptyTypes) != null, "Date and tooltip signatures");
var bar = Mod("LfsMainBar","Startup");
var days = AccessTools.PropertyGetter(typeof(GenDate), nameof(GenDate.DaysPassed));
var ownDays = AccessTools.DeclaredMethod(bar,"ColonyDaysPassed");
var translate = AccessTools.DeclaredMethod(bar,"DaysPassed_Transpiler");
foreach (var draw in new[]{AccessTools.Method(Lfs("MainBar","DateCard"),"Set",new[]{typeof(long),typeof(UnityEngine.Vector2)}),
    AccessTools.Method(Lfs("MainBar","BarControls"),"DateTip",Type.EmptyTypes)})
{
    var code = PatchProcessor.GetOriginalInstructions(draw);
    int calls = code.Count(i=>i.Calls(days));
    Check(calls>0,draw.Name+" still reads DaysPassed");
    var after = ((IEnumerable<CodeInstruction>)translate.Invoke(null,new object[]{code,draw})).ToList();
    Check(!after.Any(i=>i.Calls(days)) && after.Count(i=>i.Calls(ownDays))==calls,
        draw.Name+" uses the colony day for each date read");
}
Check(AccessTools.PropertyGetter(Lfs("MainBar","BarControls"),"CurrentSpeed").ReturnType == typeof(TimeSpeed),
    "current speed hook preserves the native time speed type");
var maps = AccessTools.PropertyGetter(typeof(Find), "Maps");
var sites = AccessTools.GetDeclaredMethods(Lfs("Ideology", "IdeoData")).Where(m => m.GetMethodBody() != null).Sum(m => PatchProcessor.GetOriginalInstructions(m).Count(i => i.Calls(maps)));
Check(sites == 4, "Ideology map enumeration sites");
var relation = AccessTools.Method(Lfs("Factions", "FactionCentre"), "BuildRelations");
Check(PatchProcessor.GetOriginalInstructions(relation).Any(i => i.Calls(AccessTools.PropertyGetter(typeof(Faction), "IsPlayer"))), "Faction centre player comparison");
var history = Mod("LfsHistory", "LfsHistoryColonyData");
var h = Activator.CreateInstance(history, new object[] { null });
foreach (string kind in new[] { "Map", "Threat" })
{
    var recordOwner = AccessTools.Method(history, "Record" + kind + "Owner");
    var owners = (Dictionary<int, int>)AccessTools.Field(history, kind.ToLowerInvariant() + "Owners").GetValue(h);
    recordOwner.Invoke(h, new object[] { 3, 0 });
    recordOwner.Invoke(h, new object[] { 4, -1 });
    Check(owners.Count == 1 && owners[3] == 0, kind + " accepts faction zero and rejects missing owner");
}
var queues = Mod("LfsResearch", "LfsResearchColonyQueues");
var owner = AccessTools.Method(queues, "NativeOwner");
Faction Colony(int id)
{
    var f = (Faction)Dummy(typeof(Faction));
    f.loadID = id;
    f.def = (FactionDef)Dummy(typeof(FactionDef));
    f.def.isPlayer = true;
    return f;
}
var home = Colony(0); var guest = Colony(3);
int OwnerFor(int id, params Faction[] factions) => (int)owner.Invoke(null, new object[] { id, factions });
Check(OwnerFor(0, guest, home) == 0 && OwnerFor(-1, guest, home) == -1 && OwnerFor(-1, guest) == 3,
    "Research supports player faction zero, rejects ambiguous ownership and retains the single-faction fallback");
Check(OwnerFor(99, guest, home) == -1 && OwnerFor(99, guest) == -1 && OwnerFor(3, home, guest) == 3,
    "Research uses the saved CT faction independently of selection or list order and rejects stale owners");
var researchBank = ct.GetType("ColonyTogether.ColonyResearchGame", true);
var bank = Dummy(researchBank);
var researchOwnership = Mod("LfsResearch", "ResearchOwnership");
AccessTools.Field(researchBank, "PrimaryFaction").SetValue(bank, 42);
Check((int)AccessTools.Method(researchOwnership, "PrimaryId").Invoke(null, new[] { bank }) == 42 &&
    AccessTools.Field(researchBank, "Primary").FieldType == typeof(ResearchManager) &&
    AccessTools.Field(researchBank, "Colonies").FieldType == typeof(Dictionary<int, ResearchManager>),
    "Dedicated server research binding uses CT's saved primary and separate managers");
var authority = ct.GetType("ColonyTogether.Authority", true);
var memberType = ct.GetType("ColonyTogether.Member", true);
Check(AccessTools.Field(ct.GetType("ColonyTogether.Bridge"), "Host").FieldType == authority && AccessTools.Property(authority, "Members") != null && AccessTools.Field(memberType, "Id").FieldType == typeof(int) && AccessTools.Method(ct.GetType("ColonyTogether.CheatAccess"), "Allowed", new[] { authority, memberType, typeof(Map), typeof(IntVec3?), typeof(IEnumerable<Thing>) }).ReturnType == typeof(bool), "Developer research permission contract");
if (args.Contains("--bridges")) return;
Behavior.Ownership();
Behavior.Work();
// RunAndGun borrows CT's registered action by reflection. It is neither a local
// registration nor a helper argument. Recognize only the reviewed call shape.
bool NativeToggle(InvocationExpressionSyntax req)
{
    var method = req.Ancestors().OfType<MethodDeclarationSyntax>().First();
    var args = req.ArgumentList.Arguments;
    var binding = method.DescendantNodes().OfType<VariableDeclaratorSyntax>()
        .SingleOrDefault(v => v.Identifier.Text == "action");
    return method.Identifier.Text == "RequestPrefix" &&
        binding?.Initializer?.Value.ToString() == "actionIdField.GetValue(null) as string" &&
        args[0].Expression.ToString() == "action" &&
        args[1].Expression.ToString() == "ExistingActionVersion" &&
        args[2].Expression is ArrayCreationExpressionSyntax array && array.Type.ToString() == "object[]" &&
        array.Initializer != null && array.Initializer.Expressions.Select(x => x.ToString()).SequenceEqual(new[] { "pawn", "entry.Desired" });
}
string Scope(SyntaxNode node) => string.Join(".", node.Ancestors().Reverse().Select(a => a switch
{
    BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
    TypeDeclarationSyntax type => type.Identifier.Text,
    _ => null
}).OfType<string>());

int matched = 0, deferred = 0, native = 0;
foreach (var dir in Directory.GetDirectories(".", "MPCompat_*"))
{
    if (!Directory.Exists(dir + "/Source")) continue; // XML-only compatibility patches have no C# project
    var trees = Directory.GetFiles(dir + "/Source", "*.cs", SearchOption.AllDirectories)
        .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "obj" or "bin"))
        .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path)).ToArray();
    var roots = trees.Select(tree => tree.GetRoot()).ToArray();
    var invocations = roots.SelectMany(root => root.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToArray();
    var registrations = invocations.Where(call => call.Expression.ToString() == "Multiplayer.RegisterAction" &&
        call.Parent is AssignmentExpressionSyntax).ToArray();
    var compilation = CSharpCompilation.Create("ActionContracts", trees,
        new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) });
    var models = trees.ToDictionary(tree => tree, tree => compilation.GetSemanticModel(tree));
    var registrationFields = registrations.ToLookup(call =>
        models[call.SyntaxTree].GetSymbolInfo(((AssignmentExpressionSyntax)call.Parent).Left).Symbol,
        SymbolEqualityComparer.Default);

    void ValidateAction(ExpressionSyntax id, SyntaxNode context, ArgumentSyntax version, ArrayCreationExpressionSyntax payload, string location)
    {
        if (id is SwitchExpressionSyntax choice)
        {
            foreach (var arm in choice.Arms)
                ValidateAction(arm.Expression, context, version, payload, location);
            return;
        }

        var field = models[id.SyntaxTree].GetSymbolInfo(id).Symbol;
        if (field is not IFieldSymbol)
            throw new Exception($"Unresolved action {id} in {Scope(context)} at {location}");
        var registration = registrationFields[field].SingleOrDefault()
            ?? throw new Exception($"Unregistered action {field} at {location}");
        var parts = registration.ArgumentList.Arguments;
        if (parts[0].Expression is not TypeOfExpressionSyntax host ||
            models[registration.SyntaxTree].GetTypeInfo(host.Type).Type is not INamedTypeSymbol owner ||
            parts[1].Expression is not InvocationExpressionSyntax handlerName ||
            handlerName.Expression.ToString() != "nameof")
            throw new Exception($"Unsupported registration for {field} at {location}");
        var handler = handlerName.ArgumentList.Arguments.Single().Expression.ToString();
        var declaration = owner.GetMembers(handler).OfType<IMethodSymbol>().Single();
        if (declaration.Parameters.Length != payload.Initializer.Expressions.Count ||
            parts[2].Expression.ToString() != version.Expression.ToString())
            throw new Exception($"Action contract mismatch for {owner}.{handler} at {location}");
    }

    foreach (var req in invocations.Where(call => call.Expression.ToString() == "Multiplayer.RequestAction"))
    {
        var file = req.SyntaxTree.FilePath;
        var root = req.SyntaxTree.GetRoot();
        var args1 = req.ArgumentList.Arguments;
        if (args1.Count < 3) throw new Exception($"Missing RequestAction arguments in {file}");
        var id = args1[0].Expression;
        var location = $"{file}:{req.GetLocation().GetLineSpan().StartLinePosition.Line + 1} ({id})";
        if (args1[2].Expression is not ArrayCreationExpressionSyntax { Initializer: not null } payload)
            throw new Exception("Unknown payload at " + location);
        var helper = req.Ancestors().OfType<MethodDeclarationSyntax>().First();
        if (Path.GetFileName(dir) == "MPCompat_RunAndGunFeedback" && Path.GetFileName(file) == "Startup.cs" && NativeToggle(req))
        {
            var v12 = Path.Combine(ws, "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll");
            if (File.Exists(v12)) Assembly.LoadFrom(v12);
            var official = Assembly.LoadFrom(Path.Combine(ws, "3825809806/Compat/RunAndGunMultiplayer/Assemblies/RunAndGunMultiplayer.dll"))
                .GetType("RunAndGunMultiplayer.Startup", true);
            var feedback = Mod("RunAndGunFeedback", "Startup");
            var request = AccessTools.Method(official, "RequestToggle", new[] { typeof(Pawn) });
            var action = AccessTools.Field(official, "action");
            var host = AccessTools.Method(official, "SetMovingFire", new[] { typeof(Pawn), typeof(bool) });
            var version = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.Text == "ExistingActionVersion");
            Check(version.Initializer?.Value.ToString() == "1" && action.IsStatic && action.FieldType == typeof(string) && host is { IsStatic: true } &&
                (int)AccessTools.Field(feedback, "ExistingActionVersion").GetRawConstantValue() == 1 &&
                (bool)AccessTools.Method(feedback, "SameRequestContract").Invoke(null, new object[] { request, action }),
                "RunAndGun installed CT v1 handler and request (Pawn, bool)");
            foreach (var bad in new[] { "action, 2, new object[] { pawn, entry.Desired }",
                "action, ExistingActionVersion, new object[] { pawn }",
                "action, ExistingActionVersion, new object[] { entry.Desired, pawn }" })
            {
                var changed = helper.ReplaceNode(req.ArgumentList, SyntaxFactory.ParseArgumentList("(" + bad + ", null)"));
                Check(!NativeToggle(changed.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Single(x => x.Expression.ToString() == "Multiplayer.RequestAction")), "RunAndGun rejects " + bad);
            }
            native++;
            continue;
        }

        var parameter = helper.ParameterList.Parameters.SingleOrDefault(p => p.Identifier.Text == id.ToString());
        if (parameter != null)
        {
            int index = helper.ParameterList.Parameters.IndexOf(parameter);
            // EdgeUI.RequestCaravan can be called from a sibling class that registers the action.
            var helperOwner = helper.Ancestors().OfType<ClassDeclarationSyntax>().First().Identifier.Text;
            var qualified = helperOwner + "." + helper.Identifier.Text;
            var calls = invocations.Where(call => call.Expression.ToString() == qualified ||
                (Scope(call) == Scope(helper) && call.Expression.ToString() == helper.Identifier.Text)).ToArray();
            if (calls.Length == 0) throw new Exception("No caller of " + qualified + " at " + location);
            foreach (var use in calls)
            {
                ValidateAction(use.ArgumentList.Arguments[index].Expression, use, args1[1], payload, location);
                deferred++;
            }
            continue;
        }

        var model = models[id.SyntaxTree];
        if (model.GetSymbolInfo(id).Symbol is ILocalSymbol local)
        {
            var binding = local.DeclaringSyntaxReferences.Single().GetSyntax() as VariableDeclaratorSyntax;
            if (binding?.Initializer?.Value is not SwitchExpressionSyntax choice ||
                binding.SpanStart >= req.SpanStart ||
                helper.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assignment =>
                    SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(assignment.Left).Symbol, local)))
                throw new Exception("Unsupported action binding at " + location);
            id = choice;
        }

        ValidateAction(id, req, args1[1], payload, location);
        matched++;
    }
}
Check(matched >= 40 && deferred >= 10 && native == 1, $"action arities and versions: {matched} direct, {deferred} indirect, {native} native");
var wh = Mod("WH40k", "AssaultPodAndAircraftSync");
var mim = Assembly.LoadFrom(Path.Combine(ws, "3092884094/1.7/Assemblies/MIM40kFactions1.6.dll"));
var enqueue = mim.GetType("MIM40kFactions.GameComponent_AssaultPodDrops", true).GetMethod("Enqueue");
var instructions = PatchProcessor.GetOriginalInstructions(enqueue);
var pause = AccessTools.Method(typeof(TickManager), "Pause", Type.EmptyTypes);
var replacement = AccessTools.Method(wh, "PauseOutsideMultiplayer");
Check(instructions.Count(i => i.Calls(pause)) == 1, "MIM enqueue pause site");
var rewritten = ((IEnumerable<CodeInstruction>)AccessTools.Method(wh, "Enqueue_Transpiler").Invoke(null, new object[] { instructions })).ToList();
Check(rewritten.Count(i => i.Calls(replacement)) == 1 && !rewritten.Any(i => i.Calls(pause)) && rewritten.Count == instructions.Count, "only enqueue pause replaced");
var paint = mim.GetType("MIM40kFactions.Marking.PawnBodyPaintUtility", true);
var dye = mim.GetType("MIM40kFactions.ApparelDyeingUtility", true);
Check(paint.GetMethod("CanOrderPaint", [typeof(Pawn), typeof(Pawn)]).ReturnType == typeof(AcceptanceReport) && paint.GetMethod("TryMakePaintJob", [typeof(Pawn), typeof(Pawn), typeof(string).MakeByRefType()]) != null, "WH40k body paint signatures");
Check(dye.GetMethod("CanUseStation", [typeof(Pawn), typeof(Thing)]).ReturnType == typeof(AcceptanceReport) && dye.GetMethod("TryMakeDyeJob", [typeof(Pawn), typeof(Thing), typeof(int).MakeByRefType()]) != null, "WH40k station signatures");
var lifter = Mod("DeadManSwitch", "LifterAndPermitSync");
AccessTools.Field(lifter, "lifterArrivalType").SetValue(null, typeof(string));
var pack = AccessTools.Method(lifter, "TryClassifyLifterArrival");
var build = AccessTools.Method(lifter, "BuildLifterArrival");
PawnsArrivalModeDefOf.EdgeDrop = (PawnsArrivalModeDef)Dummy(typeof(PawnsArrivalModeDef));
PawnsArrivalModeDefOf.CenterDrop = (PawnsArrivalModeDef)Dummy(typeof(PawnsArrivalModeDef));
foreach (var mode in new[] { PawnsArrivalModeDefOf.CenterDrop, PawnsArrivalModeDefOf.EdgeDrop })
{
    foreach (var item in new TransportersArrivalAction[] { new TransportersArrivalAction_VisitSite((Site)Dummy(typeof(Site)), mode), new TransportersArrivalAction_AttackSettlement((Settlement)Dummy(typeof(Settlement)), mode) })
    {
        object[] a = { item, 0, null };
        bool ok = (bool)pack.Invoke(null, a);
        var unpacked = build.Invoke(null, new object[] { a[1], a[2] });
        Check(ok && unpacked.GetType() == item.GetType() && ReferenceEquals(mode, AccessTools.Field(item.GetType(), "arrivalMode").GetValue(unpacked)), "DMS arrival " + a[1]);
    }
}
Check(build.Invoke(null, new object[] { 2, null }) is TransportersArrivalAction_FormCaravan && build.Invoke(null, new object[] { 4, null }) == null, "optional vs required targets");

var lfs = Assembly.LoadFrom(Path.Combine(ws, "3856674104/Versions/1.7/Assemblies/UIRethemedResearch.dll"));
var qtype = lfs.GetType("UIRethemed.Research.ResearchQueue", true);
var line = lfs.GetType("UIRethemed.Research.QueueLine", true);
var s = Mod("LfsResearch", "Startup");
void Set(string field, object value) => AccessTools.Field(s, field).SetValue(null, value);
Set("ResearchQueueType", qtype); Set("QueueLineType", line);
Set("QueueProjectsField", AccessTools.Field(qtype, "projects")); Set("QueueOthersField", AccessTools.Field(qtype, "others")); Set("QueueFinishedField", AccessTools.Field(qtype, "finished"));
Set("QueueLineKeyField", AccessTools.Field(line, "key")); Set("QueueLineProjectsField", AccessTools.Field(line, "projects"));
var store = Mod("LfsResearch", "LfsResearchColonyQueues");
object instance = Activator.CreateInstance(store, new object[] { null });
AccessTools.Field(store, "primaryFactionId").SetValue(instance, 0);
var records = (System.Collections.IDictionary)AccessTools.Field(store, "records").GetValue(instance);
var record = Activator.CreateInstance(Mod("LfsResearch", "ColonyQueueRecord"));
var project = (ResearchProjectDef)Dummy(typeof(ResearchProjectDef));
var projects = (List<ResearchProjectDef>)AccessTools.Field(record.GetType(), "projects").GetValue(record);
projects.Add(project);
records.Add(3, record);
object primary = Activator.CreateInstance(qtype, new object[] { null });
object Get(int id) => AccessTools.Method(store, "GetQueueForColony").Invoke(instance, new object[] { id, primary });
object other = Get(3);
List<ResearchProjectDef> ListOf(object queue) => (List<ResearchProjectDef>)AccessTools.Field(qtype, "projects").GetValue(queue);
Check(ReferenceEquals(primary, Get(0)) && !ReferenceEquals(other, primary) && ListOf(primary).Count == 0 && ListOf(other).Single() == project, "separate native and guest research queues, faction 0");
projects.Clear(); AccessTools.Field(store, "revision").SetValue(instance, 2);
Check(ListOf(Get(3)).Count == 0, "queue refresh after revision");

var aircraft = AccessTools.Method(wh, "BuildAircraftArrival");
Check(aircraft.Invoke(null, new object[] { null, 4, null, IntVec3.Invalid, IntVec3.Invalid, 0, 0 }) is TransportersArrivalAction_FormCaravan && aircraft.Invoke(null, new object[] { null, 5, null, IntVec3.Invalid, IntVec3.Invalid, 0, 0 }) == null, "WH40k caravan arrival without map target");
class TestStub
{
    public static bool Session, Host;
    public static bool Offline(MethodBase __originalMethod, ref bool __result) { __result = Session && (__originalMethod.Name == "get_InSession" || (Host && __originalMethod.Name == "get_IsHost")); return false; }
}
