namespace TheOtherRoles.Roles.Crewmate;

[HarmonyPatch]
public static class ImitatorPatches
{
    private static readonly Dictionary<byte, GameObject> selectionButtons = new();
    private static byte pendingTargetId = byte.MaxValue;
    private static RoleId pendingRole = RoleId.DefaultRole;
    private static bool selectionSentThisMeeting;

    public static void NotifyTargetInvalidated(byte targetId)
    {
        if (pendingTargetId != targetId) return;
        pendingTargetId = byte.MaxValue;
        pendingRole = RoleId.DefaultRole;
        if (selectionButtons.TryGetValue(targetId, out var button) && button != null) button.SetActive(false);
    }

    [HarmonyPatch(typeof(RoleHelpers), nameof(RoleHelpers.ResetRoleSelection))]
    private static class GlobalRoleResetPatch
    {
        public static void Prefix()
        {
            if (Imitator.Player != null && Imitator.IsActive) Imitator.Abort(Imitator.Player.PlayerId);
        }
    }

    [HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.erasePlayerRoles))]
    private static class EraseRolePatch
    {
        public static void Prefix(byte playerId)
        {
            Imitator.NotifyPlayerStateChanged(playerId);
            if (Imitator.Player?.PlayerId == playerId && Imitator.IsActive) Imitator.Abort(playerId);
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
    private static class MeetingStartPatch
    {
        public static void Prefix()
        {
            Imitator.BeginMeeting();
            pendingTargetId = byte.MaxValue;
            pendingRole = RoleId.DefaultRole;
            selectionSentThisMeeting = false;
            selectionButtons.Clear();

            if (!Imitator.HasAnyActiveSession) return;

            foreach (var player in PlayerControl.AllPlayerControls)
            {
                if (player == null || !Imitator.IsActiveFor(player.PlayerId)) continue;

                if (player.AmOwner)
                {
                    Imitator.TryGetSessionGeneration(player, Imitator.GetEffectiveRole(player), out var generation);
                    var writer = StartRPC(CustomRPC.EndImitation);
                    writer.Write(player.PlayerId);
                    writer.Write((int)generation);
                    writer.EndRPC();
                }
                Imitator.End(player.PlayerId);
            }
        }

        public static void Postfix(MeetingHud __instance)
        {
            Imitator.ShowMeetingCarry(__instance);
            AddSelectionButtons(__instance);
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.ServerStart))]
    private static class MeetingServerStartPatch
    {
        public static void Postfix(MeetingHud __instance) => AddSelectionButtons(__instance);
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Deserialize))]
    private static class MeetingDeserializePatch
    {
        public static void Postfix(MeetingHud __instance, [HarmonyArgument(1)] bool initialState)
        {
            if (initialState) AddSelectionButtons(__instance);
        }
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.VotingComplete))]
    private static class VotingCompletePatch
    {
        public static void Postfix()
        {
            if (selectionSentThisMeeting) return;

            var local = PlayerControl.LocalPlayer;
            if (local == null || Imitator.Player != local || local.IsDead()) return;
            selectionSentThisMeeting = true;

            var targetId = pendingTargetId;
            var role = pendingRole;
            var target = PlayerById(targetId);
            if (targetId == byte.MaxValue || target?.Data == null || !target.Data.IsDead
                || target.Data.Disconnected || Imitator.GetEligibleRole(target) != role)
            {
                if (pendingTargetId != byte.MaxValue)
                    Message($"效颦者选择在提交时失效，已按“未选择”提交 (目标={target?.Data?.PlayerName ?? pendingTargetId.ToString()}, 记录职业={role}, 当前可借用={Imitator.GetEligibleRole(target)})", "Imitator");
                targetId = byte.MaxValue;
                role = RoleId.DefaultRole;
            }
            else
            {
                Message($"效颦者提交选择: 目标={target.Data.PlayerName} 职业={role}", "Imitator");
            }

            var writer = StartRPC(CustomRPC.SetImitatorTarget, HostPlayer);
            writer.Write((byte)0);
            writer.Write(local.PlayerId);
            writer.Write(targetId);
            writer.Write((byte)role);
            writer.Write((int)Imitator.CurrentMeetingGeneration);
            writer.EndRPC();

            if (AmongUsClient.Instance.AmHost
                && Imitator.TryHostAuthorizeSelection(local, local.PlayerId, targetId, role, Imitator.CurrentMeetingGeneration,
                    out var canonicalTargetId, out var canonicalRole))
                BroadcastCanonicalSelection(local.PlayerId, canonicalTargetId, canonicalRole, Imitator.CurrentMeetingGeneration);

            foreach (var button in selectionButtons.Values)
                if (button != null) button.SetActive(false);
        }
    }

    [HarmonyPatch(typeof(MeetingHud), "OnDestroy")]
    private static class MeetingDestroyPatch
    {
        public static void Postfix()
        {
            selectionButtons.Clear();
            Imitator.ClearMeetingCarries();
        }
    }

    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die))]
    private static class MeetingDeathRefreshPatch
    {
        public static void Postfix(PlayerControl __instance)
        {
            // 会议中有人死亡（如赌怪猜测击杀）后，其职业可能成为新的可借用目标。
            // 选择按钮只在会议开始时创建一次，这里增量补建（已存在的会被跳过）。
            if (!Helpers.InMeeting || MeetingHud.Instance == null) return;
            AddSelectionButtons(MeetingHud.Instance);
        }
    }

    [HarmonyPatch(typeof(ExileController), nameof(ExileController.WrapUp))]
    private static class ExileWrapUpPatch
    {
        public static void Postfix() => TryHostStartImitations();
    }

    [HarmonyPatch(typeof(AirshipExileController), nameof(AirshipExileController.WrapUpAndSpawn))]
    private static class AirshipWrapUpPatch
    {
        public static void Postfix() => TryHostStartImitations();
    }

    public static void HandleSelectionRpc(PlayerControl sender, MessageReader reader)
    {
        var action = reader.ReadByte();
        var imitatorId = reader.ReadByte();
        var targetId = reader.ReadByte();
        var roleSnapshot = (RoleId)reader.ReadByte();
        var generation = (uint)reader.ReadInt32();
        switch (action)
        {
            case 0:
                if (AmongUsClient.Instance.AmHost
                    && Imitator.TryHostAuthorizeSelection(sender, imitatorId, targetId, roleSnapshot, generation,
                        out var canonicalTargetId, out var canonicalRole))
                    BroadcastCanonicalSelection(imitatorId, canonicalTargetId, canonicalRole, generation);
                break;
            case 1:
                if (sender == HostPlayer) Imitator.ApplyHostSelection(imitatorId, targetId, roleSnapshot, generation);
                break;
        }
    }

    private static void BroadcastCanonicalSelection(byte imitatorId, byte targetId, RoleId role, uint generation)
    {
        var writer = StartRPC(CustomRPC.SetImitatorTarget, HostPlayer);
        writer.Write((byte)1);
        writer.Write(imitatorId);
        writer.Write(targetId);
        writer.Write((byte)role);
        writer.Write((int)generation);
        writer.EndRPC();
        Imitator.ApplyHostSelection(imitatorId, targetId, role, generation);
    }

    private static void TryHostStartImitations()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        var starts = Imitator.GetAuthorizedStartsForHost();
        if (starts.Count > 0) Message($"开始处理 {starts.Count} 个效颦者借用授权", "Imitator");

        foreach (var start in starts)
        {
            Message($"启动借用: 效颦者={PlayerById(start.ImitatorId)?.Data?.PlayerName ?? start.ImitatorId.ToString()} 职业={start.Role} 代际={start.MeetingGeneration}", "Imitator");
            var writer = StartRPC(CustomRPC.StartImitation, HostPlayer);
            writer.Write(start.ImitatorId);
            writer.Write((byte)start.Role);
            writer.Write((int)start.MeetingGeneration);
            writer.EndRPC();
            Imitator.StartAuthorized(start.ImitatorId, start.Role, start.MeetingGeneration);
        }
    }

    private static void AddSelectionButtons(MeetingHud meeting)
    {
        var local = PlayerControl.LocalPlayer;
        if (meeting == null || local == null || Imitator.Player != local || local.IsDead()) return;

        var playerData = PlayerData.GetPlayerData(local);
        if (playerData == null || playerData.MainRole != RoleId.Imitator) return;

        var createdCount = 0;
        foreach (var pva in meeting.playerStates ?? Enumerable.Empty<PlayerVoteArea>())
        {
            var target = PlayerById(pva.TargetPlayerId);
            var role = Imitator.GetEligibleRole(target);
            if (!Imitator.IsCompatible(role) || selectionButtons.ContainsKey(pva.TargetPlayerId)) continue;

            var cancelButton = pva.Buttons?.transform.Find("CancelButton")?.gameObject;
            if (cancelButton == null && pva.Buttons != null && pva.Buttons.transform.childCount > 0)
                cancelButton = pva.Buttons.transform.GetChild(0).gameObject;
            if (cancelButton == null) continue;

            var targetId = target.PlayerId;
            var button = UObject.Instantiate(cancelButton, pva.transform);
            button.name = "ImitatorSelectButton";
            button.layer = 5;
            button.transform.localScale = cancelButton.transform.localScale * 0.8f;
            button.transform.localPosition = cancelButton.transform.localPosition + new Vector3(-0.75f, 0f, -1f);
            button.transform.parent = cancelButton.transform.parent.parent;
            button.GetComponent<SpriteRenderer>().sprite = Imitator.selectSprite;

            var passiveButton = button.GetComponent<PassiveButton>();
            passiveButton.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            passiveButton.OnClick.AddListener((Action)(() => ToggleSelection(meeting, targetId, role)));

            selectionButtons[targetId] = button;
            createdCount++;
        }

        if (createdCount > 0) Message($"效颦者选择按钮已创建 x{createdCount}", "Imitator");
    }

    private static void ToggleSelection(MeetingHud meeting, byte targetId, RoleId role)
    {
        if (meeting == null || (int)meeting.state == 4) return;

        if (pendingTargetId == targetId)
        {
            pendingTargetId = byte.MaxValue;
            pendingRole = RoleId.DefaultRole;
        }
        else
        {
            if (Imitator.GetEligibleRole(PlayerById(targetId)) != role) return;
            pendingTargetId = targetId;
            pendingRole = role;
        }

        foreach (var (id, button) in selectionButtons)
        {
            var renderer = button != null ? button.GetComponent<SpriteRenderer>() : null;
            if (renderer != null)
                renderer.sprite = id == pendingTargetId ? Imitator.deselectSprite : Imitator.selectSprite;
        }
    }
}
