using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

internal static class AdminChecks
{
    private static string scratch;
    private static object ownership;
    private static bool Registry(ref object __result) { __result = ownership; return false; }

    private static bool SandboxSaveData(ref string __result)
    {
        __result = scratch;
        return false;
    }

    internal static void Run(Assembly core, Action<bool, string> check)
    {
        var sandbox = new Harmony("isolated.colonycleanup.adminpaths");
        scratch = Directory.CreateTempSubdirectory("colony-cleanup-admin-").FullName;
        sandbox.Patch(AccessTools.PropertyGetter(typeof(Verse.GenFilePaths), "SaveDataFolderPath"),
            prefix: new HarmonyMethod(typeof(AdminChecks), nameof(SandboxSaveData)));

        Type access = Assembly.Load("MPCompat_ColonyCleanup").GetType("MPCompat_ColonyCleanup.AdminAccess");
        check(access != null, "cleanup admin guard is present");
        if (access == null)
            return;

        MethodInfo bind = AccessTools.Method(access, "Bind");
        MethodInfo show = AccessTools.Method(access, "ShowButton");
        MethodInfo authorized = AccessTools.Method(access, "Authorized");
        bind.Invoke(null, new object[] { core });

        Type Ct(string type) => core.GetType("ColonyTogether." + type, true);
        object New(string type) => Activator.CreateInstance(Ct(type), nonPublic: true);
        object Allocate(string type) => RuntimeHelpers.GetUninitializedObject(Ct(type));
        void Set(object target, string field, object value) => AccessTools.Field(target.GetType(), field).SetValue(target, value);
        void SetStatic(string type, string field, object value) => AccessTools.Field(Ct(type), field).SetValue(null, value);
        void SetProperty(object target, string property, object value) =>
            AccessTools.Property(target.GetType(), property).SetValue(target, value);
        object Rights(string name) => Enum.Parse(Ct("AdminRight"), name);
        IList NewList(Type elementType) => (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType));
        bool Allowed(int player) => (bool)authorized.Invoke(null, new object[] { player });
        bool Shown() => (bool)show.Invoke(null, null);

        object lobby = Allocate("SessionLobby");
        object host = Allocate("Authority");
        object hostEntry = New("SessionLobby+Entry");
        object superEntry = New("SessionLobby+Entry");
        object regularEntry = New("SessionLobby+Entry");
        object noRightsEntry = New("SessionLobby+Entry");

        Set(hostEntry, "Host", true);
        Set(hostEntry, "InGame", true);
        Set(superEntry, "Id", 1);
        Set(superEntry, "Identity", "cleanup-probe-super");
        Set(superEntry, "InGame", true);
        Set(regularEntry, "Id", 2);
        Set(regularEntry, "Identity", "cleanup-probe-regular");
        Set(regularEntry, "InGame", true);
        Set(noRightsEntry, "Id", 3);
        Set(noRightsEntry, "Identity", "cleanup-probe-player");
        Set(noRightsEntry, "InGame", true);
        IList entries = NewList(hostEntry.GetType());
        foreach (object entry in new[] { hostEntry, superEntry, regularEntry, noRightsEntry })
            entries.Add(entry);
        Set(lobby, "entries", entries);
        Set(lobby, "Stage", "playing");
        SetStatic("SessionRuntime", "<Lobby>k__BackingField", lobby);
        SetStatic("Bridge", "Host", host);

        IList members = NewList(Ct("Member"));
        object superPeer = null;
        for (int id = 1; id <= 3; id++)
        {
            object member = Allocate("Member");
            object peer = Allocate("Peer");
            Set(member, "Id", id);
            Set(member, "Joined", true);
            Set(member, "Peer", peer);
            members.Add(member);
            if (id == 1)
                superPeer = peer;
        }
        Set(host, "members", members);

        object profile = New("PlayerProfile");
        IList admins = (IList)AccessTools.Property(Ct("PlayerProfile"), "Admins").GetValue(profile);
        object super = New("AdminRecord");
        SetProperty(super, "Identity", "cleanup-probe-super");
        SetProperty(super, "Rights", Rights("Super"));
        admins.Add(super);
        object regular = New("AdminRecord");
        SetProperty(regular, "Identity", "cleanup-probe-regular");
        SetProperty(regular, "Rights", Rights("All"));
        admins.Add(regular);
        SetStatic("PlayerProfile", "current", profile);

        bool InAction(int sender, int player, int? camp = null)
        {
            ConstructorInfo operation = Ct("ModActionContext").GetConstructors(AccessTools.all).Single();
            object context = operation.Invoke(new object[] { sender, sender == 0, 0, "test", "test-1", null });
            using var scope = (IDisposable)AccessTools.Method(Ct("ModActions"), "Enter").Invoke(null, new[] { context });
            return camp.HasValue ? MPCompat_ColonyCleanup.AdminAccess.CanClearCamp(player, camp.Value) : Allowed(player);
        }

