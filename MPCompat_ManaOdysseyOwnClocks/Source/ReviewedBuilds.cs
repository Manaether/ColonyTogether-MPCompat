using System;
using System.Linq;
using System.Reflection;

namespace MPCompat_ManaOdysseyOwnClocks;

// Internal CT bindings are reviewed per binary, independently of the public
// API version. Never pair a new native installer with an older host.
internal static class ReviewedBuilds
{
    internal static readonly Guid Mana = new("ca784967-abe1-4e9d-83fb-dab8aff53e28");
    internal static readonly Guid Core63 = new("d7ff6516-be96-42a1-aa41-2d23a7f4eb62");
    internal static readonly Guid Core64 = new("756c567e-e714-4b13-820a-276642c1c53f");
    internal static readonly Guid Orders63 = new("b4628a27-5ab5-4f2c-8941-7c5b196620b5");
    internal static readonly Guid Orders64 = new("22c4a570-40d5-4aea-aebe-468bb3b4c372");

    internal static bool Matches(Guid host, Guid orders) =>
        (host == Core63 && orders == Orders63) || (host == Core64 && orders == Orders64);

    internal static Assembly Core()
    {
        var core = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a =>
            a.GetName().Name == "ColonyTogether.Prototype");
        var id = core?.ManifestModule.ModuleVersionId;
        return id == Core63 || id == Core64 ? core : null;
    }
}
