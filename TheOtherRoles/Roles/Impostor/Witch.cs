using TheOtherRoles.Options;
using TheOtherRoles.Patches;

namespace TheOtherRoles.Roles.Impostor;

public static class Witch
{
    public static PlayerControl witch;
    public static Color color = Palette.ImpostorRed;

    public static List<PlayerControl> futureSpelled = new();
    public static PlayerControl currentTarget;
    public static PlayerControl spellCastingTarget;
    public static float cooldown = 30f;
    public static float spellCastingDuration = 2f;
    public static float cooldownAddition = 10f;
    public static float currentCooldownAddition;
    public static bool canSpellAnyone;
    public static bool triggerBothCooldowns = true;
    public static bool witchVoteSavesTargets = true;
    public static bool witchWasGuessed;
    public static float spellRangeExtension = 1f;

    // 三个可设置更新
    public static bool blockSpelledVote;
    public static bool deathRestoresVote;
    public static bool canManipulateVote;
    public static bool manipulateShowTarget;
    public static bool spelledGetsWitchGuesser;

    // 运行时状态（操纵一局一次；其余为当前会议内状态）
    public static bool hasUsedManipulate;
    public static Dictionary<byte, byte> manipulatedVotes = new();
    public static HashSet<byte> spelledGuessUsedThisMeeting = new();
    public static bool isSelectingManipulateTarget;
    public static bool wasLocalVoteBlockedLastFrame;
    public static GameObject ManipulateButton;
    public static GameObject ManipulateButtonParent;
    public static TextMeshPro ManipulateButtonLabel;

    public static Sprite buttonSprite = new ResourceSprite("SpellButton.png");

    public static Sprite spelledOverlaySprite = new ResourceSprite("SpellButtonMeeting.png", 225f);

    public static void clearAndReload()
    {
        witch = null;
        futureSpelled.Clear();
        witchWasGuessed = false;
        currentTarget = spellCastingTarget = null;
        cooldown = CustomOptionHolder.witchCooldown.GetFloat();
        cooldownAddition = CustomOptionHolder.witchAdditionalCooldown.GetFloat();
        currentCooldownAddition = 0f;
        canSpellAnyone = CustomOptionHolder.witchCanSpellAnyone.GetBool();
        spellCastingDuration = CustomOptionHolder.witchSpellCastingDuration.GetFloat();
        triggerBothCooldowns = CustomOptionHolder.witchTriggerBothCooldowns.GetBool();
        witchVoteSavesTargets = CustomOptionHolder.witchVoteSavesTargets.GetBool();
        spellRangeExtension = CustomOptionHolder.witchSpellRange.GetFloat();

        blockSpelledVote = CustomOptionHolder.witchBlockSpelledVote.GetBool();
        deathRestoresVote = blockSpelledVote && CustomOptionHolder.witchDeathRestoresVote.GetBool();
        canManipulateVote = blockSpelledVote && CustomOptionHolder.witchCanManipulateVote.GetBool();
        manipulateShowTarget = canManipulateVote && CustomOptionHolder.witchManipulateShowTarget.GetBool();
        spelledGetsWitchGuesser = canManipulateVote && CustomOptionHolder.witchSpelledGetsWitchGuesser.GetBool();

        hasUsedManipulate = false;
        manipulatedVotes.Clear();
        spelledGuessUsedThisMeeting.Clear();
        isSelectingManipulateTarget = false;
        wasLocalVoteBlockedLastFrame = false;
        ManipulateButton = null;
        ManipulateButtonParent = null;
        ManipulateButtonLabel = null;
    }

    public static void OnMeetingInitialize()
    {
        manipulatedVotes.Clear();
        spelledGuessUsedThisMeeting.Clear();
        isSelectingManipulateTarget = false;
        wasLocalVoteBlockedLastFrame = false;
        ManipulateButton = null;
        ManipulateButtonParent = null;
        ManipulateButtonLabel = null;

        if (witch.IsDead())
            futureSpelled.Clear();
    }

    public static void OnMeetingEnd()
    {
        ClearManipulateUI();
        manipulatedVotes.Clear();
        spelledGuessUsedThisMeeting.Clear();
        isSelectingManipulateTarget = false;
        wasLocalVoteBlockedLastFrame = false;
    }

