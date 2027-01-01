using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimworldMultiplayer.Api;
using Verse;

[assembly: InternalsVisibleTo("Probe")]
[assembly: AssemblyVersion("1.1.1.0")]

namespace MPCompat_LfsNotifications;

internal static class QuestLetters
{
    private const int Version = 1;
    private static string action;
    private static MethodInfo data, inStackFor;
    private static Func<int, bool> listed;
    private static readonly ConditionalWeakTable<Window, Watch> watches = new();

    internal static bool Install(Harmony harmony)
    {
        var ct = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ColonyTogether.Prototype");
        if (Multiplayer.HostApiVersion != 12 || ct?.ManifestModule.ModuleVersionId !=
            new Guid("756c567e-e714-4b13-820a-276642c1c53f"))
            return false;

        var watcher = ct.GetType("ColonyTogether.AnsweredLetterWindows", true);
        listed = AccessTools.DeclaredMethod(watcher, "Listed", new[] { typeof(int) }).CreateDelegate<Func<int, bool>>();
        data = AccessTools.PropertyGetter(ct.GetType("ColonyTogether.OwnershipContext", true), "Data");
        inStackFor = AccessTools.DeclaredMethod(ct.GetType("ColonyTogether.AllyAlerts", true), "InStackFor",
            new[] { data.ReturnType, typeof(int), typeof(Letter) });
        if (inStackFor == null) return false;

        action = Multiplayer.RegisterAction(typeof(QuestLetters), nameof(Available), Version, ActionPolicy.CancelNullArguments);
        if (string.IsNullOrEmpty(action) || action.StartsWith("refused|", StringComparison.Ordinal)) return false;

        harmony.Patch(AccessTools.DeclaredMethod(watcher, "Check"),
            transpiler: new HarmonyMethod(typeof(QuestLetters), nameof(WithWindow)));
        harmony.Patch(AccessTools.DeclaredMethod(watcher, "Opened"),
            postfix: new HarmonyMethod(typeof(QuestLetters), nameof(Opened)));
        return true;
    }

    // Only the watchdog's lookup can wait for confirmation. CT still decides which
    // actionable dialogs to track, how to submit choices and when to close them.
    private static IEnumerable<CodeInstruction> WithWindow(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var code = instructions.ToList();
        var call = code.Single(i => i.Calls(listed.Method));
        var window = original.GetMethodBody().LocalVariables.Single(v => v.LocalType == typeof(Window));
        code.Insert(code.IndexOf(call), CodeInstruction.LoadLocal(window.LocalIndex).MoveLabelsFrom(call));
        call.operand = AccessTools.DeclaredMethod(typeof(QuestLetters), nameof(StillListed));
        return code;
    }

    private sealed class Watch(int id, int questId, int slot, int colony)
    {
        private readonly Game game = Current.Game;
        private readonly CheckState state = new();
        private bool retired;

        internal bool Keep(int letter, bool present)
        {
            // Listed only checks the numeric letter ID. A replicated copy can
            // outlive the controller who opened it. CT allows a one-second
            // grace period before closing, so invalidate the whole opening.
            if (retired) return false;
            if (id != letter || game != Current.Game || !Multiplayer.InSession || Multiplayer.IsHost ||
                Multiplayer.LocalPlayer != slot || Multiplayer.Player(slot) is not { Connected: true, IsSpectator: false } peer ||
                peer.Colony != colony)
            {
                retired = true;
                state.Reset();
                return false;
            }
            if (present)
            {
                state.Reset();
                return true;
            }
            return state.Keep(Environment.TickCount64 / 1000d, Request);
        }

        private void Request(Action<bool?> reply)
        {
            Multiplayer.RequestAction(action, Version, new object[] { id, questId }, (status, result, reason) =>
            {
                if (status != ActionStatus.Pending)
                    reply(status == ActionStatus.Completed && result is bool ok ? ok : null);
            });
        }
    }

    private static void Opened(Window __0, Letter __1)
    {
        if (__0 is not Dialog_NodeTree || __1 is not ChoiceLetter { quest: { } quest } ||
            __1 is NewQuestLetter || !Multiplayer.InSession || Multiplayer.IsHost) return;
        int slot = Multiplayer.LocalPlayer;
        var player = Multiplayer.Player(slot);
        if (player is { Connected: true, IsSpectator: false, Colony: > 0 })
            watches.AddOrUpdate(__0, new Watch(__1.ID, quest.id, slot, player.Colony));
    }

    private static bool StillListed(int id, Window window)
    {
        bool present = listed(id);
        return watches.TryGetValue(window, out var watch) ? watch.Keep(id, present) : present;
    }

    // The sender is supplied by CT. Never trust a client-supplied colony or an archived copy.
    internal static bool Available(int id, int questId)
    {
        if (!Multiplayer.InSession || !Multiplayer.IsHost || id <= 0 || questId < 0) return false;
        int sender = Multiplayer.CurrentPlayer;
        if (Multiplayer.Player(sender) is not { Connected: true, IsSpectator: false, Colony: > 0 }) return false;
        var roster = data.Invoke(null, null);
        return roster != null && Matches(Find.LetterStack.LettersListForReading, id, questId,
            letter => inStackFor.Invoke(null, new object[] { roster, sender, letter }) is true);
    }

    internal static bool Matches(IEnumerable<Letter> stack, int id, int questId, Func<Letter, bool> visible)
    {
        ChoiceLetter match = null;
        foreach (var letter in stack)
        {
            if (letter.ID != id) continue;
            if (match != null || letter is not ChoiceLetter choice || choice is NewQuestLetter ||
                choice.quest?.id != questId) return false;
            match = choice;
        }
        return match != null && visible(match) && !match.TimeoutPassed && match.CanShowInLetterStack;
    }

    internal sealed class CheckState
    {
        private const double PollSeconds = 4;
        private const double RequestTimeoutSeconds = 30;
        private int generation;
        private bool waiting, denied, retry;
        private double issued;

        internal void Reset()
        {
            if (waiting) ++generation;
            waiting = denied = retry = false;
            issued = 0;
        }

        internal bool Keep(double now, Action<Action<bool?>> request)
        {
            if (denied) return false;
            if (issued > 0 && now - issued < (waiting ? RequestTimeoutSeconds : PollSeconds)) return true;
            if (waiting)
            {
                waiting = false;
                denied = true;
                return false;
            }

            // At most one outstanding request. A reply is valid only for this gap.
            int token = ++generation;
            waiting = true;
            issued = now;
            void Reply(bool? ok)
            {
                if (!waiting || generation != token) return;
                waiting = false;
                // Only a completed negative answer means the host rejected the letter.
                // Allow one retry for a transport error, then resume native closure.
                denied = ok == false || (!ok.HasValue && retry);
                retry = !ok.HasValue;
            }
            try { request(Reply); }
            catch (Exception) { Reply(null); }
            return !denied;
        }
    }
}
