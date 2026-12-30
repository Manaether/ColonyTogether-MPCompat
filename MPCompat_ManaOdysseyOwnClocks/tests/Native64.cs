using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

// On 0.64 the official assembly installs its own patches. Run that initializer
// with an actual Mana assembly in the simulated mod list, stubbing only transport.
internal static class Native64
{
    internal static Type Api;
    private static ModContentPack pack;
    internal static void Prepare(Assembly mana, Assembly official, string workshop, Harmony h)
    {
        Api = Assembly.LoadFrom(Path.Combine(workshop,
            "3825809806/Compat/Api/Assemblies/RimworldMultiplayer.Api.v12.dll"))
            .GetType("RimworldMultiplayer.Api.Multiplayer", true);
        void Patch(MethodInfo method, Type owner, string prefix) =>
            h.Patch(method, prefix: new HarmonyMethod(owner, prefix));
        foreach (var name in new[] { "Available", "LocalPlayer", "CurrentPlayer", "HostApiVersion" })
            Patch(AccessTools.PropertyGetter(Api, name), typeof(Stubs),
                name == "Available" ? "Yes" : name == "HostApiVersion" ? "Version" : "Player");
        Patch(AccessTools.Method(Api, "Supports", new[] { typeof(string) }), typeof(Stubs), "Yes");
        foreach (var method in AccessTools.GetDeclaredMethods(Api).Where(m => m.Name.StartsWith("Register")))
        {
            if (method.ReturnType != typeof(string)) continue;
            var stub = method.Name switch
            {
                "RegisterAction" when method.GetParameters()[0].ParameterType == typeof(Type) => "Register",
                "RegisterPlayerHandler" => "Handler",
                _ => "Installed"
            };
            Patch(method, typeof(Stubs), stub);
        }
        foreach(var name in new[]{"IsHost","InSession"})
            Patch(AccessTools.PropertyGetter(Api, name), typeof(NativeCastChecks), name=="IsHost"?"IsHost":"Session");
        Patch(AccessTools.Method(Api, "CanControl"), typeof(NativeCastChecks), "Permission");
        Patch(AccessTools.Method(Api, "RequestAction"), typeof(NativeCastChecks), "SendNative");
        Patch(AccessTools.Method(Api, "SendToAll", new[]{typeof(string),typeof(string)}), typeof(VisualChecks), "Capture");
        pack = (ModContentPack)RuntimeHelpers.GetUninitializedObject(typeof(ModContentPack));
        AccessTools.Field(typeof(ModContentPack),"packageIdPlayerFacingInt").SetValue(pack,"jellycreative.amanaodyssey");
        var assemblies = AccessTools.Field(typeof(ModContentPack),"assemblies");
        var handler = RuntimeHelpers.GetUninitializedObject(assemblies.FieldType);
        AccessTools.Field(handler.GetType(),"loadedAssemblies").SetValue(handler,new List<Assembly>{mana});
        assemblies.SetValue(pack,handler);
        try { RuntimeHelpers.RunClassConstructor(official.GetType("ManaOdysseyMultiplayer.SpellOrders", true).TypeHandle); }
        finally { pack = null; }
    }

    internal static List<ModContentPack> Mods() => pack == null ? new() : new() { pack };
}

internal static partial class NativeCastChecks
{
    // ActionStatus is defined independently in each API version.
    private static bool SendNative(string __0, int __1, object[] __2, Delegate __3)
        => Send(__0, __1, __2, __3 == null ? null : (status, result, reason) =>
            __3.DynamicInvoke(Enum.ToObject(__3.GetType().GetGenericArguments()[0], (int)status), result, reason));
}
