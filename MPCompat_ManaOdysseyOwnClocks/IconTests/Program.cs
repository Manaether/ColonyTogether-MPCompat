using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using HarmonyLib;
using System.Xml.Linq;
using Verse;
using UnityEngine;

static void Require(bool condition, string check)
{
    if (!condition)
        throw new InvalidOperationException(check);
    Console.WriteLine("PASS " + check);
}

AssemblyLoadContext.Default.Resolving += (context, name) =>
    name.Name.StartsWith("UnityEngine.", StringComparison.Ordinal) ? UnityFacade(context, name) : null;

if (args.Length != 2)
    throw new ArgumentException("Supply paths to AManaOdyssey.dll and UIRethemedGizmos.dll.");
var mana = Assembly.LoadFrom(args[0]);
var lfs = Assembly.LoadFrom(args[1]);
var root = new FileInfo(args[1]).Directory.Parent.Parent.Parent;
var defs = XDocument.Load(Path.Combine(root.FullName, "Compatibility/ManaOdyssey/Defs/ManaOdysseySpells.xml"));
var patch = lfs.GetType("UIRethemed.Gizmos.FixedIconPatches", true);
var begin = AccessTools.DeclaredMethod(patch, "Begin");
var end = AccessTools.DeclaredMethod(patch, "End");
var leaveOut = AccessTools.DeclaredMethod(patch, "LeaveOut");
var sizes = (Dictionary<MethodBase, float>)AccessTools.DeclaredField(patch, "sizes").GetValue(null);

// Supply the installed FixedIconDef values without starting a game or the Def loader.
// Run LFS's own prefix and finalizer with the actual Mana DrawIcon signatures.
foreach (string name in new[] { "ManaOdyssey.Command_Spell", "ManaOdyssey.Command_SummonSpell" })
{
    var def = defs.Root.Elements("UIRethemed.Gizmos.FixedIconDef").Single(x => (string)x.Element("command") == name);
    var size = (float)def.Element("size");
    var draw = AccessTools.DeclaredMethod(mana.GetType(name, true), "DrawIcon",
        new[] { typeof(Rect), typeof(Material), typeof(GizmoRenderParms) });
    Require(draw != null && size == 75f, name + " has an LFS 75px icon definition");
    sizes.Add(draw, size);
    foreach (bool shrunk in new[] { true, false })
    {
        var before = Matrix4x4.Translate(new Vector3(8f, 13f, 0f));
        GUI.matrix = before;
        var tile = new Rect(143f, 85f, 30f, 30f);
        object[] values = { draw, tile, new GizmoRenderParms { shrunk = shrunk }, null };
        try
        {
            begin.Invoke(null, values);
            var expected = shrunk ? new Rect(tile.x, tile.y, size, size) : tile;
            Require((Rect)values[1] == expected && (values[3] != null) == shrunk,
                name + " LFS canvas selection, shrunk=" + shrunk);
            Require((bool)leaveOut.Invoke(null, null) == !shrunk, "LFS decoration filter follows compact drawing");
        }
        finally { end.Invoke(null, new[] { values[3] }); }
        Require(GUI.matrix == before && (bool)leaveOut.Invoke(null, null), "LFS restores the enclosing draw state");
    }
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