    public static bool IsSpelledInCurrentMeeting(PlayerControl player)
    {
        return player != null
            && player.IsAlive()
            && witch != null
            && futureSpelled != null
            && futureSpelled.Any(x => x != null && x.PlayerId == player.PlayerId);
    }

    public static List<PlayerControl> GetAliveSpelledPlayers()
    {
        var list = new List<PlayerControl>();
        if (witch == null || futureSpelled == null) return list;
        var seen = new HashSet<byte>();
        foreach (var p in futureSpelled)
        {
            if (p != null && p.IsAlive() && seen.Add(p.PlayerId))
                list.Add(p);
        }
        return list;
    }

    public static bool HasManipulatedVote(byte playerId) => TryGetActiveManipulatedVote(playerId, out _);

    public static bool TryGetActiveManipulatedVote(byte playerId, out byte targetId)
    {
        if (!manipulatedVotes.TryGetValue(playerId, out targetId)) return false;
        var target = PlayerById(targetId);
        if (target == null || target.IsDead()
            || (Balancer.currentAbilityUser != null && target != Balancer.targetplayerleft && target != Balancer.targetplayerright))
        {
            manipulatedVotes.Remove(playerId);
            targetId = byte.MaxValue;
            return false;
        }
        return true;
    }

    public static void OnPlayerDisconnected(byte playerId)
    {
        manipulatedVotes.Remove(playerId);
        var keysToRemove = manipulatedVotes.Where(kv => kv.Value == playerId).Select(kv => kv.Key).ToList();
        foreach (var k in keysToRemove) manipulatedVotes.Remove(k);

        if (!InMeeting || MeetingHud.Instance == null) return;

        if (witch != null && witch.PlayerId == playerId)
            ClearManipulateUI(MeetingHud.Instance);

        if (MeetingHud.Instance.playerStates != null)
        {
            foreach (var pva in MeetingHud.Instance.playerStates)
            {
                if (pva.TargetPlayerId != playerId) continue;
                var manipIcon = pva.transform.FindChild("WitchManipulateIcon");
                if (manipIcon != null) UObject.Destroy(manipIcon.gameObject);
                var shootBtn = pva.transform.FindChild("ShootButton");
                if (shootBtn != null) UObject.Destroy(shootBtn.gameObject);
            }
        }

        if (PlayerControl.LocalPlayer == witch
            && (ManipulateButton != null || isSelectingManipulateTarget)
            && !CanShowManipulateButton())
        {
            ClearManipulateUI(MeetingHud.Instance);
        }
    }

    /// <summary>
    /// 更新1：该玩家在当前会议是否因女巫诅咒而被禁止投票（若女巫已死且开启死亡恢复投票，则返回 false）。
    /// </summary>
    public static bool IsVoteBlocked(PlayerControl player)
    {
        if (!blockSpelledVote) return false;
        if (!IsSpelledInCurrentMeeting(player)) return false;
        if (witch.IsDead() && deathRestoresVote) return false;
        return true;
    }

    /// <summary>
    /// 更新3：该玩家在当前会议是否处于“被下咒覆盖为仅可猜女巫的1次赌怪”状态。
    /// </summary>
    public static bool IsSpelledGuesserOverride(PlayerControl player)
    {
        if (!blockSpelledVote || !canManipulateVote || !spelledGetsWitchGuesser) return false;
        return IsSpelledInCurrentMeeting(player);
    }

    public static int GetSpelledGuessRemaining(byte playerId)
    {
        return spelledGuessUsedThisMeeting.Contains(playerId) ? 0 : 1;
    }

    public static bool CanShowManipulateButton()
    {
        if (!blockSpelledVote || !canManipulateVote || hasUsedManipulate) return false;
        if (witch.IsDead() || PlayerControl.LocalPlayer != witch) return false;
        if (!PlayerControl.LocalPlayer.CanUseMeetingAbility()) return false;

        var aliveSpelled = GetAliveSpelledPlayers();
        if (aliveSpelled.Count == 0) return false;

        var meeting = MeetingHud.Instance;
        if (meeting == null) return true;
        if (meeting.state is MeetingHud.VoteStates.Results or MeetingHud.VoteStates.Proceeding) return false;

        return aliveSpelled.Any(p =>
        {
            var pva = meeting.playerStates?.FirstOrDefault(x => x.TargetPlayerId == p.PlayerId);
            return pva != null && !pva.AmDead && !pva.DidVote;
        });
    }

