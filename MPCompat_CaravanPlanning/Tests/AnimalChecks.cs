using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

internal static class AnimalChecks
{
    // Keep the headless probe out of ModsConfig and the language database.
    private static bool Skip() => false;

    private static bool Translate(string __0, ref TaggedString __result)
    {
        __result = __0 switch
        {
            "FemaleAnimal" => "femelle", "MaleAnimal" => "mâle", "NoneLower" => "aucun", _ => __0
        };
        return false;
    }

    private static void ExistingMod(ref string __result) => __result += ", muffalo (femelle, 4)";

    internal static void Run(Action<bool, string> check)
    {
        var type = Assembly.Load("Aetherion.CaravanPlanning").GetType("Aetherion.CaravanPlanning.Accelerator");
        var label = AccessTools.PropertyGetter(typeof(TransferableOneWay), nameof(TransferableOneWay.Label));
        check(Harmony.GetPatchInfo(label)?.Postfixes.Any(p => p.owner == "probe.caravan") == true,
            "caravan animal details use the native one-way label");
        var h = new Harmony("probe.caravan.animals");
        object Call(string method, params object[] args) => AccessTools.Method(type, method).Invoke(null, args);
        var widget = (TransferableOneWayWidget)RuntimeHelpers.GetUninitializedObject(typeof(TransferableOneWayWidget));
        var animal = (Pawn)RuntimeHelpers.GetUninitializedObject(typeof(Pawn));
        var race = new RaceProperties { intelligence = Intelligence.Animal };
        var flesh = new FleshTypeDef { isOrganic = true };
        AccessTools.Field(typeof(RaceProperties), "fleshType").SetValue(race, flesh);
        animal.def = new ThingDef { race = race, label = "muffalo" };
        animal.Name = new NameSingle("Daisy");
        animal.gender = Gender.Female;
        animal.ageTracker = new Pawn_AgeTracker(animal);
        var ticks = AccessTools.Field(typeof(Pawn_AgeTracker), "ageBiologicalTicksInt");
        ticks.SetValue(animal.ageTracker, 4L * GenDate.TicksPerYear + 9 * GenDate.TicksPerDay);
        var entry = new TransferableOneWay { things = { animal } };
        var other = new TransferableOneWay { things = { animal } };
        try
        {
            h.Patch(AccessTools.PropertyGetter(typeof(RaceProperties), "IsAnomalyEntity"),
                prefix: new HarmonyMethod(typeof(AnimalChecks), nameof(Skip)));
            h.Patch(AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(AnimalChecks), nameof(Translate)));
            check(entry.Label == "Daisy", "other one-way dialogs keep the original label");
            object[] pass = { null, null };
            Call("Begin", pass);
            var current = AccessTools.Field(type, "current").GetValue(null);
            void EventForPass(EventType e) => AccessTools.Field(current.GetType(), "eventType").SetValue(current, e);
            EventForPass(EventType.Repaint);
            check(entry.Label == "Daisy", "search and sorting see the unmodified label");
            object[] row = { widget, entry, null };
            Call("StartRow", row);
            check(entry.Label == "Daisy, muffalo (femelle, 4)" && animal.LabelNoCount == "Daisy",
                "named animal shows species, localized sex and whole biological years only in the row");
            check(other.Label == "Daisy", "other transferables cannot inherit a row's details");
            string HoverLabel(Transferable item) => (string)Call("AnimalHoverLabel", item);
            check(HoverLabel(entry) == "Daisy, muffalo (femelle, 4)" && HoverLabel(other) == null,
                "clipped text has a full hover label for the same animal only");
            animal.Name = new NameSingle("Muffalo 1", true);
            animal.gender = Gender.Male;
            ticks.SetValue(animal.ageTracker, GenDate.TicksPerYear - 1L);
            check(entry.Label == "Muffalo 1 (mâle, 0)", "numbered animals avoid duplicate species and keep the original mod's year format");
            ticks.SetValue(animal.ageTracker, (long)GenDate.TicksPerYear);
            animal.gender = Gender.None;
            check(entry.Label == "Muffalo 1 (aucun, 1)", "genderless animals use the game label and age updates at the birthday");
            animal.Name = new NameSingle("Daisy");
            animal.gender = Gender.Female;
            ticks.SetValue(animal.ageTracker, 4L * GenDate.TicksPerYear);
            entry.things.Add(animal);
            check(entry.Label == "Daisy", "grouped rows never present one animal as the whole group");
            entry.things.RemoveAt(1);
            race.intelligence = Intelligence.Humanlike;
            check(entry.Label == "Daisy", "colonist rows unchanged");
            race.intelligence = Intelligence.Animal;
            flesh.isOrganic = false;
            check(entry.Label == "Daisy", "non-animal mech rows unchanged");
            flesh.isOrganic = true;
            EventForPass(EventType.MouseDown);
            check(entry.Label == "Daisy", "input events keep the original label");
            EventForPass(EventType.Repaint);
            h.Patch(label, postfix: new HarmonyMethod(typeof(AnimalChecks), nameof(ExistingMod)));
            check(entry.Label == "Daisy, muffalo (femelle, 4)", "another copy of the label feature does not double the suffix");
            h.Unpatch(label, HarmonyPatchType.Postfix, h.Id);
            Call("EndRow", row[2]);
            check(entry.Label == "Daisy" && HoverLabel(entry) == null, "ending a row removes its details and hover label");
            Call("End", pass[1]);
        }
        finally
        {
            h.UnpatchAll(h.Id);
        }
    }
}
