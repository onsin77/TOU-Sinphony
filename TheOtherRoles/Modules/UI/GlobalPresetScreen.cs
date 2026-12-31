using TheOtherRoles.Options;
using UnityEngine.Events;

#nullable enable

namespace TheOtherRoles.Modules.UI;

public static class GlobalPresetScreen
{
    private static readonly Vector2 WindowSize = new(8.2f, 5.8f);
    private const int Columns = 5;
    private const float CellWidth = 1.38f;
    private const float CellHeight = 0.40f;

    private static readonly Color ActiveModeColor = new(0.18f, 0.56f, 0.30f, 1f);
    private static readonly Color ConfiguredSlotColor = new(0.16f, 0.42f, 0.75f, 1f);
    private static readonly Color EmptySlotColor = new(0.22f, 0.22f, 0.28f, 1f);
    private static readonly Color ActionColor = new(0.26f, 0.32f, 0.54f, 1f);
    private static readonly Color ClipboardColor = new(0.42f, 0.30f, 0.58f, 1f);
    private static readonly Color DangerColor = new(0.58f, 0.22f, 0.22f, 1f);
    private static readonly Color CloseColor = new(0.55f, 0.20f, 0.20f, 1f);

    private static MetaScreen? currentScreen;
    private static string statusMessage = "";
    private static Color statusColor = new(0.75f, 0.92f, 1f, 1f);

    public static bool IsOpen => currentScreen != null && currentScreen.screen != null;

    public static void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public static void Open(string? initialStatus = null)
    {
        if (!GlobalPresetManager.CanHostEdit()) return;
        GlobalPresetManager.EnsureLoaded();
        if (!string.IsNullOrEmpty(initialStatus))
        {
            statusMessage = initialStatus;
            statusColor = new(0.75f, 0.92f, 1f, 1f);
        }
        else if (string.IsNullOrEmpty(statusMessage))
        {
            statusMessage = GetString("GlobalPreset.HintDefault");
            statusColor = new(0.82f, 0.88f, 0.95f, 1f);
        }
        Rebuild();
    }

    public static void Close()
    {
        currentScreen?.CloseScreen();
        currentScreen = null;
    }

    public static void RefreshIfOpen(string? newStatus = null, bool isError = false)
    {
        if (!IsOpen) return;
        if (!GlobalPresetManager.CanHostEdit())
        {
            Close();
            return;
        }
        if (!string.IsNullOrEmpty(newStatus))
        {
            statusMessage = newStatus;
            statusColor = isError ? new Color(1f, 0.45f, 0.45f, 1f) : new Color(0.55f, 1f, 0.65f, 1f);
        }
        Rebuild();
    }

    public static void Update()
    {
        if (currentScreen != null && currentScreen.screen == null)
        {
            currentScreen = null;
            return;
        }
        if (!IsOpen) return;

        if (!GlobalPresetManager.CanHostEdit() || !LobbyBehaviour.Instance)
        {
            Close();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return;
        }

        var local = PlayerControl.LocalPlayer;
        if (local?.MyPhysics == null || local.Data == null || local.Data.IsDead) return;
        local.MyPhysics.body.velocity = Vector2.zero;
    }

    private static void SetFeedback(string msg, bool isError = false)
    {
        statusMessage = msg;
        statusColor = isError ? new Color(1f, 0.45f, 0.45f, 1f) : new Color(0.55f, 1f, 0.65f, 1f);
        if (isError) SoundEffectsManager.Play("fail");
        Rebuild();
    }