    public static void ClearManipulateIcons(MeetingHud meetingHud = null)
    {
        isSelectingManipulateTarget = false;
        var meeting = meetingHud ?? MeetingHud.Instance;
        if (meeting != null && meeting.playerStates != null)
        {
            foreach (var pva in meeting.playerStates)
            {
                var icon = pva?.transform?.FindChild("WitchManipulateIcon");
                if (icon != null) UObject.Destroy(icon.gameObject);
            }
        }
        if (ManipulateButtonLabel != null)
            ManipulateButtonLabel.text = Cs(color, GetString("Witch.ManipulateButton"));
    }

    public static void ClearManipulateUI(MeetingHud meetingHud = null)
    {
        ClearManipulateIcons(meetingHud);
        if (ManipulateButtonParent != null)
        {
            UObject.Destroy(ManipulateButtonParent);
            ManipulateButtonParent = null;
        }
        else if (ManipulateButton != null)
        {
            UObject.Destroy(ManipulateButton);
        }
        ManipulateButton = null;
        ManipulateButtonLabel = null;
    }

    public static void HandleManipulateVote(byte witchId, byte targetId, List<byte> spelledIds)
    {
        if (hasUsedManipulate || !blockSpelledVote || !canManipulateVote) return;
        if (witch == null || witch.PlayerId != witchId) return;

        var meeting = MeetingHud.Instance;
        if (meeting == null || meeting.state is MeetingHud.VoteStates.Animating or MeetingHud.VoteStates.Discussion or MeetingHud.VoteStates.Results or MeetingHud.VoteStates.Proceeding) return;

        var target = PlayerById(targetId);
        if (target == null || target.IsDead()) return;
        if (Balancer.currentAbilityUser != null && target != Balancer.targetplayerleft && target != Balancer.targetplayerright) return;

        hasUsedManipulate = true;
        ClearManipulateUI(meeting);

        var processed = new HashSet<byte>();
        bool playedSound = false;

        foreach (var spelledId in spelledIds)
        {
            if (!processed.Add(spelledId)) continue;
            var spelledPlayer = PlayerById(spelledId);
            if (!IsSpelledInCurrentMeeting(spelledPlayer)) continue;

            var pva = meeting.playerStates?.FirstOrDefault(x => x.TargetPlayerId == spelledId);
            if (pva == null || pva.AmDead || pva.DidVote) continue;

            manipulatedVotes[spelledId] = targetId;
            pva.SetVote(targetId);

            if (AmongUsClient.Instance.AmHost)
            {
                meeting.SetDirtyBit(1u);
                GameDataManager.RecordEvent("WitchManipulateVote", spelledId, targetId);
            }

            if (PlayerControl.LocalPlayer == spelledPlayer)
            {
                foreach (var statePva in meeting.playerStates)
                {
                    statePva.ClearButtons();
                    statePva.voteComplete = true;
                }
                if (meeting.SkipVoteButton != null)
                {
                    meeting.SkipVoteButton.ClearButtons();
                    meeting.SkipVoteButton.voteComplete = true;
                    meeting.SkipVoteButton.gameObject.SetActive(false);
                }
                if (meeting.state == MeetingHud.VoteStates.NotVoted)
                    meeting.state = MeetingHud.VoteStates.Voted;
            }

            if (!playedSound)
            {
                SoundManager.Instance.PlaySound(meeting.VoteLockinSound, false);
                playedSound = true;
            }

            if (FastDestroyableSingleton<HudManager>.Instance?.Chat != null)
            {
                var msg = manipulateShowTarget
                    ? string.Format(GetString("Witch.ManipulateChat.ShowTarget"), spelledPlayer.Data.PlayerName, target.Data.PlayerName)
                    : string.Format(GetString("Witch.ManipulateChat.HideTarget"), spelledPlayer.Data.PlayerName);
                try
                {
                    ChatControllerPatch.CurrentChatType = ChatControllerPatch.ChatTypes.WitchMessage;
                    FastDestroyableSingleton<HudManager>.Instance.Chat.AddChat(spelledPlayer, msg, false);
                }
                finally
                {
                    ChatControllerPatch.CurrentChatType = ChatControllerPatch.ChatTypes.Default;
                }
            }
        }

        if (AmongUsClient.Instance.AmHost)
            meeting.CheckForEndVoting();
    }

