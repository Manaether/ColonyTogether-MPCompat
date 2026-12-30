using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace MPCompat_WalkTheWorld;

// The request contains colonists only. Resolve live pairs from the host, never from client IDs
// or a reservation (Giddy-Up deliberately keeps reservations after dismounting).
internal sealed class MountedParty
{
    private static Func<Thing, bool> isMounted;
    private static MethodInfo dataOf, goMount;
    private static PropertyInfo mountOf, riderOf, reservedMount;
    private static object instant;
    private static bool unavailable;
    [ThreadStatic] private static MountedParty arriving;

    internal Pawn[] Riders { get; }
    internal Pawn[] Members { get; }
    private readonly Pawn[] mounts;

    private MountedParty(Pawn[] riders, Pawn[] animals)
    {
        Riders = riders;
        mounts = animals;
        Members = riders.Concat(animals.Where(p => p != null)).ToArray();
    }

    internal static void Install(Harmony harmony)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "GiddyUpCore");
        if (assembly == null) return;
        try
        {
            var storage = assembly.GetType("GiddyUp.StorageUtility", true);
            var utility = assembly.GetType("GiddyUp.MountUtility", true);
            var method = utility.GetNestedType("GiveJobMethod");
            instant = Enum.Parse(method, "Instant");
            isMounted = AccessTools.DeclaredMethod(storage, "IsMounted", new[] { typeof(Thing) })
                .CreateDelegate<Func<Thing, bool>>();
            dataOf = AccessTools.DeclaredMethod(storage, "GetExtendedPawnData", new[] { typeof(Pawn) });
            mountOf = dataOf.ReturnType.GetProperty("Mount");
            reservedMount = dataOf.ReturnType.GetProperty("ReservedMount");
            riderOf = dataOf.ReturnType.GetProperty("Rider");
            goMount = AccessTools.DeclaredMethod(utility, "GoMount", new[] {
                typeof(Pawn), typeof(Pawn), method, typeof(ThinkResult?), typeof(Job) });
            if (mountOf?.PropertyType != typeof(Pawn) || riderOf?.PropertyType != typeof(Pawn) || goMount == null)
                throw new MissingMemberException("Giddy-Up mount bindings changed.");

            // This helper normally remounts every caravan colonist from ReservedMount, even if
            // that animal is still at home. Only replace that behavior during our own entry.
            var arrival = assembly.GetType("GiddyUpCaravan.Harmony.Patch_CaravanEnterMapUtility", true);
            var auto = AccessTools.DeclaredMethod(arrival, "MountCaravanMounts", new[] { typeof(List<Pawn>) });
            harmony.Patch(auto, prefix: new HarmonyMethod(typeof(MountedParty), nameof(UseNativeMounts)));
            Log.Message("[MPCompat_WalkTheWorld] Giddy-Up mounted travel enabled.");
        }
        catch (Exception ex)
        {
            unavailable = true;
            Log.Warning("[MPCompat_WalkTheWorld] Cannot verify riding state: " + ex.GetBaseException().Message);
        }
    }

    private static Pawn Linked(Pawn pawn, PropertyInfo property) =>
        (Pawn)property.GetValue(dataOf.Invoke(null, new object[] { pawn }));

    private static bool Resolve(Pawn rider, Map origin, out Pawn animal)
    {
        animal = null;
        if (isMounted == null) return !unavailable;
        if (!isMounted(rider)) return true;
        if (unavailable) return false;
        animal = Linked(rider, mountOf);
        return animal != null && animal != rider && animal.thingIDNumber > 0 &&
            animal.Spawned && animal.Map == origin && animal.Faction == rider.Faction &&
            animal.RaceProps?.Animal == true && !animal.Dead && !animal.Downed &&
            animal.Position.AdjacentTo8WayOrInside(rider.Position) && Linked(animal, riderOf) == rider;
    }

    internal static MountedParty Capture(Pawn[] riders, Map origin)
    {
        var animals = new Pawn[riders.Length];
        var seen = new HashSet<int>(riders.Select(p => p.thingIDNumber));
        for (int i = 0; i < riders.Length; i++)
            if (!Resolve(riders[i], origin, out animals[i]) ||
                (animals[i] != null && !seen.Add(animals[i].thingIDNumber))) return null;
        return new MountedParty(riders, animals);
    }

    internal bool StillTogether(Map origin)
    {
        for (int i = 0; i < Riders.Length; i++)
            if (!Resolve(Riders[i], origin, out var animal) || animal != mounts[i]) return false;
        return true;
    }

    // WTW world entry keeps Giddy-Up's own caravan setting. Filter its helper's
    // argument only, never the game's shared list of passengers or other caravans.
    [ThreadStatic] private static Pawn[] worldEntry;

    internal static void EnterCaravan(Pawn[] members, Action transfer)
    {
        var previous = worldEntry;
        worldEntry = members;
        try { transfer(); }
        finally { worldEntry = previous; }
    }

    private static bool UseNativeMounts(ref List<Pawn> __0)
    {
        if (arriving != null && __0.Count == arriving.Members.Length && arriving.Members.All(__0.Contains))
            return false;
        if (worldEntry == null || __0.Count != worldEntry.Length || !worldEntry.All(__0.Contains)) return true;
        if (reservedMount?.PropertyType != typeof(Pawn)) return false;
        var used = new HashSet<Pawn>();
        var eligible = new List<Pawn>();
        foreach (var rider in __0)
        {
            if (rider.RaceProps?.Animal == true || !rider.Spawned || rider.Dead || rider.Downed) continue;
            var animal = Linked(rider, reservedMount);
            if (animal == null || animal == rider || !worldEntry.Contains(animal) || !animal.Spawned ||
                animal.Map != rider.Map || animal.Faction != rider.Faction || animal.RaceProps?.Animal != true ||
                animal.Dead || animal.Downed) continue;
            var current = Linked(animal, riderOf);
            if ((current == null || current == rider) && used.Add(animal)) eligible.Add(rider);
        }
        __0 = eligible;
        return true;
    }

    internal void Enter(Action transfer)
    {
        var previous = arriving;
        arriving = this;
        try { transfer(); }
        finally { arriving = previous; }
    }

    // Despawning ends the animal's mounted job. Rebuild only the pairs verified at departure,
    // after the full party actually spawned. A held or trading caravan must stay intact.
    internal bool Arrived(Map target, Faction faction)
    {
        if (target == null || !Members.All(p => p.Spawned && p.Map == target && p.Faction == faction)) return false;
        for (int i = 0; i < Riders.Length; i++)
        {
            var animal = mounts[i];
            var rider = Riders[i];
            if (animal == null || rider.Dead || rider.Downed || animal.Dead || animal.Downed) continue;
            try
            {
                var current = Linked(animal, riderOf);
                if ((current != null && current != rider) || (isMounted(rider) && Linked(rider, mountOf) != animal))
                    continue;
                goMount.Invoke(null, new[] { rider, animal, instant, null, null });
            }
            catch (Exception ex)
            {
                // Both are already on the destination map. Never replay a completed transfer.
                Log.Warning("[MPCompat_WalkTheWorld] Mount arrived but automatic remount failed: " +
                    ex.GetBaseException().Message);
            }
        }
        return true;
    }
}
