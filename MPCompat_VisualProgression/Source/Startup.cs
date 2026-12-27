using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_VisualProgression
{
    [StaticConstructorOnStartup]
    public static class Startup
    {
        static Startup()
        {
            if (!Multiplayer.Available) return;
            var target = AccessTools.TypeByName("VisualProgression.CompAgeLook");
            if (target == null) return;
            try
            {
                if (Multiplayer.Supports(nameof(Multiplayer.RegisterLocalStaticField)))
                    foreach (var field in new[] { nameof(ProductionIsolation.MakingProducts), nameof(ProductionIsolation.NotFromABody),
                        nameof(ProductionIsolation.SurgeryPatientFaction), nameof(ProductionIsolation.ItemsBeingMade), nameof(ProductionIsolation.Implants) })
                        Multiplayer.RegisterLocalStaticField(typeof(ProductionIsolation), field);
                int count = ProductionIsolation.Install(target.Assembly);
                Log.Message("[MPCompat_VisualProgression] Per-thread production markers installed (" + count + " methods).");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_VisualProgression] Production hooks not installed: " + ex.Message);
            }

            try
            {
                if (TechLook.Install(target.Assembly))
                    Log.Message("[MPCompat_VisualProgression] Scoped-tech look selection installed.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_VisualProgression] Scoped-tech hooks not installed: " + ex.Message);
            }

            try
            {
                if (CatalogLook.Install(target.Assembly))
                    Log.Message("[MPCompat_VisualProgression] Screen-colony catalog look installed.");
            }
            catch (Exception ex)
            {
                Log.Warning("[MPCompat_VisualProgression] Catalog hooks not installed: " + ex.Message);
            }
        }
    }

    // Only the shared UI catalog is changed here. Individual StyleDef on a Thing
    // stays the host-created, serialized style; never restyle a transferred item.
    public static class CatalogLook
    {
        public const string HarmonyId = "mpcompat.visualprogression.catalog";
        private static Func<Faction> screenFaction;
        private static Func<bool> inWorker;
        private static long nextUiRefresh;
        internal static Action<TechLevel> ApplyFor { get; private set; }

        public static bool Bind(Assembly visual)
        {
            var ct = AccessTools.TypeByName("ColonyTogether.ColonyFactions");
            var workers = AccessTools.TypeByName("ColonyTogether.MapThreadsProbe");
            var screen = ct == null ? null : AccessTools.PropertyGetter(ct, "ScreenOwn");
            var worker = workers == null ? null : AccessTools.PropertyGetter(workers, "InWorker");
            var looks = visual.GetType("VisualProgression.AgeTypeLooks");
            var apply = looks == null ? null : AccessTools.Method(looks, "ApplyFor", new[] {typeof(TechLevel)});
            if (screen == null || worker == null || apply == null ||
                !screen.IsStatic || screen.ReturnType != typeof(Faction) ||
                !worker.IsStatic || worker.ReturnType != typeof(bool) || !apply.IsStatic || apply.ReturnType != typeof(void))
                return false;
            screenFaction = (Func<Faction>)screen.CreateDelegate(typeof(Func<Faction>));
            inWorker = (Func<bool>)worker.CreateDelegate(typeof(Func<bool>));
            // Reflection invocation passes through the detour even if this method
            // was bound before Harmony emitted its replacement.
            ApplyFor = age => apply.Invoke(null, new object[] {age});
            return true;
        }

        public static bool Install(Assembly visual)
        {
            if (!Bind(visual)) return false;
            var update = AccessTools.Method(typeof(Game), "UpdatePlay", Type.EmptyTypes);
            if (update == null) { ApplyFor=null; return false; }
            var apply = AccessTools.Method(visual.GetType("VisualProgression.AgeTypeLooks"), "ApplyFor", new[] {typeof(TechLevel)});
            var harmony = new Harmony(HarmonyId);
            try
            {
                if (Multiplayer.Supports(nameof(Multiplayer.RegisterLocalStaticField)))
                    Multiplayer.RegisterLocalStaticField(typeof(CatalogLook), nameof(nextUiRefresh));
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(CatalogLook), nameof(ScreenOnly)) { priority = Priority.First });
                harmony.Patch(update, postfix: new HarmonyMethod(typeof(CatalogLook), nameof(UpdatePlayPostfix)));
                return true;
            }
            catch
            {
                ApplyFor = null;
                harmony.UnpatchAll(HarmonyId);
                throw;
            }
        }

        public static bool ResolveAge(bool inSession, bool worker, Faction own, ref TechLevel age)
        {
            if (!inSession) return true;
            // Do not write global Def labels/icons or Unity resources on map workers.
            // If CT hasn't assigned a local colony yet, leave the prior catalog alone.
            if (worker || own?.def == null) return false;
            var ownAge = TechLook.EffectiveLevel(own);
            if (ownAge == TechLevel.Undefined) return false;
            age = ownAge;
            return true;
        }

        private static bool ScreenOnly(ref TechLevel __0)
        {
            if (!Multiplayer.InSession) return true;
            if (inWorker() || !UnityData.IsInMainThread) return false;
            return ResolveAge(true, false, screenFaction(), ref __0);
        }

        internal static void Refresh()
        {
            if (ApplyFor == null || !Multiplayer.InSession || inWorker() || !UnityData.IsInMainThread) return;
            var age = TechLevel.Undefined;
            if (ResolveAge(true, false, screenFaction(), ref age)) ApplyFor(age);
        }

        // Guests need an independent UI refresh even while simulation ticks are held,
        // or when the upstream event hook has fired only on the host. VP itself
        // short-circuits the stable age; this does not change item data.
        private static void UpdatePlayPostfix()
        {
            if (Current.ProgramState != ProgramState.Playing ||
                Scribe.mode != LoadSaveMode.Inactive || !Multiplayer.InSession) return;
            long time=Environment.TickCount64;
            if (time<nextUiRefresh) return;
            nextUiRefresh=time+1000;
            try { Refresh(); }
            catch(Exception ex) { Log.WarningOnce("[MPCompat_VisualProgression] Screen catalog refresh failed: "+ex.Message,1644197381); }
        }
    }
}
