using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_TechAdvancing
{
    // TA emits this pair on every WorldCompSaveHandler.ExposeData call, including
    // saves. Leave both ExposeData and FlushCfg intact, even on repeated snapshots.
    internal static class SerializationLog
    {
        private sealed class Seen { internal int flags; }
        private static readonly ConditionalWeakTable<Game, Seen> games = new();
        private static object information;

        internal static void Install(Harmony harmony, Assembly ta)
        {
            try
            {
                var level = ta.GetType("TechAdvancing.Errorlevel", true);
                var output = ta.GetType("TechAdvancing.LogOutput", true);
                var write = output.GetMethod("WriteLogMessage", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { level, typeof(string) }, null);
                if (write?.ReturnType != typeof(void)) throw new MissingMethodException(output.FullName, "WriteLogMessage");
                information = Enum.Parse(level, "Information");
                harmony.Patch(write, prefix: new HarmonyMethod(typeof(SerializationLog), nameof(Allow)));
            }
            catch (Exception e)
            {
                // Optional logging integration must never disable colony research.
                Log.Warning("[MPCompat_TechAdvancing] Repeated serialization messages retained: " + e.GetBaseException().Message);
            }
        }

        private static bool Allow(object __0, string __1)
        {
            int flag = __1 switch
            {
                "Loading finished." => 1,
                "Flushing old Research Manager values." => 2,
                _ => 0
            };
            if (flag == 0 || !Equals(__0, information) || !Multiplayer.InSession || Current.Game is not Game game)
                return true;
            var seen = games.GetValue(game, _ => new Seen());
            return (Interlocked.Or(ref seen.flags, flag) & flag) == 0;
        }
    }
}
