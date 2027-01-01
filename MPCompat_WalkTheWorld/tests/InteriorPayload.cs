using Verse;

// Mimic VIF's optional payload query without loading an interior map in the host probe.
namespace MPCompat_VehicleInteriorFramework;
internal static class Payload
{
    internal static bool Overweight;
    internal static bool CanDepart(Pawn pawn) => !Overweight;
}
