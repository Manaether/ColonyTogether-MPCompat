using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using HarmonyLib;
using MPCompat_ManaOdysseyOwnClocks;
using UnityEngine;

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException(check);
    Console.WriteLine("PASS " + check);
}

static bool Near(float left, float right) => Math.Abs(left - right) < 0.0001f;

AssemblyLoadContext.Default.Resolving += (context, name) =>
    name.Name.StartsWith("UnityEngine.", StringComparison.Ordinal) ? UnityFacade(context, name) : null;

var cluster = new Rect(143f, 85f, 30f, 30f);
Require(CompactSpellIcons.TryFit(cluster, out var fit)
    && Near(fit.center.x, cluster.center.x)
    && Near(fit.center.y, cluster.center.y)
    && Near(fit.height, 30f)
    && Near(fit.width / fit.height, 75f / 87f), "30-pixel cluster artwork fits and stays centered");
var narrow = new Rect(5f, 7f, 24f, 40f);
Require(CompactSpellIcons.TryFit(narrow, out fit) && Near(fit.width, 24f)
    && fit.yMin >= narrow.yMin && fit.yMax <= narrow.yMax, "narrow tile fits on both axes");
Require(!CompactSpellIcons.TryFit(new Rect(0f, 0f, 75f, 75f), out _),
    "full-size native cards keep their original layout");
Require(!CompactSpellIcons.TryFit(new Rect(0f, 0f, 0f, 30f), out _)
    && !CompactSpellIcons.TryFit(new Rect(0f, 0f, 30f, float.NaN), out _),
    "invalid dimensions keep their original layout");

var begin = AccessTools.DeclaredMethod(typeof(CompactSpellIcons), "Begin");
var end = AccessTools.DeclaredMethod(typeof(CompactSpellIcons), "End");
var previous = Matrix4x4.Translate(new Vector3(8f, 13f, 0f)) * Matrix4x4.Scale(new Vector3(1.2f, 1.2f, 1f));
GUI.matrix = previous;
Event.current = new Event { type = EventType.MouseDown };
object[] patchArgs = { cluster, null };
begin.Invoke(null, patchArgs);
Require(patchArgs[1] == null && (Rect)patchArgs[0] == cluster && GUI.matrix == previous,
    "input events keep the existing transform and rectangle");
Event.current = new Event { type = EventType.Repaint };
begin.Invoke(null, patchArgs);
var card = (Rect)patchArgs[0];
CompactSpellIcons.TryFit(cluster, out fit);
var transformedTop = GUI.matrix.MultiplyPoint3x4(Vector3.zero);
var transformedBottom = GUI.matrix.MultiplyPoint3x4(new Vector3(75f, 87f, 0f));
var expectedTop = previous.MultiplyPoint3x4(new Vector3(fit.xMin, fit.yMin, 0f));
var expectedBottom = previous.MultiplyPoint3x4(new Vector3(fit.xMax, fit.yMax, 0f));
Require(card == new Rect(0f, 0f, 75f, 75f)
    && Vector3.Distance(transformedTop, expectedTop) < 0.0001f
    && Vector3.Distance(transformedBottom, expectedBottom) < 0.0001f,
    "Repaint fits the entire card inside the tile under the existing GUI transform");
end.Invoke(null, new[] { patchArgs[1] });
Require(GUI.matrix == previous, "finalizer restores the GUI transform");

if (args.Length != 2)
    throw new ArgumentException("Supply paths to AManaOdyssey.dll and UIRethemedGizmos.dll.");
var mana = Assembly.LoadFrom(args[0]);
Require(!CompactSpellIcons.Install(mana), "LFS absence skips installation");
Assembly.LoadFrom(args[1]);
Require(CompactSpellIcons.Install(mana), "Harmony installs against current Mana and LFS DLLs");

var renderer = mana.GetType("ManaOdyssey.Hud.SpellButton", throwOnError: true);
foreach (string name in new[] { "Draw", "DrawSummon" })
{
    var method = AccessTools.DeclaredMethod(renderer, name);
    var info = Harmony.GetPatchInfo(method);
    Require(info.Prefixes.Any(p => p.owner == "mpcompat.manaodyssey.compactspellicons")
        && info.Finalizers.Any(p => p.owner == "mpcompat.manaodyssey.compactspellicons"),
        name + " has its transform and restoration hooks");
}


// The native mod references individual Unity modules. RimWorld's test runtime
// provides those types in UnityStubs, which the game assembly also references.
static Assembly UnityFacade(AssemblyLoadContext context, AssemblyName identity)
{
    var stub = typeof(UnityEngine.Event).Assembly;
    var stubName = stub.GetName();
    var metadata = new MetadataBuilder();
    metadata.AddModule(0, metadata.GetOrAddString(identity.Name + ".dll"),
        metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
    metadata.AddAssembly(metadata.GetOrAddString(identity.Name), identity.Version, default,
        default, default, AssemblyHashAlgorithm.None);
    metadata.AddTypeDefinition(TypeAttributes.NotPublic, default, metadata.GetOrAddString("<Module>"),
        default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

    var reference = metadata.AddAssemblyReference(metadata.GetOrAddString(stubName.Name),
        stubName.Version, default, default, default, default);
    const TypeAttributes forwarder = (TypeAttributes)0x00200000;
    foreach (var type in stub.GetExportedTypes().Where(type => !type.IsNested))
    {
        metadata.AddExportedType(forwarder, metadata.GetOrAddString(type.Namespace ?? ""),
            metadata.GetOrAddString(type.Name), reference, 0);
    }

    var builder = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
        new MetadataRootBuilder(metadata), new BlobBuilder());
    var image = new BlobBuilder();
    builder.Serialize(image);
    using var stream = new MemoryStream(image.ToArray());
    return context.LoadFromStream(stream);
}