    private static void Rebuild()
    {
        currentScreen?.CloseScreen();
        currentScreen = null;

        var hud = HudManager.Instance;
        if (hud == null) return;

        GlobalPresetManager.EnsureLoaded();
        var currentCount = GlobalPresetManager.GetCurrentLobbyPlayerCount();
        var mode = GlobalPresetManager.Mode;
        var activeSlot = GlobalPresetManager.ActiveEffectiveSlot;

        currentScreen = MetaScreen.GenerateWindow(WindowSize, hud.transform, new Vector3(0f, 0f, -450f), true);
        currentScreen.ApplyFitScale();

        var designer = new MetaScreen.MSDesigner(currentScreen, WindowSize, 0f);

        // 标题
        designer.AddTopic(new MSString(WindowSize.x - 1.2f, GetString("GlobalPreset.Title"),
            2.1f, 1.6f, TextAlignmentOptions.Center, FontStyles.Bold)
        { RowHeight = 0.42f });
        designer.CustomUse(0.02f);

        // 右上角关闭按钮
        var closeObj = UnityHelper.CreateObject("GlobalPresetClose", currentScreen.screen.transform,
            new Vector3(WindowSize.x * 0.5f - 0.35f, WindowSize.y * 0.5f - 0.35f, -10f));
        var closeButton = MetaScreen.SetUpButton(closeObj, new Vector2(0.45f, 0.45f), "×", CloseColor);
        closeButton.OnClick.AddListener((UnityAction)Close);

        // 当前状态行
        string modeDesc = mode switch
        {
            GlobalPresetMode.AutoByPlayerCount => GetString("GlobalPreset.ModeAuto"),
            GlobalPresetMode.EditSpecificCount => string.Format(GetString("GlobalPreset.ModeEdit"), GlobalPresetManager.EditingPlayerCount),
            _ => GetString("GlobalPreset.ModeDefault"),
        };

        string effectiveDesc = GlobalPresetManager.GetSlotDisplayName(activeSlot);
        if (mode == GlobalPresetMode.AutoByPlayerCount && activeSlot == GlobalPresetManager.SlotDefault && !GlobalPresetManager.HasSlot(currentCount))
            effectiveDesc = string.Format(GetString("GlobalPreset.EffectiveFallback"), currentCount);

        string summaryLine = string.Format(GetString("GlobalPreset.StatusSummary"),
            Cs(Color.yellow, modeDesc),
            Cs(new Color(0.45f, 0.9f, 1f), $"{currentCount}"),
            Cs(new Color(0.55f, 1f, 0.65f), effectiveDesc));

        designer.AddTopic(new MSString(WindowSize.x - 0.4f, summaryLine,
            1.35f, 1.0f, TextAlignmentOptions.Center, FontStyles.Normal, dontAllowWrapping: true)
        { RowHeight = 0.30f });

        // 反馈行
        var feedbackHex = ColorUtility.ToHtmlStringRGB(statusColor);
        designer.AddTopic(new MSString(WindowSize.x - 0.4f, $"<color=#{feedbackHex}>{statusMessage}</color>",
            1.2f, 0.9f, TextAlignmentOptions.Center, FontStyles.Normal, dontAllowWrapping: true)
        { RowHeight = 0.28f });
        designer.CustomUse(0.06f);

        // 第一行：一键模式切换 + 手动保存
        designer.AddTopic(
            new MSButton(2.25f, 0.42f, GetString("GlobalPreset.BtnDefault"), FontStyles.Bold,
                () => SetFeedback(GlobalPresetManager.SwitchToDefault()),
                mode == GlobalPresetMode.Default ? ActiveModeColor : ActionColor),
            new MSMargin(0.12f),
            new MSButton(2.55f, 0.42f, GetString("GlobalPreset.BtnAuto"), FontStyles.Bold,
                () => SetFeedback(GlobalPresetManager.SwitchToAutoByPlayerCount()),
                mode == GlobalPresetMode.AutoByPlayerCount ? ActiveModeColor : ActionColor),
            new MSMargin(0.12f),
            new MSButton(2.35f, 0.42f, GetString("GlobalPreset.BtnSaveNow"), FontStyles.Normal,
                () => SetFeedback(GlobalPresetManager.SaveLiveToActiveSlot()),
                ActionColor));
        designer.CustomUse(0.08f);

        // 人数预设区说明
        designer.AddTopic(new MSString(WindowSize.x - 0.5f,
            string.Format(GetString("GlobalPreset.GridHint"), GlobalPresetManager.GetConfiguredPlayerCountSlotsCount()),
            1.2f, 0.9f, TextAlignmentOptions.Center, FontStyles.Normal, dontAllowWrapping: true)
        { RowHeight = 0.28f });
        designer.CustomUse(0.02f);

        // 1人 ~ 15人 网格（5列 × 3行）
        for (int rowStart = GlobalPresetManager.MinPlayerCount; rowStart <= GlobalPresetManager.MaxPlayerCount; rowStart += Columns)
        {
            var row = new List<MetaContent>();
            for (int c = 0; c < Columns; c++)
            {
                int playerCount = rowStart + c;
                if (playerCount > GlobalPresetManager.MaxPlayerCount) break;
                if (c > 0) row.Add(new MSMargin(0.06f));

                bool isConfigured = GlobalPresetManager.HasSlot(playerCount);
                bool isCurrentRoom = playerCount == currentCount;
                bool isActiveCell = (mode == GlobalPresetMode.EditSpecificCount && GlobalPresetManager.EditingPlayerCount == playerCount)
                    || (mode == GlobalPresetMode.AutoByPlayerCount && activeSlot == playerCount);

                var label = string.Format(GetString("GlobalPreset.SlotShort"), playerCount);
                if (isConfigured) label += " ✓";
                if (isCurrentRoom) label = $"*{label}*";

                var btnColor = isActiveCell
                    ? ActiveModeColor
                    : (isConfigured ? ConfiguredSlotColor : EmptySlotColor);

                int capturedCount = playerCount;
                row.Add(new MSButton(CellWidth, CellHeight, label,
                    isActiveCell ? FontStyles.Bold : FontStyles.Normal,
                    () => SetFeedback(GlobalPresetManager.SelectPlayerCountForEdit(capturedCount)),
                    btnColor));
            }
            designer.AddTopic(row.ToArray());
        }
        designer.CustomUse(0.08f);

        // 指定人数槽位操作行
        bool isEditingCountSlot = mode == GlobalPresetMode.EditSpecificCount;
        designer.AddTopic(
            new MSButton(3.45f, 0.38f, GetString("GlobalPreset.BtnCopyDefaultToEdit"), FontStyles.Normal,
                () =>
                {
                    var msg = GlobalPresetManager.CopyDefaultIntoEditingSlot();
                    SetFeedback(msg, !isEditingCountSlot);
                },
                isEditingCountSlot ? ActionColor : EmptySlotColor),
            new MSMargin(0.18f),
            new MSButton(3.45f, 0.38f, GetString("GlobalPreset.BtnDeleteEditSlot"), FontStyles.Normal,
                () =>
                {
                    var msg = GlobalPresetManager.DeleteEditingSlot();
                    SetFeedback(msg, !isEditingCountSlot);
                },
                isEditingCountSlot ? DangerColor : EmptySlotColor));
        designer.CustomUse(0.10f);

        // 底部剪贴板导入导出行
        designer.AddTopic(
            new MSButton(2.40f, 0.42f, GetString("GlobalPreset.BtnCopyAll"), FontStyles.Bold,
                () => SetFeedback(GlobalPresetManager.CopyAllToClipboard()),
                ClipboardColor),
            new MSMargin(0.10f),
            new MSButton(2.15f, 0.42f, GetString("GlobalPreset.BtnCopyCurrent"), FontStyles.Normal,
                () => SetFeedback(GlobalPresetManager.CopyCurrentSlotToClipboard()),
                ClipboardColor),
            new MSMargin(0.10f),
            new MSButton(2.40f, 0.42f, GetString("GlobalPreset.BtnPaste"), FontStyles.Bold,
                () =>
                {
                    var ok = GlobalPresetManager.PasteFromClipboard(out var msg);
                    SetFeedback(msg, !ok);
                },
                ActiveModeColor));
    }
}