        check(!Allowed(0), "host slot without native action context denied");
        check(InAction(0, 0), "listen host allowed in its native action");
        check(InAction(1, 1), "connected native Super admin allowed");
        check(InAction(2, 2), "connected full CT admin can clear an abandoned marker");
        check(!InAction(3, 3), "unprivileged player denied");
        MPCompat_ColonyCleanup.RetiredSettlement.Bind(core);
        foreach (var prop in new[] { "Data", "Rules" })
            sandbox.Patch(AccessTools.PropertyGetter(Ct("OwnershipContext"), prop),
                prefix: new HarmonyMethod(typeof(AdminChecks), nameof(Registry)));
        ownership = New("SettlementData");
        var groups = (Dictionary<int, int>)AccessTools.Field(ownership.GetType(), "Members").GetValue(ownership);
        var sites = (IList)AccessTools.Field(ownership.GetType(), "Sites").GetValue(ownership);
        var colony = New("SettlementRecord");
        Set(colony, "Id", 6); Set(colony, "FactionId", 23); Set(colony, "Founded", true);
        sites.Add(colony);
        check(!InAction(3, 3, 23), "unassigned player denied camp removal");
        groups[3] = 6;
        check(InAction(3, 3, 23) && !InAction(3, 3), "member may clear own camp only");
        check(!InAction(3, 3, 24) && !InAction(3, 1, 23), "foreign camp and spoofed sender denied");
        check(InAction(2, 2, 23), "full admin may clear another colony's camp");
        Set(noRightsEntry, "Spectator", true);
        check(!InAction(3, 3, 23), "spectating member denied");
        Set(noRightsEntry, "Spectator", false);
        Set(colony, "Retired", true);
        check(!InAction(3, 3, 23), "retired membership denied");
        Set(colony, "Retired", false);
        Set(colony, "Pending", true);
        check(!InAction(3, 3, 23), "pending colony cannot clear camps");
        Set(colony, "Pending", false);
        var shared = New("SettlementRecord");
        Set(shared, "Id", 8); Set(shared, "FactionId", 23); Set(shared, "Founded", true);
        sites.Add(shared);
        check(!InAction(3, 3, 23), "ambiguous faction cannot claim another colony's camp");
        sites.Remove(shared);
        groups[3] = 7; check(!InAction(3, 3, 23), "changed membership denied"); groups[3] = 6;
        check(!InAction(3, 0) && !InAction(3, 1), "authenticated action slot prevents spoofed host and admin");
        check(!InAction(99, 99), "unknown authenticated slot denied");
        Set(hostEntry, "Spectator", true);
        check(!InAction(0, 0) && InAction(1, 1), "dedicated spectator excluded while remote Super admin allowed");
        Set(superEntry, "Spectator", true);
        check(!InAction(1, 1), "spectating Super admin denied");
        Set(superEntry, "Spectator", false);
        Set(superPeer, "Closed", true);
        check(!InAction(1, 1), "disconnected Super admin denied despite lobby registration");
        Set(superPeer, "Closed", false);
        SetProperty(super, "Rights", Rights("None"));
        check(!InAction(1, 1), "revoked rights denied on next host authorization");

        void LocalView(int id, string rights, bool spectator = false, bool connected = true, int group = 0)
        {
            Type rowType = Ct("LobbyPlayer");
            ConstructorInfo rowConstructor = rowType.GetConstructors().Single();
            object row = rowConstructor.Invoke(new object[]
            {
                id, "Probe", 0, true, id == 0, 0, spectator, false, 0, true, group, "", -1, Rights(rights), connected, ""
            });
            Array rows = Array.CreateInstance(rowType, 1);
            rows.SetValue(row, 0);
            ConstructorInfo viewConstructor = Ct("LobbyState").GetConstructors().Single();
            SetStatic("SessionRuntime", "LobbyView", viewConstructor.Invoke(new object[]
            {
                1L, id, null, rows, null, null, false, null, null, null
            }));
        }

        check(!Shown(), "missing local lobby data hides button");
        LocalView(0, "Super");
        check(Shown(), "listen host sees button");
        LocalView(1, "Super");
        check(Shown(), "remote Super admin sees button");
        LocalView(1, "Super", spectator: true);
        check(!Shown(), "spectator does not see button");
        LocalView(1, "Super", connected: false);
        check(!Shown(), "disconnected admin does not see button");
        LocalView(2, "All");
        check(Shown(), "full admin sees button");
        LocalView(2, "Speed");
        check(!Shown(), "a single unrelated permission does not show the button");
        LocalView(3, "None");
        check(!Shown(), "ordinary player has no button");
        LocalView(3, "None", group: 6);
        check(MPCompat_ColonyCleanup.AdminAccess.ShowCamp(23) && !MPCompat_ColonyCleanup.AdminAccess.ShowCamp(24)
              && !Shown(), "members see only their own camp action");

        SetStatic("SessionRuntime", "<Lobby>k__BackingField", null);
        check(!InAction(1, 1), "missing live host lobby denies action");
        bind.Invoke(null, new object[] { null });
        check(!Shown() && !InAction(1, 1), "missing core bindings fail closed");
    }
}