    private static void ToggleManipulateMode(MeetingHud __instance)
    {
        if (Guesser.guesserUI != null) return;
        foreach (var p in __instance.playerStates) p.ClearButtons();
        __instance.SkipVoteButton?.ClearButtons();
        if (__instance.state is MeetingHud.VoteStates.Animating or MeetingHud.VoteStates.Discussion or MeetingHud.VoteStates.Results or MeetingHud.VoteStates.Proceeding
            || witch.IsDead()
            || hasUsedManipulate)
            return;

        if (Gaoler.IsPrisoner(witch))
        {
            ClearManipulateUI(__instance);
            return;
        }

        if (isSelectingManipulateTarget)
        {
            ClearManipulateIcons(__instance);
            return;
        }

        if (!CanShowManipulateButton())
        {
            ClearManipulateUI(__instance);
            return;
        }

        isSelectingManipulateTarget = true;
        if (ManipulateButtonLabel != null)
            ManipulateButtonLabel.text = Cs(Color.green, GetString("Witch.ManipulateButtonCancel"));

        foreach (var pva in __instance.playerStates)
        {
            var player = PlayerById(pva.TargetPlayerId);
            if (player == null || player.IsDead() || pva.AmDead) continue;
            if (Balancer.currentAbilityUser != null
                && player != Balancer.targetplayerleft
                && player != Balancer.targetplayerright)
                continue;

            var template = pva.Buttons.transform.Find("CancelButton").gameObject;
            var targetBox = UObject.Instantiate(template, pva.transform);
            targetBox.name = "WitchManipulateIcon";
            targetBox.SetActive(true);
            targetBox.transform.localPosition = new Vector3(1f, 0.03f, -1f);
            var renderer = targetBox.GetComponent<SpriteRenderer>();
            renderer.sprite = HandleGuesser.targetSprite;
            renderer.color = color;
            var button = targetBox.GetComponent<PassiveButton>();
            button.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            var capturedPva = pva;
            button.OnClick.AddListener((Action)(() => ManipulateTargetOnClick(capturedPva, __instance)));
        }
    }

    private static void ManipulateTargetOnClick(PlayerVoteArea targetPva, MeetingHud __instance)
    {
        if (Guesser.guesserUI != null) return;
        if (witch.IsDead() || hasUsedManipulate || !blockSpelledVote || !canManipulateVote) return;
        if (__instance.state is MeetingHud.VoteStates.Animating or MeetingHud.VoteStates.Discussion or MeetingHud.VoteStates.Results or MeetingHud.VoteStates.Proceeding) return;

        if (Gaoler.IsPrisoner(witch))
        {
            ClearManipulateUI(__instance);
            return;
        }

        var target = PlayerById(targetPva.TargetPlayerId);
        if (target == null || target.IsDead()) return;

        var spelledIds = GetAliveSpelledPlayers()
            .Where(p =>
            {
                var pva = __instance.playerStates.FirstOrDefault(x => x.TargetPlayerId == p.PlayerId);
                return pva != null && !pva.AmDead && !pva.DidVote;
            })
            .Select(p => p.PlayerId)
            .Distinct()
            .ToList();

        if (spelledIds.Count == 0)
        {
            ClearManipulateUI(__instance);
            return;
        }

        var writer = StartRPC(PlayerControl.LocalPlayer, CustomRPC.WitchManipulateVote);
        writer.Write(witch.PlayerId);
        writer.Write(target.PlayerId);
        writer.Write((byte)spelledIds.Count);
        foreach (var id in spelledIds) writer.Write(id);
        writer.EndRPC();

        HandleManipulateVote(witch.PlayerId, target.PlayerId, spelledIds);
    }

