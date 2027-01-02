using AmongUs.GameOptions;
using static TheOtherRoles.Options.CustomOptionHolder;

namespace TheOtherRoles.Options;

public static class VanillaOptionIntegration
{
    private static byte[] mapIds = Array.Empty<byte>();
    private static string[] liMapGuids = Array.Empty<string>();

    public static readonly HashSet<int> IntegratedOptionIds =
    [
        14,  // numImpostors
        120, // mapOption
        121, // maxPlayers
        122, // playerSpeed
        123, // killCooldown
        124, // killDistance
        125, // crewLight
        126, // impostorLight
        213, // discussionTime
        214, // votingTime
        215, // emergencyCount
        216, // emergencyCooldown
        217, // anonymousVotes
        308, // commonTasks
        309, // shortTasks
        310, // longTasks
        311, // visualTasks
    ];

    public static string[] BuildMapChoices()
    {
        var mapList = new List<(string label, byte id, string liId)>
        {
            ("mapSkeld", 0, null),
            ("mapMira", 1, null),
            ("mapPolus", 2, null),
            ("mapDleks", 3, null),
            ("mapAirship", 4, null),
            ("mapFungle", 5, null)
        };

        if (SubmergedCompatibility.Loaded)
            mapList.Add(("Submerged", 6, null));

        if (LevelImposterCompatibility.Loaded)
        {
            foreach (var (id, name) in LevelImposterCompatibility.ListLocalMaps())
                mapList.Add(($"LI: {name}", LevelImposterCompatibility.LI_MAP_ID, id));
        }

        mapIds = mapList.Select(m => m.id).ToArray();
        liMapGuids = mapList.Select(m => m.liId).ToArray();
        return mapList.Select(m => m.label).ToArray();
    }

    public static int FindMapChoiceIndex(byte mapId)
    {
        for (int i = 0; i < mapIds.Length; i++)
        {
            if (mapIds[i] == mapId && (i >= liMapGuids.Length || liMapGuids[i] == null))
                return i;
        }
        return -1;
    }

    public static void InitKillDistances()
    {
        if (GameOptionsData.KillDistances == null || GameOptionsData.KillDistances.Length < 4)
            GameOptionsData.KillDistances = new Il2CppStructArray<float>(new[] { 1f, 1f, 1.8f, 2.5f });
    }

    public static void SyncMaxPlayersFromRoom()
    {
        if (GlobalPresetManager.IsApplying) return;
        if (maxPlayers == null || GameOptionsManager.Instance?.CurrentGameOptions == null) return;
        int roomMax = GameOptionsManager.Instance.CurrentGameOptions.MaxPlayers;
        if (roomMax <= 0) return;
        if (Math.Abs(maxPlayers.GetFloat() - roomMax) > 0.01f)
            ((FloatOptionItem)maxPlayers).SetValue(roomMax, broadcast: false, notify: false);
    }

    public static void ApplyMaxPlayers()
    {
        if (maxPlayers == null || GameOptionsManager.Instance?.CurrentGameOptions == null) return;
        try
        {
            int val = Mathf.Clamp(maxPlayers.GetInt(), 2, 255);
            SetMaxPlayersOn(GameOptionsManager.Instance.CurrentGameOptions, val);
            if (GameOptionsManager.Instance.GameHostOptions != null
                && !ReferenceEquals(GameOptionsManager.Instance.GameHostOptions, GameOptionsManager.Instance.CurrentGameOptions))
                SetMaxPlayersOn(GameOptionsManager.Instance.GameHostOptions, val);
            if (GameManager.Instance?.LogicOptions?.currentGameOptions != null
                && !ReferenceEquals(GameManager.Instance.LogicOptions.currentGameOptions, GameOptionsManager.Instance.CurrentGameOptions))
                SetMaxPlayersOn(GameManager.Instance.LogicOptions.currentGameOptions, val);
            if (GameStartManager.Instance != null)
                Traverse.Create(GameStartManager.Instance).Field<int>("LastPlayerCount").Value = -1;
        }
        catch (Exception e)
        {
            Warn($"ApplyMaxPlayers failed: {e.Message}");
        }
    }

    private static void SetMaxPlayersOn(IGameOptions opts, int val)
    {
        if (opts == null) return;
        opts.SetInt(Int32OptionNames.MaxPlayers, val);
        opts.SetBool(BoolOptionNames.IsDefaults, false);
    }

    public static void ApplyAll()
    {
        if (GameOptionsManager.Instance == null || mapOption == null || mapIds.Length == 0) return;
        IGameOptions opts = GameOptionsManager.Instance.CurrentGameOptions;
        if (opts == null) return;

        try
        {
            int idx = Mathf.Clamp(mapOption.GetSelection(), 0, mapIds.Length - 1);
            byte targetMapId = mapIds[idx];
            string liId = idx < liMapGuids.Length ? liMapGuids[idx] : null;

            if (liId != null && LevelImposterCompatibility.Loaded)
            {
                if (LevelImposterCompatibility.GetCurrentMapId() != liId || opts.MapId != targetMapId)
                    LevelImposterCompatibility.LoadMapById(liId, sync: AmongUsClient.Instance?.AmHost == true);
            }

            ApplyVanillaFieldsTo(opts, targetMapId);

            IGameOptions hostOpts = GameOptionsManager.Instance.GameHostOptions;
            if (hostOpts != null && !ReferenceEquals(hostOpts, opts))
                ApplyVanillaFieldsTo(hostOpts, targetMapId);

            IGameOptions logicOpts = GameManager.Instance?.LogicOptions?.currentGameOptions;
            if (logicOpts != null && !ReferenceEquals(logicOpts, opts) && !ReferenceEquals(logicOpts, hostOpts))
                ApplyVanillaFieldsTo(logicOpts, targetMapId);

            if (GameStartManager.Instance != null && PlayerControl.LocalPlayer != null)
            {
                var gsmTraverse = Traverse.Create(GameStartManager.Instance);
                gsmTraverse.Field<int>("LastPlayerCount").Value = -1;
            }
        }
        catch (Exception e)
        {
            Warn($"Apply vanilla options failed: {e.Message}");
        }
    }

