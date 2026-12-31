using AmongUs.GameOptions;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TheOtherRoles.Modules.UI;

namespace TheOtherRoles.Options;

public enum GlobalPresetMode
{
    Default = 0,
    AutoByPlayerCount = 1,
    EditSpecificCount = 2,
}

public sealed class GlobalModOptionEntry
{
    [JsonPropertyName("t")]
    public string Type { get; set; } = "";

    [JsonPropertyName("b")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? BoolVal { get; set; }

    [JsonPropertyName("f")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? FloatVal { get; set; }

    [JsonPropertyName("c")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ChoiceVal { get; set; }

    [JsonPropertyName("r")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> RolesVal { get; set; }

    public GlobalModOptionEntry Clone() => new()
    {
        Type = Type,
        BoolVal = BoolVal,
        FloatVal = FloatVal,
        ChoiceVal = ChoiceVal,
        RolesVal = RolesVal != null ? new List<string>(RolesVal) : null,
    };
}

public sealed class GlobalPresetSnapshot
{
    [JsonPropertyName("mod")]
    public Dictionary<int, GlobalModOptionEntry> ModOptions { get; set; } = new();

    [JsonPropertyName("vb")]
    public Dictionary<string, bool> VanillaBools { get; set; } = new();

    [JsonPropertyName("vy")]
    public Dictionary<string, byte> VanillaBytes { get; set; } = new();

    [JsonPropertyName("vi")]
    public Dictionary<string, int> VanillaInts { get; set; } = new();

    [JsonPropertyName("vf")]
    public Dictionary<string, float> VanillaFloats { get; set; } = new();

    public GlobalPresetSnapshot Clone()
    {
        var copy = new GlobalPresetSnapshot();
        if (ModOptions != null)
        {
            foreach (var kv in ModOptions)
                if (kv.Value != null) copy.ModOptions[kv.Key] = kv.Value.Clone();
        }
        if (VanillaBools != null)
            foreach (var kv in VanillaBools) copy.VanillaBools[kv.Key] = kv.Value;
        if (VanillaBytes != null)
            foreach (var kv in VanillaBytes) copy.VanillaBytes[kv.Key] = kv.Value;
        if (VanillaInts != null)
            foreach (var kv in VanillaInts) copy.VanillaInts[kv.Key] = kv.Value;
        if (VanillaFloats != null)
            foreach (var kv in VanillaFloats) copy.VanillaFloats[kv.Key] = kv.Value;
        return copy;
    }

    public bool IsEmpty =>
        (ModOptions == null || ModOptions.Count == 0)
        && (VanillaBools == null || VanillaBools.Count == 0)
        && (VanillaBytes == null || VanillaBytes.Count == 0)
        && (VanillaInts == null || VanillaInts.Count == 0)
        && (VanillaFloats == null || VanillaFloats.Count == 0);
}

public sealed class GlobalPresetFileData
{
    [JsonPropertyName("fmt")]
    public int Format { get; set; } = 1;

    [JsonPropertyName("ver")]
    public string ModVersion { get; set; } = "";

    [JsonPropertyName("mode")]
    public int Mode { get; set; } = 0;

    [JsonPropertyName("editCount")]
    public int EditPlayerCount { get; set; } = 10;

    [JsonPropertyName("slots")]
    public Dictionary<string, GlobalPresetSnapshot> Slots { get; set; } = new();
}

public sealed class GlobalPresetClipboardPayload
{
    [JsonPropertyName("fmt")]
    public int Format { get; set; } = 1;

    [JsonPropertyName("ver")]
    public string ModVersion { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "bundle";

    [JsonPropertyName("slots")]
    public Dictionary<string, GlobalPresetSnapshot> Slots { get; set; } = new();
}

public static class GlobalPresetManager
{
    public const int SlotDefault = 0;
    public const int MinPlayerCount = 1;
    public const int MaxPlayerCount = 15;
    public const string CodePrefix = "TOUGP1:";

    private static readonly ByteOptionNames[] TrackedVanillaBytes =
    [
        ByteOptionNames.MapId,
    ];

    private static readonly BoolOptionNames[] TrackedVanillaBools =
    [
        BoolOptionNames.ConfirmImpostor,
        BoolOptionNames.VisualTasks,
        BoolOptionNames.AnonymousVotes,
        BoolOptionNames.GhostsDoTasks,
    ];

    private static readonly Int32OptionNames[] TrackedVanillaInts =
    [
        Int32OptionNames.KillDistance,
        Int32OptionNames.NumCommonTasks,
        Int32OptionNames.NumLongTasks,
        Int32OptionNames.NumShortTasks,
        Int32OptionNames.NumImpostors,
        Int32OptionNames.NumEmergencyMeetings,
        Int32OptionNames.EmergencyCooldown,
        Int32OptionNames.DiscussionTime,
        Int32OptionNames.VotingTime,
        Int32OptionNames.TaskBarMode,
    ];

    private static readonly FloatOptionNames[] TrackedVanillaFloats =
    [
        FloatOptionNames.PlayerSpeedMod,
        FloatOptionNames.CrewLightMod,
        FloatOptionNames.ImpostorLightMod,
        FloatOptionNames.KillCooldown,
    ];

    private static readonly JsonSerializerOptions DiskJsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static GlobalPresetFileData data = new();
    private static bool loaded;
    private static bool lobbyApplied;
    private static bool isApplying;

    public static GlobalPresetMode Mode { get; private set; } = GlobalPresetMode.Default;
    public static int EditingPlayerCount { get; private set; } = 10;
    public static int ActiveEffectiveSlot { get; private set; } = SlotDefault;
    public static int LastAutoPlayerCount { get; private set; } = -1;
    public static bool IsApplying => isApplying;

    private static string StorageFolder => Path.Combine(Paths.GameRootPath, "TheOtherUs");
    private static string StorageFilePath => Path.Combine(StorageFolder, "global_presets.json");

    public static string SlotKey(int slot) => slot.ToString();

    public static bool CanHostEdit()
        => AmongUsClient.Instance != null
           && AmongUsClient.Instance.AmHost
           && PlayerControl.LocalPlayer != null
           && AmongUsClient.Instance.GameState != InnerNet.InnerNetClient.GameStates.Started;

    public static int GetCurrentLobbyPlayerCount()
    {
        int raw = GameData.Instance != null ? GameData.Instance.PlayerCount : 1;
        return Mathf.Clamp(raw, MinPlayerCount, MaxPlayerCount);
    }

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        LoadFromDisk();
    }

    public static bool HasSlot(int slot)
    {
        EnsureLoaded();
        return data.Slots != null
               && data.Slots.TryGetValue(SlotKey(slot), out var snap)
               && snap != null
               && !snap.IsEmpty;
    }

    public static bool HasAnySavedSlot()
    {
        EnsureLoaded();
        if (data.Slots == null) return false;
        foreach (var kv in data.Slots)
            if (kv.Value != null && !kv.Value.IsEmpty) return true;
        return false;
    }

    public static int GetConfiguredPlayerCountSlotsCount()
    {
        EnsureLoaded();
        int count = 0;
        for (int i = MinPlayerCount; i <= MaxPlayerCount; i++)
            if (HasSlot(i)) count++;
        return count;
    }

    public static string GetSlotDisplayName(int slot)
    {
        return slot == SlotDefault
            ? GetString("GlobalPreset.SlotDefault")
            : string.Format(GetString("GlobalPreset.SlotPlayerCount"), slot);
    }

    public static string GetLobbyButtonShortLabel()
    {
        EnsureLoaded();
        return Mode switch
        {
            GlobalPresetMode.AutoByPlayerCount => string.Format(GetString("GlobalPreset.ButtonAuto"), GetCurrentLobbyPlayerCount()),
            GlobalPresetMode.EditSpecificCount => string.Format(GetString("GlobalPreset.ButtonEdit"), EditingPlayerCount),
            _ => GetString("GlobalPreset.ButtonDefault"),
        };
    }

    // ---------------- Persistence ----------------

    private static void LoadFromDisk()
    {
        data = new GlobalPresetFileData();
        try
        {
            if (!File.Exists(StorageFilePath))
            {
                Mode = GlobalPresetMode.Default;
                EditingPlayerCount = 10;
                ActiveEffectiveSlot = SlotDefault;
                return;
            }

            var json = File.ReadAllText(StorageFilePath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<GlobalPresetFileData>(json, DiskJsonOptions);
            if (parsed != null)
            {
                parsed.Slots ??= new Dictionary<string, GlobalPresetSnapshot>();
                data = parsed;
                Mode = Enum.IsDefined(typeof(GlobalPresetMode), parsed.Mode)
                    ? (GlobalPresetMode)parsed.Mode
                    : GlobalPresetMode.Default;
                EditingPlayerCount = Mathf.Clamp(parsed.EditPlayerCount, MinPlayerCount, MaxPlayerCount);
                ActiveEffectiveSlot = Mode switch
                {
                    GlobalPresetMode.EditSpecificCount => EditingPlayerCount,
                    GlobalPresetMode.AutoByPlayerCount => HasSlot(GetCurrentLobbyPlayerCount()) ? GetCurrentLobbyPlayerCount() : SlotDefault,
                    _ => SlotDefault,
                };
            }
        }
        catch (Exception e)
        {
            Warn($"读取全局预设文件失败: {e.Message}");
            data = new GlobalPresetFileData();
            Mode = GlobalPresetMode.Default;
            EditingPlayerCount = 10;
            ActiveEffectiveSlot = SlotDefault;
        }
    }

    public static void SaveToDisk()
    {
        EnsureLoaded();
        try
        {
            Directory.CreateDirectory(StorageFolder);
            data.Format = 1;
            data.ModVersion = Main.Version;
            data.Mode = (int)Mode;
            data.EditPlayerCount = EditingPlayerCount;
            data.Slots ??= new Dictionary<string, GlobalPresetSnapshot>();

            var json = JsonSerializer.Serialize(data, DiskJsonOptions);
            var tmpPath = StorageFilePath + ".tmp";
            File.WriteAllText(tmpPath, json, Encoding.UTF8);
            if (File.Exists(StorageFilePath))
                File.Copy(tmpPath, StorageFilePath, overwrite: true);
            else
                File.Move(tmpPath, StorageFilePath);
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }
        catch (Exception e)
        {
            Warn($"保存全局预设文件失败: {e.Message}");
        }
    }

    // ---------------- Capture & Apply ----------------

    private static IGameOptions GetLiveVanillaOptions()
    {
        return GameManager.Instance?.LogicOptions?.currentGameOptions
               ?? GameOptionsManager.Instance?.CurrentGameOptions
               ?? GameOptionsManager.Instance?.GameHostOptions;
    }

    public static GlobalModOptionEntry CaptureSingleModOption(CustomOption opt)
    {
        if (opt == null || !opt.HasConfig || opt.IsText) return null;
        return opt switch
        {
            BooleanOptionItem b => new GlobalModOptionEntry { Type = "b", BoolVal = b.Value },
            FloatOptionItem f => new GlobalModOptionEntry { Type = "f", FloatVal = f.Value },
            PresetOptionItem => null,
            ChoiceOptionItem c => new GlobalModOptionEntry
            {
                Type = "c",
                ChoiceVal = c.Choices != null && c.Choices.Length > 0 ? c.Choices[c.ChoiceIndex] : "",
            },
            RolePickOptionItem rp => new GlobalModOptionEntry
            {
                Type = "r",
                RolesVal = rp.Selected.Select(r => r.ToString()).ToList(),
            },
            _ => null,
        };
    }

    public static void CaptureVanillaInto(GlobalPresetSnapshot target, IGameOptions source = null)
    {
        if (target == null) return;
        source ??= GetLiveVanillaOptions();
        if (source == null) return;

        target.VanillaBytes ??= new Dictionary<string, byte>();
        target.VanillaBools ??= new Dictionary<string, bool>();
        target.VanillaInts ??= new Dictionary<string, int>();
        target.VanillaFloats ??= new Dictionary<string, float>();

        foreach (var key in TrackedVanillaBytes)
        {
            if (source.TryGetByte(key, out var val))
                target.VanillaBytes[key.ToString()] = val;
        }
        foreach (var key in TrackedVanillaBools)
        {
            if (source.TryGetBool(key, out var val))
                target.VanillaBools[key.ToString()] = val;
        }
        foreach (var key in TrackedVanillaInts)
        {
            if (source.TryGetInt(key, out var val))
                target.VanillaInts[key.ToString()] = val;
        }
        foreach (var key in TrackedVanillaFloats)
        {
            if (source.TryGetFloat(key, out var val))
                target.VanillaFloats[key.ToString()] = val;
        }
    }

    public static GlobalPresetSnapshot CaptureLiveSnapshot()
    {
        var snap = new GlobalPresetSnapshot();
        foreach (var opt in CustomOption.Options)
        {
            var entry = CaptureSingleModOption(opt);
            if (entry != null) snap.ModOptions[opt.Id] = entry;
        }
        CaptureVanillaInto(snap);
        return snap;
    }

    /// <summary>
    /// 将 incoming 中出现的键合并到 target（保留 target 中未出现在 incoming 里的键值，实现跨版本兼容）。
    /// </summary>
    private static void MergeSnapshotInto(GlobalPresetSnapshot target, GlobalPresetSnapshot incoming)
    {
        if (target == null || incoming == null) return;

        if (incoming.ModOptions != null)
        {
            target.ModOptions ??= new Dictionary<int, GlobalModOptionEntry>();
            foreach (var kv in incoming.ModOptions)
                if (kv.Value != null) target.ModOptions[kv.Key] = kv.Value.Clone();
        }
        if (incoming.VanillaBytes != null)
        {
            target.VanillaBytes ??= new Dictionary<string, byte>();
            foreach (var kv in incoming.VanillaBytes) target.VanillaBytes[kv.Key] = kv.Value;
        }
        if (incoming.VanillaBools != null)
        {
            target.VanillaBools ??= new Dictionary<string, bool>();
            foreach (var kv in incoming.VanillaBools) target.VanillaBools[kv.Key] = kv.Value;
        }
        if (incoming.VanillaInts != null)
        {
            target.VanillaInts ??= new Dictionary<string, int>();
            foreach (var kv in incoming.VanillaInts) target.VanillaInts[kv.Key] = kv.Value;
        }
        if (incoming.VanillaFloats != null)
        {
            target.VanillaFloats ??= new Dictionary<string, float>();
            foreach (var kv in incoming.VanillaFloats) target.VanillaFloats[kv.Key] = kv.Value;
        }
    }

    private static void ApplySnapshotToLive(GlobalPresetSnapshot snapshot, bool patchOnly, bool broadcast, out int appliedCount, out int skippedCount)
    {
        appliedCount = 0;
        skippedCount = 0;
        if (snapshot == null) return;

        isApplying = true;
        try
        {
            var optionById = new Dictionary<int, CustomOption>();
            foreach (var opt in CustomOption.Options)
            {
                if (!opt.IsText && opt.HasConfig && !optionById.ContainsKey(opt.Id))
                    optionById[opt.Id] = opt;
            }

            if (!patchOnly)
            {
                foreach (var opt in optionById.Values)
                {
                    if (snapshot.ModOptions != null && snapshot.ModOptions.ContainsKey(opt.Id)) continue;
                    ResetOptionToDefaultNoBroadcast(opt);
                }
            }

            if (snapshot.ModOptions != null)
            {
                foreach (var (id, entry) in snapshot.ModOptions)
                {
                    if (entry == null || !optionById.TryGetValue(id, out var opt))
                    {
                        skippedCount++;
                        continue;
                    }

                    if (ApplySingleModEntry(opt, entry))
                        appliedCount++;
                    else
                        skippedCount++;
                }
            }

            ReconcileLinkedOptions();

            var vanillaSynced = ApplyVanillaPatch(snapshot, broadcast, ref appliedCount, ref skippedCount);

            CustomOption.RefreshAllDisplay();
            GameOptionsMenuUpdatePatch.update = true;
            CustomOptionsLoadInitialOnMenuOpenPatch.loadedThisRoom = true;

            if (broadcast && !vanillaSynced && CanHostEdit())
            {
                CustomOption.ShareOptionSelections();
            }
        }
        finally
        {
            isApplying = false;
        }
    }

    /// <summary>
    /// 批量应用选项（notify=false）后统一校正互斥与上下界联动，防止旧版本代码或局部补丁造成冲突状态。
    /// </summary>
    private static void ReconcileLinkedOptions()
    {
        if (CustomOptionHolder.isDraftMode != null && CustomOptionHolder.neutralRolesCountMax != null)
            CustomOptionHolder.neutralRolesCountMax.IsHeader = CustomOptionHolder.isDraftMode.GetBool();

        SyncMinMaxNoBroadcast(CustomOptionHolder.neutralRolesCountMin, CustomOptionHolder.neutralRolesCountMax);
        SyncMinMaxNoBroadcast(CustomOptionHolder.killerNeutralRolesCountMin, CustomOptionHolder.killerNeutralRolesCountMax);
        SyncMinMaxNoBroadcast(CustomOptionHolder.modifiersCountMin, CustomOptionHolder.modifiersCountMax);

        if (CustomOptionHolder.modifierPoucher?.GetSelection() > 0 && CustomOptionHolder.poucherSpawnRate is ChoiceOptionItem poucherChoice && poucherChoice.GetSelection() > 0)
            poucherChoice.SetIndex(0, broadcast: false, notify: false);

        if (CustomOptionHolder.modifierProfessional?.GetSelection() > 0)
        {
            if (CustomOptionHolder.professionalSpawnRate is ChoiceOptionItem profChoice && profChoice.GetSelection() > 0)
                profChoice.SetIndex(0, broadcast: false, notify: false);
            SyncChoiceNoBroadcast(CustomOptionHolder.modifierProfessionalWhoCanSeeBodies, CustomOptionHolder.professionalWhoCanSeeBodies);
            SyncBoolNoBroadcast(CustomOptionHolder.modifierProfessionalBaitKiller, CustomOptionHolder.professionalBaitKiller);
        }
        else if (CustomOptionHolder.professionalSpawnRate?.GetSelection() > 0)
        {
            SyncChoiceNoBroadcast(CustomOptionHolder.professionalWhoCanSeeBodies, CustomOptionHolder.modifierProfessionalWhoCanSeeBodies);
            SyncBoolNoBroadcast(CustomOptionHolder.professionalBaitKiller, CustomOptionHolder.modifierProfessionalBaitKiller);
        }
    }

    private static void SyncMinMaxNoBroadcast(CustomOption minOpt, CustomOption maxOpt)
    {
        if (minOpt == null || maxOpt == null) return;
        if (minOpt.GetSelection() <= maxOpt.GetSelection()) return;
        switch (maxOpt)
        {
            case FloatOptionItem f:
                f.SetIndex(minOpt.GetSelection(), broadcast: false, notify: false);
                break;
            case ChoiceOptionItem c:
                c.SetIndex(minOpt.GetSelection(), broadcast: false, notify: false);
                break;
        }
    }

    private static void SyncChoiceNoBroadcast(CustomOption source, CustomOption target)
    {
        if (source == null || target is not ChoiceOptionItem targetChoice) return;
        if (targetChoice.GetSelection() != source.GetSelection())
            targetChoice.SetIndex(source.GetSelection(), broadcast: false, notify: false);
    }

    private static void SyncBoolNoBroadcast(CustomOption source, CustomOption target)
    {
        if (source == null || target is not BooleanOptionItem targetBool) return;
        if (targetBool.Value != source.GetBool())
            targetBool.SetValue(source.GetBool(), broadcast: false, notify: false);
    }

    private static void ResetOptionToDefaultNoBroadcast(CustomOption opt)
    {
        switch (opt)
        {
            case BooleanOptionItem b:
                b.SetValue(b.DefaultValue, broadcast: false, notify: false);
                break;
            case FloatOptionItem f:
                f.SetValue(f.DefaultFloat, broadcast: false, notify: false);
                break;
            case ChoiceOptionItem c when c is not PresetOptionItem:
                c.SetIndex(c.DefaultIndex, broadcast: false, notify: false);
                break;
            case RolePickOptionItem rp:
                rp.ResetToDefaultNoBroadcast();
                break;
        }
    }

    private static bool ApplySingleModEntry(CustomOption opt, GlobalModOptionEntry entry)
    {
        switch (entry.Type)
        {
            case "b" when opt is BooleanOptionItem b && entry.BoolVal.HasValue:
                b.SetValue(entry.BoolVal.Value, broadcast: false, notify: false);
                return true;

            case "f" when opt is FloatOptionItem f && entry.FloatVal.HasValue && !float.IsNaN(entry.FloatVal.Value) && !float.IsInfinity(entry.FloatVal.Value):
                f.SetValue(entry.FloatVal.Value, broadcast: false, notify: false);
                return true;

            case "c" when opt is ChoiceOptionItem c && c is not PresetOptionItem && entry.ChoiceVal != null:
            {
                var idx = c.Choices != null ? Array.IndexOf(c.Choices, entry.ChoiceVal) : -1;
                if (idx < 0) return false;
                c.SetIndex(idx, broadcast: false, notify: false);
                return true;
            }

            case "r" when opt is RolePickOptionItem rp && entry.RolesVal != null:
            {
                var roles = new List<RoleId>();
                foreach (var name in entry.RolesVal)
                {
                    if (!string.IsNullOrEmpty(name) && Enum.TryParse<RoleId>(name, out var roleId))
                        roles.Add(roleId);
                }
                rp.ApplyFromHost(roles);
                return true;
            }

            default:
                return false;
        }
    }

    private static bool ApplyVanillaPatch(GlobalPresetSnapshot snapshot, bool broadcast, ref int appliedCount, ref int skippedCount)
    {
        var hasVanilla =
            (snapshot.VanillaBytes != null && snapshot.VanillaBytes.Count > 0)
            || (snapshot.VanillaBools != null && snapshot.VanillaBools.Count > 0)
            || (snapshot.VanillaInts != null && snapshot.VanillaInts.Count > 0)
            || (snapshot.VanillaFloats != null && snapshot.VanillaFloats.Count > 0);
        if (!hasVanilla) return false;

        var factory = GameOptionsManager.Instance?.gameOptionsFactory;
        var current = GetLiveVanillaOptions();
        if (factory == null || current == null) return false;

        try
        {
            var rawBytes = factory.ToBytes(current);
            var cloned = factory.FromBytes(rawBytes);
            if (cloned == null) return false;

            bool anyVanillaChanged = false;

            if (snapshot.VanillaBytes != null)
            {
                foreach (var (key, val) in snapshot.VanillaBytes)
                {
                    if (!Enum.TryParse<ByteOptionNames>(key, out var optName))
                    {
                        skippedCount++;
                        continue;
                    }
                    if (optName == ByteOptionNames.MapId)
                    {
                        var validMap = val is 0 or 1 or 2 or 4 or 5 || (val == 6 && SubmergedCompatibility.Loaded);
                        if (!validMap)
                        {
                            skippedCount++;
                            continue;
                        }
                    }
                    cloned.SetByte(optName, val);
                    appliedCount++;
                    anyVanillaChanged = true;
                }
            }

            if (snapshot.VanillaBools != null)
            {
                foreach (var (key, val) in snapshot.VanillaBools)
                {
                    if (!Enum.TryParse<BoolOptionNames>(key, out var optName))
                    {
                        skippedCount++;
                        continue;
                    }
                    cloned.SetBool(optName, val);
                    appliedCount++;
                    anyVanillaChanged = true;
                }
            }

            if (snapshot.VanillaInts != null)
            {
                foreach (var (key, val) in snapshot.VanillaInts)
                {
                    if (!Enum.TryParse<Int32OptionNames>(key, out var optName))
                    {
                        skippedCount++;
                        continue;
                    }
                    if (optName == Int32OptionNames.MaxPlayers)
                    {
                        skippedCount++;
                        continue;
                    }
                    var safeVal = optName switch
                    {
                        Int32OptionNames.NumImpostors => Mathf.Clamp(val, 1, 15),
                        Int32OptionNames.KillDistance => Mathf.Clamp(val, 0, 2),
                        Int32OptionNames.VotingTime => Mathf.Clamp(val, 0, 360),
                        Int32OptionNames.DiscussionTime => Mathf.Clamp(val, 0, 120),
                        Int32OptionNames.EmergencyCooldown => Mathf.Clamp(val, 0, 60),
                        Int32OptionNames.NumEmergencyMeetings => Mathf.Clamp(val, 0, 9),
                        Int32OptionNames.NumCommonTasks => Mathf.Clamp(val, 0, 4),
                        Int32OptionNames.NumLongTasks => Mathf.Clamp(val, 0, 15),
                        Int32OptionNames.NumShortTasks => Mathf.Clamp(val, 0, 23),
                        Int32OptionNames.TaskBarMode => Mathf.Clamp(val, 0, 2),
                        _ => val,
                    };
                    cloned.SetInt(optName, safeVal);
                    appliedCount++;
                    anyVanillaChanged = true;
                }
            }

            if (snapshot.VanillaFloats != null)
            {
                foreach (var (key, val) in snapshot.VanillaFloats)
                {
                    if (float.IsNaN(val) || float.IsInfinity(val) || !Enum.TryParse<FloatOptionNames>(key, out var optName))
                    {
                        skippedCount++;
                        continue;
                    }
                    var safeVal = optName switch
                    {
                        FloatOptionNames.KillCooldown => Mathf.Clamp(val, 0f, 60f),
                        FloatOptionNames.PlayerSpeedMod => Mathf.Clamp(val, 0.25f, 3f),
                        FloatOptionNames.CrewLightMod => Mathf.Clamp(val, 0.25f, 5f),
                        FloatOptionNames.ImpostorLightMod => Mathf.Clamp(val, 0.25f, 5f),
                        _ => val,
                    };
                    cloned.SetFloat(optName, safeVal);
                    appliedCount++;
                    anyVanillaChanged = true;
                }
            }

            if (anyVanillaChanged)
            {
                cloned.SetBool(BoolOptionNames.IsDefaults, false);
                GameOptionsManager.Instance.GameHostOptions = cloned;
                GameOptionsManager.Instance.CurrentGameOptions = cloned;
                GameManager.Instance?.LogicOptions?.SetGameOptions(cloned);
                if (broadcast && CanHostEdit() && GameManager.Instance?.LogicOptions != null)
                {
                    GameManager.Instance.LogicOptions.SyncOptions();
                    return true;
                }
            }
        }
        catch (Exception e)
        {
            Warn($"应用原版房间设置失败: {e.Message}");
        }
        return false;
    }

    // ---------------- Mode Switching & Slot Operations ----------------

    private static GlobalPresetSnapshot EnsureSlotSnapshot(int slot)
    {
        EnsureLoaded();
        var key = SlotKey(slot);
        if (!data.Slots.TryGetValue(key, out var snap) || snap == null || snap.IsEmpty)
        {
            snap = (slot != SlotDefault && HasSlot(SlotDefault))
                ? data.Slots[SlotKey(SlotDefault)].Clone()
                : CaptureLiveSnapshot();
            data.Slots[key] = snap;
        }
        return snap;
    }

    private static void EnsureBaseOptionsLoadedBeforeFirstCapture()
    {
        if (CustomOptionsLoadInitialOnMenuOpenPatch.loadedThisRoom) return;
        if (!CanHostEdit() || CustomOption.InTemporaryPreset) return;
        CustomOptionsLoadInitialOnMenuOpenPatch.loadedThisRoom = true;
        CustomOption.LoadInitialOptions();
    }

    public static string SwitchToDefault()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        CustomOption.ResetFromTemporaryIfNeeded();

        Mode = GlobalPresetMode.Default;
        ActiveEffectiveSlot = SlotDefault;
        LastAutoPlayerCount = -1;

        if (!HasSlot(SlotDefault))
        {
            EnsureBaseOptionsLoadedBeforeFirstCapture();
            data.Slots[SlotKey(SlotDefault)] = CaptureLiveSnapshot();
            SaveToDisk();
            return GetString("GlobalPreset.StatusInitializedDefault");
        }

        ApplySnapshotToLive(data.Slots[SlotKey(SlotDefault)], patchOnly: false, broadcast: true, out _, out _);
        SaveToDisk();
        return GetString("GlobalPreset.StatusSwitchedDefault");
    }

    public static string SwitchToAutoByPlayerCount()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        CustomOption.ResetFromTemporaryIfNeeded();

        if (!HasSlot(SlotDefault))
        {
            EnsureBaseOptionsLoadedBeforeFirstCapture();
            data.Slots[SlotKey(SlotDefault)] = CaptureLiveSnapshot();
        }

        Mode = GlobalPresetMode.AutoByPlayerCount;
        var count = GetCurrentLobbyPlayerCount();
        LastAutoPlayerCount = count;

        var targetSlot = HasSlot(count) ? count : SlotDefault;
        ActiveEffectiveSlot = targetSlot;
        ApplySnapshotToLive(data.Slots[SlotKey(targetSlot)], patchOnly: false, broadcast: true, out _, out _);
        SaveToDisk();

        return targetSlot == count
            ? string.Format(GetString("GlobalPreset.StatusAutoApplied"), count)
            : string.Format(GetString("GlobalPreset.StatusAutoFallback"), count);
    }

    public static string SelectPlayerCountForEdit(int playerCount)
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        CustomOption.ResetFromTemporaryIfNeeded();

        playerCount = Mathf.Clamp(playerCount, MinPlayerCount, MaxPlayerCount);
        if (!HasSlot(SlotDefault))
        {
            EnsureBaseOptionsLoadedBeforeFirstCapture();
            data.Slots[SlotKey(SlotDefault)] = CaptureLiveSnapshot();
        }

        bool createdNew = !HasSlot(playerCount);
        var snap = EnsureSlotSnapshot(playerCount);

        Mode = GlobalPresetMode.EditSpecificCount;
        EditingPlayerCount = playerCount;
        ActiveEffectiveSlot = playerCount;
        LastAutoPlayerCount = -1;

        ApplySnapshotToLive(snap, patchOnly: false, broadcast: true, out _, out _);
        SaveToDisk();

        return createdNew
            ? string.Format(GetString("GlobalPreset.StatusEditCreated"), playerCount)
            : string.Format(GetString("GlobalPreset.StatusEditLoaded"), playerCount);
    }

    public static string SaveLiveToActiveSlot()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        CustomOption.ResetFromTemporaryIfNeeded();

        var slot = GetEditableTargetSlot();
        ActiveEffectiveSlot = slot;
        EnsureBaseOptionsLoadedBeforeFirstCapture();
        data.Slots[SlotKey(slot)] = CaptureLiveSnapshot();
        SaveToDisk();
        return string.Format(GetString("GlobalPreset.StatusSavedSlot"), GetSlotDisplayName(slot));
    }

    public static string CopyDefaultIntoEditingSlot()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        if (Mode != GlobalPresetMode.EditSpecificCount)
            return GetString("GlobalPreset.StatusNeedEditSlot");

        if (!HasSlot(SlotDefault))
        {
            EnsureBaseOptionsLoadedBeforeFirstCapture();
            data.Slots[SlotKey(SlotDefault)] = CaptureLiveSnapshot();
        }

        var copy = data.Slots[SlotKey(SlotDefault)].Clone();
        data.Slots[SlotKey(EditingPlayerCount)] = copy;
        ActiveEffectiveSlot = EditingPlayerCount;
        ApplySnapshotToLive(copy, patchOnly: false, broadcast: true, out _, out _);
        SaveToDisk();
        return string.Format(GetString("GlobalPreset.StatusCopiedDefault"), EditingPlayerCount);
    }

