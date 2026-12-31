using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using RimworldMultiplayer.Api;
using Verse;

namespace MPCompat_ColonyCleanup;

internal static class AdminAccess
{
    private static ColonyTogetherBindings bindings;

    internal static bool Bind(Assembly core)
    {
        bindings = null;
        if (core == null)
            return false;

        try
        {
            bindings = new ColonyTogetherBindings(core);
            return true;
        }
        catch (Exception error)
        {
            Log.Warning("[Colony Cleanup] ColonyTogether admin permissions unavailable: " + error.GetType().Name);
            return false;
        }
    }

    internal static bool ShowButton() => Visible(null);
    internal static bool ShowCamp(int faction) => Visible(faction);

    private static bool Visible(int? campFaction)
    {
        var current = bindings;
        if (current == null || !Multiplayer.Available || !Multiplayer.InSession)
            return false;

        try
        {
            object view = current.LobbyView.GetValue(null);
            if (view == null || current.ViewPlayers.GetValue(view) is not IEnumerable players)
                return false;

            int local = (int)current.ViewYou.GetValue(view);
            foreach (object row in players)
            {
                if (row != null && (int)current.RowId.GetValue(row) == local)
                    return (bool)current.RowConnected.GetValue(row)
                        && !(bool)current.RowSpectator.GetValue(row)
                        && (current.IsAdministrator(current.RowRights.GetValue(row)) ||
                            (campFaction is int owner && RetiredSettlement.OwnsCamp(owner,
                                (int)current.RowColony.GetValue(row), null)));
            }
        }
        catch (Exception)
        {
            return false;
        }

        return false;
    }

    internal static bool Authorized(int player) => Permitted(player, null);
    internal static bool CanClearCamp(int player, int faction) => Permitted(player, faction);

    private static bool Permitted(int player, int? campFaction)
    {
        var current = bindings;
        if (current == null || player < 0 || !Multiplayer.Available || !Multiplayer.InSession || !Multiplayer.IsHost)
            return false;

        try
        {
            // CurrentPlayer can fall back to the host outside a native action. The scope carries
            // the authenticated authority member for this particular request.
            object action = current.CurrentAction.GetValue(null);
            if (action == null || !(bool)current.ActionActive.GetValue(action)
                || (int)current.ActionPlayer.GetValue(action) != player)
                return false;

            object authority = current.Authority.GetValue(null);
            object lobby = current.Lobby.GetValue(null);
            if (authority == null || lobby == null || (string)current.LobbyStage.GetValue(lobby) != "playing")
                return false;

            var arguments = new object[] { player };
            object entry = current.LobbyEntry.Invoke(lobby, arguments);
            if (entry == null || (bool)current.EntrySpectator.GetValue(entry)
                || !(bool)current.EntryInGame.GetValue(entry))
                return false;

            bool host = (bool)current.ActionHost.GetValue(action);
            if (host != (bool)current.EntryHost.GetValue(entry)
                || (!host && current.PeerOf.Invoke(authority, arguments) == null))
                return false;

            return current.IsAdministrator(current.RightsOf.Invoke(null, new[] { entry })) ||
                (campFaction is int owner && RetiredSettlement.OwnsCamp(owner, 0, player));
        }
        catch (Exception)
        {
            return false;
        }
    }

    private sealed class ColonyTogetherBindings
    {
        internal readonly FieldInfo LobbyView;
        internal readonly PropertyInfo ViewYou;
        internal readonly PropertyInfo ViewPlayers;
        internal readonly PropertyInfo RowId;
        internal readonly PropertyInfo RowConnected;
        internal readonly PropertyInfo RowSpectator;
        internal readonly PropertyInfo RowRights;
        internal readonly PropertyInfo RowColony;
        internal readonly FieldInfo Authority;
        internal readonly PropertyInfo Lobby;
        internal readonly FieldInfo LobbyStage;
        internal readonly MethodInfo LobbyEntry;
        internal readonly FieldInfo EntryHost;
        internal readonly FieldInfo EntrySpectator;
        internal readonly FieldInfo EntryInGame;
        internal readonly MethodInfo PeerOf;
        internal readonly MethodInfo RightsOf;
        internal readonly PropertyInfo CurrentAction;
        internal readonly FieldInfo ActionActive;
        internal readonly PropertyInfo ActionPlayer;
        internal readonly PropertyInfo ActionHost;
        private readonly Enum super, all;

        internal ColonyTogetherBindings(Assembly core)
        {
            Type Ct(string name) => core.GetType("ColonyTogether." + name, throwOnError: true);
            FieldInfo Field(Type type, string name) =>
                AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name);
            PropertyInfo Property(Type type, string name) =>
                AccessTools.Property(type, name) ?? throw new MissingMemberException(type.FullName, name);
            MethodInfo Method(Type type, string name, Type parameter) =>
                AccessTools.Method(type, name, new[] { parameter }) ?? throw new MissingMethodException(type.FullName, name);

            Type runtime = Ct("SessionRuntime");
            Type view = Ct("LobbyState");
            Type row = Ct("LobbyPlayer");
            Type lobby = Ct("SessionLobby");
            Type entry = Ct("SessionLobby+Entry");
            Type action = Ct("ModActionContext");

            LobbyView = Field(runtime, "LobbyView");
            ViewYou = Property(view, "You");
            ViewPlayers = Property(view, "Players");
            RowId = Property(row, "Id");
            RowConnected = Property(row, "Connected");
            RowSpectator = Property(row, "Spectator");
            RowRights = Property(row, "Rights");
            RowColony = Property(row, "Colony");
            Authority = Field(Ct("Bridge"), "Host");
            Lobby = Property(runtime, "Lobby");
            LobbyStage = Field(lobby, "Stage");
            LobbyEntry = Method(lobby, "ById", typeof(int));
            EntryHost = Field(entry, "Host");
            EntrySpectator = Field(entry, "Spectator");
            EntryInGame = Field(entry, "InGame");
            PeerOf = Method(Ct("Authority"), "PeerOf", typeof(int));
            RightsOf = Method(lobby, "RightsOf", entry);
            CurrentAction = Property(Ct("ModActions"), "Current");
            ActionActive = Field(action, "Active");
            ActionPlayer = Property(action, "PlayerSlot");
            ActionHost = Property(action, "IsHost");
            super = (Enum)Enum.Parse(Ct("AdminRight"), "Super");
            all = (Enum)Enum.Parse(Ct("AdminRight"), "All");
        }

        internal bool IsAdministrator(object value) => value is Enum rights && (rights.HasFlag(super) || rights.HasFlag(all));
    }
}
