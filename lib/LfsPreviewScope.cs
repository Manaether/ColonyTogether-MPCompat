using System.Runtime.CompilerServices;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat.Shared;

internal readonly record struct LfsPreviewScope(object GameToken, int Slot, int Colony)
{
    // The token is retained by pending edits without keeping its game alive.
    private static readonly ConditionalWeakTable<Game, object> GameTokens = new();

    internal static LfsPreviewScope? Capture()
    {
        if (Current.Game is not Game game || Scribe.mode != LoadSaveMode.Inactive ||
            !Multiplayer.InSession || Multiplayer.IsHost)
            return null;

        int slot = Multiplayer.LocalPlayer;
        var player = Multiplayer.Player(slot);
        return player != null && player.Connected && !player.IsSpectator && player.Colony >= 0
            ? new LfsPreviewScope(GameTokens.GetValue(game, _ => new object()), slot, player.Colony)
            : null;
    }

    internal bool IsCurrent() =>
        Current.Game is Game game && GameTokens.TryGetValue(game, out var token) &&
        ReferenceEquals(GameToken, token) && this == Capture();
}