    public static string DeleteEditingSlot()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        if (Mode != GlobalPresetMode.EditSpecificCount)
            return GetString("GlobalPreset.StatusNeedEditSlot");

        var removedCount = EditingPlayerCount;
        data.Slots.Remove(SlotKey(removedCount));
        Mode = GlobalPresetMode.Default;
        ActiveEffectiveSlot = SlotDefault;
        if (HasSlot(SlotDefault))
            ApplySnapshotToLive(data.Slots[SlotKey(SlotDefault)], patchOnly: false, broadcast: true, out _, out _);
        SaveToDisk();
        return string.Format(GetString("GlobalPreset.StatusDeletedSlot"), removedCount);
    }

    private static int GetEditableTargetSlot()
    {
        return Mode switch
        {
            GlobalPresetMode.EditSpecificCount => EditingPlayerCount,
            GlobalPresetMode.AutoByPlayerCount => HasSlot(GetCurrentLobbyPlayerCount()) ? GetCurrentLobbyPlayerCount() : SlotDefault,
            _ => SlotDefault,
        };
    }

    // ---------------- Real-Time Auto-Save & Lobby Hooks ----------------

    public static void OnModOptionChanged(CustomOption opt)
    {
        if (isApplying || !CanHostEdit() || CustomOption.InTemporaryPreset) return;
        if (opt == null || !opt.HasConfig || opt.IsText) return;
        EnsureLoaded();
        if (!HasAnySavedSlot() && Mode == GlobalPresetMode.Default)
            return; // 尚未启用全局预设前，不静默写盘覆盖

        var entry = CaptureSingleModOption(opt);
        if (entry == null) return;

        var slot = GetEditableTargetSlot();
        ActiveEffectiveSlot = slot;
        var snap = EnsureSlotSnapshot(slot);
        snap.ModOptions[opt.Id] = entry;
        SaveToDisk();
    }

    public static void OnVanillaOptionsChanged()
    {
        if (isApplying || !CanHostEdit() || CustomOption.InTemporaryPreset) return;
        EnsureLoaded();
        if (!HasAnySavedSlot() && Mode == GlobalPresetMode.Default)
            return;

        var slot = GetEditableTargetSlot();
        ActiveEffectiveSlot = slot;
        var snap = EnsureSlotSnapshot(slot);
        CaptureVanillaInto(snap);
        SaveToDisk();
    }

    public static void EnsureAppliedForLobby(bool broadcast = true)
    {
        if (isApplying || !CanHostEdit() || CustomOption.InTemporaryPreset) return;
        EnsureLoaded();
        if (!HasAnySavedSlot()) return;

        lobbyApplied = true;
        int targetSlot;
        if (Mode == GlobalPresetMode.AutoByPlayerCount)
        {
            var count = GetCurrentLobbyPlayerCount();
            LastAutoPlayerCount = count;
            targetSlot = HasSlot(count) ? count : SlotDefault;
        }
        else if (Mode == GlobalPresetMode.EditSpecificCount && HasSlot(EditingPlayerCount))
        {
            targetSlot = EditingPlayerCount;
        }
        else
        {
            targetSlot = SlotDefault;
        }

        if (!HasSlot(targetSlot)) return;
        ActiveEffectiveSlot = targetSlot;
        ApplySnapshotToLive(data.Slots[SlotKey(targetSlot)], patchOnly: false, broadcast: broadcast, out _, out _);
    }

    public static void OnLobbyUpdate()
    {
        if (isApplying || !CanHostEdit() || CustomOption.InTemporaryPreset) return;
        if (LobbyBehaviour.Instance == null || GameData.Instance == null) return;
        EnsureLoaded();

        if (!lobbyApplied)
        {
            lobbyApplied = true;
            if (HasAnySavedSlot())
            {
                EnsureAppliedForLobby(broadcast: true);
                GlobalPresetScreen.RefreshIfOpen();
            }
            return;
        }

        if (Mode != GlobalPresetMode.AutoByPlayerCount) return;
        if (GameStartManager.Instance != null && GameStartManager.Instance.startState == GameStartManager.StartingStates.Countdown)
            return;

        var count = GetCurrentLobbyPlayerCount();
        if (count == LastAutoPlayerCount) return;

        LastAutoPlayerCount = count;
        var targetSlot = HasSlot(count) ? count : SlotDefault;
        if (targetSlot == ActiveEffectiveSlot)
        {
            GlobalPresetScreen.RefreshIfOpen();
            return;
        }

        if (HasSlot(targetSlot))
        {
            ActiveEffectiveSlot = targetSlot;
            ApplySnapshotToLive(data.Slots[SlotKey(targetSlot)], patchOnly: false, broadcast: true, out _, out _);
            var notice = targetSlot == count
                ? string.Format(GetString("GlobalPreset.StatusAutoApplied"), count)
                : string.Format(GetString("GlobalPreset.StatusAutoFallback"), count);
            GlobalPresetScreen.RefreshIfOpen(notice);
        }
    }

    public static void OnLeaveRoom()
    {
        lobbyApplied = false;
        LastAutoPlayerCount = -1;
        GlobalPresetScreen.Close();
    }

    public static void OnGameStart()
    {
        GlobalPresetScreen.Close();
    }

    // ---------------- Version-Compatible Clipboard Export / Import ----------------

    public static string CopyAllToClipboard()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        EnsureBaseOptionsLoadedBeforeFirstCapture();

        if (!CustomOption.InTemporaryPreset)
        {
            var slot = GetEditableTargetSlot();
            ActiveEffectiveSlot = slot;
            data.Slots[SlotKey(slot)] = CaptureLiveSnapshot();
            SaveToDisk();
        }

        var payload = new GlobalPresetClipboardPayload
        {
            Format = 1,
            ModVersion = Main.Version,
            Kind = "bundle",
            Slots = new Dictionary<string, GlobalPresetSnapshot>(),
        };

        foreach (var kv in data.Slots)
        {
            if (kv.Value != null && !kv.Value.IsEmpty)
                payload.Slots[kv.Key] = kv.Value.Clone();
        }

        if (payload.Slots.Count == 0)
            payload.Slots[SlotKey(SlotDefault)] = CaptureLiveSnapshot();

        GUIUtility.systemCopyBuffer = EncodePayload(payload);
        return string.Format(GetString("GlobalPreset.CopyAllSuccess"), payload.Slots.Count);
    }

    public static string CopyCurrentSlotToClipboard()
    {
        if (!CanHostEdit()) return GetString("GlobalPreset.HostOnly");
        EnsureLoaded();
        EnsureBaseOptionsLoadedBeforeFirstCapture();

        var snap = CaptureLiveSnapshot();
        var payload = new GlobalPresetClipboardPayload
        {
            Format = 1,
            ModVersion = Main.Version,
            Kind = "single",
            Slots = new Dictionary<string, GlobalPresetSnapshot>
            {
                [SlotKey(SlotDefault)] = snap,
            },
        };

        GUIUtility.systemCopyBuffer = EncodePayload(payload);
        return string.Format(GetString("GlobalPreset.CopySingleSuccess"), GetSlotDisplayName(ActiveEffectiveSlot));
    }

    public static bool PasteFromClipboard(out string message)
    {
        if (!CanHostEdit())
        {
            message = GetString("GlobalPreset.HostOnly");
            return false;
        }

        EnsureLoaded();
        var raw = GUIUtility.systemCopyBuffer?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            message = GetString("GlobalPreset.PasteEmpty");
            return false;
        }

        try
        {
            if (raw.StartsWith(CodePrefix, StringComparison.Ordinal))
            {
                var payload = DecodePayload(raw);
                return ApplyClipboardPayload(payload, out message);
            }

            if (TryDecodeLegacyTousCode(raw, out var legacySnap))
            {
                var singlePayload = new GlobalPresetClipboardPayload
                {
                    Format = 1,
                    Kind = "single",
                    Slots = new Dictionary<string, GlobalPresetSnapshot>
                    {
                        [SlotKey(SlotDefault)] = legacySnap,
                    },
                };
                return ApplyClipboardPayload(singlePayload, out message);
            }

            message = GetString("GlobalPreset.PasteInvalidFormat");
            return false;
        }
        catch (Exception e)
        {
            Warn($"粘贴全局预设失败: {e.Message}");
            message = GetString("GlobalPreset.PasteInvalidFormat");
            return false;
        }
    }

    private static bool ApplyClipboardPayload(GlobalPresetClipboardPayload payload, out string message)
    {
        if (payload?.Slots == null || payload.Slots.Count == 0)
        {
            message = GetString("GlobalPreset.PasteInvalidFormat");
            return false;
        }

        CustomOption.ResetFromTemporaryIfNeeded();
        EnsureBaseOptionsLoadedBeforeFirstCapture();

        if (string.Equals(payload.Kind, "bundle", StringComparison.OrdinalIgnoreCase))
        {
            int importedSlots = 0;
            var importedMap = new Dictionary<int, GlobalPresetSnapshot>();

            foreach (var (key, pastedSnap) in payload.Slots)
            {
                if (pastedSnap == null || pastedSnap.IsEmpty) continue;
                if (!int.TryParse(key, out var slotId)) continue;
                if (slotId != SlotDefault && (slotId < MinPlayerCount || slotId > MaxPlayerCount)) continue;

                // 跨版本兼容合并：先保留现有槽位（或当前房间设置）中全部键，再仅覆盖旧码中存在的键
                var baseSnap = HasSlot(slotId)
                    ? data.Slots[SlotKey(slotId)].Clone()
                    : (HasSlot(SlotDefault) ? data.Slots[SlotKey(SlotDefault)].Clone() : CaptureLiveSnapshot());
                MergeSnapshotInto(baseSnap, pastedSnap);
                data.Slots[SlotKey(slotId)] = baseSnap;
                importedMap[slotId] = pastedSnap;
                importedSlots++;
            }

            if (importedSlots == 0)
            {
                message = GetString("GlobalPreset.PasteInvalidFormat");
                return false;
            }

            var targetSlot = GetEditableTargetSlot();
            if (!HasSlot(targetSlot))
            {
                targetSlot = importedMap.ContainsKey(SlotDefault) ? SlotDefault : importedMap.Keys.Min();
                if (targetSlot != SlotDefault && Mode == GlobalPresetMode.Default)
                {
                    Mode = GlobalPresetMode.EditSpecificCount;
                    EditingPlayerCount = targetSlot;
                }
            }
            ActiveEffectiveSlot = targetSlot;

            int applied = 0, skipped = 0;
            if (importedMap.TryGetValue(targetSlot, out var pastedForActive))
            {
                // 粘贴旧版本代码时，仅改动旧版本对应设置按键，未在代码中出现的当前版本新设置保持原样
                ApplySnapshotToLive(pastedForActive, patchOnly: true, broadcast: true, out applied, out skipped);
            }
            else if (HasSlot(targetSlot))
            {
                ApplySnapshotToLive(data.Slots[SlotKey(targetSlot)], patchOnly: false, broadcast: true, out applied, out skipped);
            }

            SaveToDisk();
            message = skipped > 0
                ? string.Format(GetString("GlobalPreset.PasteBundleSuccessSkip"), importedSlots, applied, skipped)
                : string.Format(GetString("GlobalPreset.PasteBundleSuccess"), importedSlots, applied);
            return true;
        }
        else
        {
            var pastedSnap = payload.Slots.Values.FirstOrDefault(s => s != null && !s.IsEmpty);
            if (pastedSnap == null)
            {
                message = GetString("GlobalPreset.PasteInvalidFormat");
                return false;
            }

            var targetSlot = GetEditableTargetSlot();
            ActiveEffectiveSlot = targetSlot;

            var baseSnap = HasSlot(targetSlot)
                ? data.Slots[SlotKey(targetSlot)].Clone()
                : CaptureLiveSnapshot();
            MergeSnapshotInto(baseSnap, pastedSnap);
            data.Slots[SlotKey(targetSlot)] = baseSnap;

            // 仅改动粘贴代码中存在的设置键，其他新版本设置保持不变
            ApplySnapshotToLive(pastedSnap, patchOnly: true, broadcast: true, out var applied, out var skipped);
            SaveToDisk();

            message = skipped > 0
                ? string.Format(GetString("GlobalPreset.PasteSingleSuccessSkip"), GetSlotDisplayName(targetSlot), applied, skipped)
                : string.Format(GetString("GlobalPreset.PasteSingleSuccess"), GetSlotDisplayName(targetSlot), applied);
            return true;
        }
    }

    public static string EncodePayload(GlobalPresetClipboardPayload payload)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, CompactJsonOptions));
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(jsonBytes, 0, jsonBytes.Length);
        }
        return CodePrefix + Convert.ToBase64String(output.ToArray());
    }

    public static GlobalPresetClipboardPayload DecodePayload(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || !code.StartsWith(CodePrefix, StringComparison.Ordinal))
            throw new InvalidDataException("无效的全局预设前缀");

        var compressed = Convert.FromBase64String(code.Substring(CodePrefix.Length).Trim());
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var json = reader.ReadToEnd();
        return JsonSerializer.Deserialize<GlobalPresetClipboardPayload>(json, CompactJsonOptions);
    }

    private static bool TryDecodeLegacyTousCode(string raw, out GlobalPresetSnapshot snapshot)
    {
        snapshot = null;
        var parts = raw.Split('!');
        if (parts.Length < 3) return false;

        var bytes = Convert.FromBase64String(parts[1]);
        if (bytes.Length < 8 || Encoding.ASCII.GetString(bytes, 0, 4) != "TOUS") return false;

        var snap = new GlobalPresetSnapshot();
        using (var reader = new BinaryReader(new MemoryStream(bytes)))
        {
            reader.ReadBytes(4); // TOUS
            if (reader.ReadInt32() != 1) return false;
            var count = reader.ReadInt32();
            if (count < 0 || count > 200000) return false;
            for (var i = 0; i < count; i++)
            {
                var id = reader.ReadInt32();
                var kind = (CustomOption.ValueKind)reader.ReadByte();
                switch (kind)
                {
                    case CustomOption.ValueKind.Bool:
                        snap.ModOptions[id] = new GlobalModOptionEntry { Type = "b", BoolVal = reader.ReadBoolean() };
                        break;
                    case CustomOption.ValueKind.Float:
                        snap.ModOptions[id] = new GlobalModOptionEntry { Type = "f", FloatVal = reader.ReadSingle() };
                        break;
                    case CustomOption.ValueKind.Choice:
                        snap.ModOptions[id] = new GlobalModOptionEntry { Type = "c", ChoiceVal = reader.ReadString() };
                        break;
                    case CustomOption.ValueKind.RoleSet:
                    {
                        var n = reader.ReadInt32();
                        if (n < 0 || n > 256) return false;
                        var roles = new List<string>(n);
                        for (var k = 0; k < n; k++)
                        {
                            var rid = (RoleId)reader.ReadInt32();
                            roles.Add(rid.ToString());
                        }
                        snap.ModOptions[id] = new GlobalModOptionEntry { Type = "r", RolesVal = roles };
                        break;
                    }
                    case CustomOption.ValueKind.Preset:
                        reader.ReadInt32();
                        break;
                    default:
                        return false;
                }
            }
        }

        if (!string.IsNullOrEmpty(parts[2]) && GameOptionsManager.Instance?.gameOptionsFactory != null)
        {
            try
            {
                var vanillaOpts = GameOptionsManager.Instance.gameOptionsFactory.FromBytes(Convert.FromBase64String(parts[2]));
                if (vanillaOpts != null) CaptureVanillaInto(snap, vanillaOpts);
            }
            catch { }
        }

        snapshot = snap;
        return !snap.IsEmpty;
    }
}