    [HarmonyPatch]
    public static class Witch_Patch
    {
        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start)), HarmonyPostfix]
        private static void MeetingStartPostfix(MeetingHud __instance)
        {
            if (IsVoteBlocked(PlayerControl.LocalPlayer))
            {
                if (__instance.SkipVoteButton != null)
                    __instance.SkipVoteButton.gameObject.SetActive(false);
                wasLocalVoteBlockedLastFrame = true;
            }

            if (!CanShowManipulateButton()) return;

            var meetingUI = UObject.FindObjectsOfType<Transform>().FirstOrDefault(x => x.name == "PhoneUI");
            if (meetingUI == null || __instance.playerStates == null || __instance.playerStates.Length == 0) return;

            var buttonTemplate = __instance.playerStates[0].transform.FindChild("votePlayerBase");
            var maskTemplate = __instance.playerStates[0].transform.FindChild("MaskArea");
            var textTemplate = __instance.playerStates[0].NameText;

            var meetingExtraButtonParent = new GameObject("WitchManipulateButtonParent").transform;
            meetingExtraButtonParent.SetParent(meetingUI);
            ManipulateButtonParent = meetingExtraButtonParent.gameObject;

            var meetingExtraButton = UObject.Instantiate(buttonTemplate, meetingExtraButtonParent);
            meetingExtraButton.FindChild("ControllerHighlight")?.gameObject.SetActive(false);
            ManipulateButton = meetingExtraButton.gameObject;

            UObject.Instantiate(maskTemplate, meetingExtraButtonParent);
            ManipulateButtonLabel = UObject.Instantiate(textTemplate, meetingExtraButton);
            meetingExtraButton.GetComponent<SpriteRenderer>().sprite = ShipStatus.Instance.CosmeticsCache.GetNameplate("nameplate_NoPlate").Image;

            meetingExtraButtonParent.localPosition = new Vector3(0, -2.225f, -5);
            meetingExtraButtonParent.localScale = new Vector3(0.55f, 0.55f, 1f);
            ManipulateButtonLabel.alignment = TextAlignmentOptions.Center;
            ManipulateButtonLabel.transform.localPosition = new Vector3(0, 0, ManipulateButtonLabel.transform.localPosition.z);

            var localScale = ManipulateButtonLabel.transform.localScale;
            localScale = new Vector3(
                localScale.x * 1.5f,
                localScale.x * 1.7f,
                localScale.x * 1.7f);
            ManipulateButtonLabel.transform.localScale = localScale;
            ManipulateButtonLabel.text = Cs(color, GetString("Witch.ManipulateButton"));

            var passiveButton = meetingExtraButton.GetComponent<PassiveButton>();
            passiveButton.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            passiveButton.OnClick.AddListener((Action)(() => ToggleManipulateMode(__instance)));

            meetingExtraButtonParent.gameObject.SetActive(false);
            __instance.StartCoroutine(Effects.Lerp(7.27f, new Action<float>(p =>
            {
                if ((int)p == 1 && ManipulateButtonParent != null && CanShowManipulateButton())
                    ManipulateButtonParent.SetActive(true);
            })));
        }

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update)), HarmonyPostfix]
        private static void MeetingUpdatePostfix(MeetingHud __instance)
        {
            var local = PlayerControl.LocalPlayer;
            bool blockedNow = IsVoteBlocked(local);

            if (blockedNow)
            {
                if (__instance.SkipVoteButton != null && __instance.SkipVoteButton.gameObject.activeSelf)
                    __instance.SkipVoteButton.gameObject.SetActive(false);
            }
            else if (wasLocalVoteBlockedLastFrame)
            {
                if (local != null && local.IsAlive()
                    && local.CanUseMeetingAbility()
                    && __instance.state is MeetingHud.VoteStates.NotVoted or MeetingHud.VoteStates.Discussion
                    && !HasManipulatedVote(local.PlayerId))
                {
                    bool skipDisabledByOption =
                        (MeetingHudPatch.IsEmergencyMeetings && ModOption.blockSkippingInEmergencyMeetings == ModOption.NoVoteBehavior.Enable)
                        || (!MeetingHudPatch.IsEmergencyMeetings && ModOption.blockSkippingInGeneralMeetings == ModOption.NoVoteBehavior.Enable)
                        || Balancer.currentAbilityUser != null;

                    if (__instance.SkipVoteButton != null && !skipDisabledByOption)
                    {
                        __instance.SkipVoteButton.gameObject.SetActive(true);
                        __instance.SkipVoteButton.voteComplete = false;
                        if (__instance.state == MeetingHud.VoteStates.NotVoted)
                            __instance.SkipVoteButton.SetEnabled();
                        else
                            __instance.SkipVoteButton.SetDisabled();
                    }

                    if (__instance.playerStates != null)
                    {
                        foreach (var pva in __instance.playerStates)
                        {
                            if (pva != null) pva.voteComplete = false;
                        }
                    }
                }
            }
            wasLocalVoteBlockedLastFrame = blockedNow;

            if (local == witch)
            {
                if (__instance.state is MeetingHud.VoteStates.Results or MeetingHud.VoteStates.Proceeding)
                {
                    if (ManipulateButton != null || isSelectingManipulateTarget)
                        ClearManipulateUI(__instance);
                }
                else if ((ManipulateButton != null || isSelectingManipulateTarget) && !CanShowManipulateButton())
                {
                    ClearManipulateUI(__instance);
                }
            }
        }

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.VotingComplete)), HarmonyPostfix]
        private static void MeetingVotingCompletePostfix(MeetingHud __instance)
        {
            ClearManipulateUI(__instance);
        }

        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.Die)), HarmonyPostfix]
        private static void PlayerDiePostfix(PlayerControl __instance)
        {
            if (!InMeeting || MeetingHud.Instance == null || __instance == null) return;

            var dyingId = __instance.PlayerId;
            if (__instance == witch)
            {
                ClearManipulateUI(MeetingHud.Instance);
                if (AmongUsClient.Instance.AmHost && !deathRestoresVote)
                {
                    _ = new LateTask(() =>
                    {
                        if (AmongUsClient.Instance.AmHost
                            && MeetingHud.Instance != null
                            && MeetingHud.Instance.state is MeetingHud.VoteStates.NotVoted or MeetingHud.VoteStates.Voted)
                        {
                            MeetingHud.Instance.CheckForEndVoting();
                        }
                    }, 0.1f, "WitchDeathCheckEndVoting");
                }
            }

            manipulatedVotes.Remove(dyingId);
            var keysToRemove = manipulatedVotes.Where(kv => kv.Value == dyingId).Select(kv => kv.Key).ToList();
            foreach (var k in keysToRemove) manipulatedVotes.Remove(k);

            foreach (var pva in MeetingHud.Instance.playerStates)
            {
                if (pva.TargetPlayerId != dyingId) continue;
                var manipIcon = pva.transform.FindChild("WitchManipulateIcon");
                if (manipIcon != null) UObject.Destroy(manipIcon.gameObject);
                var shootBtn = pva.transform.FindChild("ShootButton");
                if (shootBtn != null) UObject.Destroy(shootBtn.gameObject);
            }

            if (PlayerControl.LocalPlayer == witch
                && (ManipulateButton != null || isSelectingManipulateTarget)
                && !CanShowManipulateButton())
            {
                ClearManipulateUI(MeetingHud.Instance);
            }
        }

        [HarmonyPatch(typeof(PlayerVoteArea), nameof(PlayerVoteArea.UnsetVote)), HarmonyPrefix]
        private static bool PlayerVoteAreaUnsetVotePrefix(PlayerVoteArea __instance)
        {
            if (__instance != null && manipulatedVotes.TryGetValue(__instance.TargetPlayerId, out var forcedTargetId))
            {
                var voter = PlayerById(__instance.TargetPlayerId);
                var forcedTarget = PlayerById(forcedTargetId);
                if (voter.IsAlive() && forcedTarget.IsAlive() && IsVoteBlocked(voter))
                    return false;
                manipulatedVotes.Remove(__instance.TargetPlayerId);
            }
            return true;
        }

        [HarmonyPatch(typeof(PlayerVoteArea), nameof(PlayerVoteArea.SetHighlighted)), HarmonyPrefix]
        private static void PlayerVoteAreaSetHighlightedPrefix(ref bool value)
        {
            if (value && IsVoteBlocked(PlayerControl.LocalPlayer))
                value = false;
        }

        [HarmonyPatch(typeof(PlayerVoteArea), nameof(PlayerVoteArea.VoteForMe)), HarmonyPrefix]
        private static bool PlayerVoteAreaVoteForMePrefix()
        {
            if (IsVoteBlocked(PlayerControl.LocalPlayer)) return false;
            return true;
        }

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Select)), HarmonyPrefix]
        private static bool MeetingHudSelectPrefix()
        {
            if (PlayerControl.LocalPlayer != null && (Guesser.guesserUI != null || isSelectingManipulateTarget || IsVoteBlocked(PlayerControl.LocalPlayer)))
                return false;
            return true;
        }

        [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.CastVote)), HarmonyPrefix]
        private static bool MeetingHudCastVotePrefix([HarmonyArgument(0)] byte srcPlayerId)
        {
            var voter = PlayerById(srcPlayerId);
            if (IsVoteBlocked(voter)) return false;
            return true;
        }
    }
}