    private static void ApplyVanillaFieldsTo(IGameOptions target, byte targetMapId)
    {
        if (target == null) return;
        target.SetByte(ByteOptionNames.MapId, targetMapId);
        target.SetInt(Int32OptionNames.NumImpostors, numImpostors.GetInt());
        target.SetFloat(FloatOptionNames.KillCooldown, killCooldown.GetFloat());
        ApplyKillDistance(target);
        target.SetFloat(FloatOptionNames.PlayerSpeedMod, playerSpeed.GetFloat());
        target.SetFloat(FloatOptionNames.CrewLightMod, crewLight.GetFloat());
        target.SetFloat(FloatOptionNames.ImpostorLightMod, impostorLight.GetFloat());
        target.SetInt(Int32OptionNames.DiscussionTime, discussionTime.GetInt());
        target.SetInt(Int32OptionNames.VotingTime, votingTime.GetInt());
        target.SetInt(Int32OptionNames.NumEmergencyMeetings, emergencyCount.GetInt());
        target.SetInt(Int32OptionNames.EmergencyCooldown, emergencyCooldown.GetInt());
        target.SetBool(BoolOptionNames.AnonymousVotes, anonymousVotes.GetBool());
        target.SetInt(Int32OptionNames.NumCommonTasks, commonTasks.GetInt());
        target.SetInt(Int32OptionNames.NumShortTasks, shortTasks.GetInt());
        target.SetInt(Int32OptionNames.NumLongTasks, longTasks.GetInt());
        target.SetBool(BoolOptionNames.VisualTasks, visualTasks.GetBool());
        target.SetBool(BoolOptionNames.IsDefaults, false);
    }

    private static void ApplyKillDistance(IGameOptions target)
    {
        if (target == null || killDistance == null) return;
        float dist = Mathf.Clamp(killDistance.GetFloat(), 0.5f, 3f);
        float[] defaults = { dist, 1f, 1.8f, 2.5f };
        var arr = new Il2CppStructArray<float>(4);
        for (int i = 0; i < 4; i++) arr[i] = defaults[i];
        GameOptionsData.KillDistances = arr;
        target.SetInt(Int32OptionNames.KillDistance, 0);
    }

    public static void DisableVanillaMenus(GameSettingMenu menu)
    {
        if (menu == null) return;
        if (menu.RegularGameSettings != null && menu.RegularGameSettings.activeSelf)
            menu.RegularGameSettings.SetActive(false);
        if (menu.RolesSettings != null && menu.RolesSettings.gameObject.activeSelf)
            menu.RolesSettings.gameObject.SetActive(false);
        if (menu.GameSettingsHightlight != null)
            menu.GameSettingsHightlight.enabled = false;
        if (menu.RolesSettingsHightlight != null)
            menu.RolesSettingsHightlight.enabled = false;

        var gameTab = GameObject.Find("GameTab");
        if (gameTab != null && gameTab.activeSelf) gameTab.SetActive(false);
        var roleTab = GameObject.Find("RoleTab");
        if (roleTab != null && roleTab.activeSelf) roleTab.SetActive(false);
    }
}

[HarmonyPatch(typeof(LogicOptions), nameof(LogicOptions.Deserialize))]
internal static class VanillaOptionsSyncSettingsPatch
{
    public static void Postfix()
    {
        VanillaOptionIntegration.SyncMaxPlayersFromRoom();
        VanillaOptionIntegration.ApplyAll();
    }
}

[HarmonyPatch(typeof(GameSettingMenu), nameof(GameSettingMenu.Update), new Type[0])]
internal static class VanillaOptionsGameSettingMenuUpdatePatch
{
    public static void Postfix(GameSettingMenu __instance)
    {
        VanillaOptionIntegration.DisableVanillaMenus(__instance);
        VanillaOptionIntegration.SyncMaxPlayersFromRoom();

        if (ModOption.GameMode != CustomGameModes.Classic && ModOption.GameMode != CustomGameModes.Anonymous) return;

        var root = __instance.RegularGameSettings != null
            ? __instance.RegularGameSettings.transform.parent
            : __instance.transform.parent;
        if (root == null) return;

        bool anyModMenuActive = false;
        foreach (var tab in EnumHelper.GetAllValues<CustomOptionType>())
        {
            var obj = root.Find(tab + "Tab");
            if (obj != null && obj.gameObject.activeSelf)
            {
                anyModMenuActive = true;
                break;
            }
        }

        if (!anyModMenuActive)
        {
            var generalObj = root.Find("GeneralTab");
            if (generalObj != null)
            {
                generalObj.gameObject.SetActive(true);
                if (__instance.GameSettingsHightlight != null) __instance.GameSettingsHightlight.enabled = true;
            }
        }
    }
}
