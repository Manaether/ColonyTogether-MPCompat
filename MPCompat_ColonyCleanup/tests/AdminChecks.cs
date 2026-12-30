using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

internal static class AdminChecks
{
    private static string scratch;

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

        bool InAction(int sender, int player)
        {
            ConstructorInfo operation = Ct("ModActionContext").GetConstructors(AccessTools.all).Single();
            object context = operation.Invoke(new object[] { sender, sender == 0, 0, "test", "test-1", null });
            using var scope = (IDisposable)AccessTools.Method(Ct("ModActions"), "Enter").Invoke(null, new[] { context });
            return Allowed(player);
        }

        check(!Allowed(0), "host slot without native action context denied");
        check(InAction(0, 0), "listen host allowed in its native action");
        check(InAction(1, 1), "connected native Super admin allowed");
        check(InAction(2, 2), "connected full CT admin can clear an abandoned marker");
        check(!InAction(3, 3), "unprivileged player denied");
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

        void LocalView(int id, string rights, bool spectator = false, bool connected = true)
        {
            Type rowType = Ct("LobbyPlayer");
            ConstructorInfo rowConstructor = rowType.GetConstructors().Single();
            object row = rowConstructor.Invoke(new object[]
            {
                id, "Probe", 0, true, id == 0, 0, spectator, false, 0, true, 0, "", -1, Rights(rights), connected, ""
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

        SetStatic("SessionRuntime", "<Lobby>k__BackingField", null);
        check(!InAction(1, 1), "missing live host lobby denies action");
        bind.Invoke(null, new object[] { null });
        check(!Shown() && !InAction(1, 1), "missing core bindings fail closed");
    }
}
