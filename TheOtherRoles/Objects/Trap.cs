using TheOtherRoles.Attributes;

namespace TheOtherRoles.Objects;

public class Trap : NetworkCustomObject
{
    static Trap()
    {
        Register<Trap>((pos, payload) => OwnerFrom(payload) is { } owner ? new Trap(owner, pos) : null);
    }

    // 同一玩家可能同时踩中多个陷阱：用引用计数冻结，避免一个陷阱到期就把还在另一个陷阱里的玩家放开。
    private static readonly Dictionary<byte, int> activeFreezeCounts = new();
    private static readonly Dictionary<byte, bool> moveableBeforeTrapFreeze = new();

    public List<PlayerControl> trapped = new();
    private readonly HashSet<byte> activeFrozenTargets = new();

    private static Sprite trapSprite = new ResourceSprite("Trapper_Trap_Ingame.png", 300);
    private Arrow arrow = new(Color.blue);
    private int neededCount = Trapper.trapCountToReveal;
    public bool revealed;
    public bool triggerable;
    private int usedCount;
    private string room;

    public GameObject ArrowObject => arrow?.arrow;

    public Trap(PlayerControl player, Vector3 pos) : base(player)
    {
        GameObject.layer = 11;
        GameObject.name = "Trap " + Id;
        var position = new Vector3(pos.x, pos.y, (pos.y / 1000f) + 0.001f);
        GameObject.transform.position = position;
        neededCount = Trapper.trapCountToReveal;

        Renderer.sprite = trapSprite;
        Renderer.color = Color.white * new Vector4(1, 1, 1, 0.5f);
        arrow.Update(position);
        arrow.arrow.SetActive(false);
        GameObject.SetActive(false);
        if (PlayerControl.LocalPlayer == player) GameObject.SetActive(true);

        var lastRoom = FastDestroyableSingleton<HudManager>.Instance?.roomTracker?.LastRoom?.RoomId ?? null;
        room = lastRoom != null ? FastDestroyableSingleton<TranslationController>.Instance.GetString((SystemTypes)lastRoom) : "室外";

        _ = new LateTask(() =>
        {
            if (GameObject == null || Renderer == null) return;
            triggerable = true;
            Renderer.color = Color.white;
        }, 5f);
    }

    public override void OnMeetingStart()
    {
        // 会议开始时清空冻结计数（不主动把 moveable 设为 true，避免在会议中解锁移动）
        foreach (var playerId in activeFrozenTargets.ToArray())
        {
            if (activeFreezeCounts.TryGetValue(playerId, out var count))
            {
                if (count > 1) activeFreezeCounts[playerId] = count - 1;
                else
                {
                    activeFreezeCounts.Remove(playerId);
                    moveableBeforeTrapFreeze.Remove(playerId);
                }
            }
        }
        activeFrozenTargets.Clear();
        if (arrow?.arrow != null) arrow.arrow.SetActive(false);
    }

    public override void OnDestroy()
    {
        try
        {
            // 陷阱被清除时立即解冻，避免玩家卡在原地直到超时（甚至永久卡住）
            foreach (var playerId in activeFrozenTargets.ToArray())
                ReleaseTarget(playerId);
            trapped.Clear();
            arrow?.arrow?.Destroy();
        }
        catch { }
        base.OnDestroy();
    }

    public static void clearRevealedTraps()
    {
        var trapsToClear = AllObjects.OfType<Trap>().Where(x => x.revealed).ToArray();
        foreach (var t in trapsToClear)
        {
            t.Destroy();
        }
    }

    public static void triggerTrap(byte targetId, ushort trapId)
    {
        var t = Find<Trap>(trapId);
        var target = PlayerById(targetId);
        if (t == null || target == null || t.trapped.Contains(target)) return;

        t.triggerable = false;
        if (Trapper.trapper == null)
        {
            t.Destroy();
            return;
        }

        t.usedCount++;
        if (AmongUsClient.Instance.AmHost) GameDataManager.RecordEvent("TrapTriggered", t.Owner?.PlayerId, targetId, t.usedCount);
        if (targetId == PlayerControl.LocalPlayer.PlayerId || targetId == Trapper.trapper?.PlayerId)
        {
            SoundEffectsManager.Play("trapperTrap");
        }

        t.FreezeTarget(target);
        target.NetTransform.Halt();
        if (PlayerControl.LocalPlayer.PlayerId == t.Owner?.PlayerId) t.arrow.arrow.SetActive(true);

        t.trapped.Add(target);

        if (t.usedCount == t.neededCount) t.revealed = true;

        if (t.revealed && Trapper.trapper != null && (PlayerControl.LocalPlayer == t.Owner || CanSeeGhostInfo))
        {
            var message = $"陷阱 {t.room} 日志: \n";
            t.trapped = t.trapped.OrderBy(x => rnd.Next()).ToList();
            message = t.trapped.Aggregate(message, (current, p) => current + Trapper.infoType switch
            {
                0 => RoleInfo.GetRolesString(p, false, false, false) + "\n",
                1 when (p.IsEvilNeutral() || p.IsKillerNeutral() || p.IsImpostor()) ^ Vortox.Reversal => "邪恶职业 \n",
                1 => "善良职业 \n",
                _ => p.Data.PlayerName + "\n"
            });

            FastDestroyableSingleton<HudManager>.Instance.Chat.AddChat(Trapper.trapper, $"{message}");
        }

        _ = new LateTask(() =>
        {
            if (t.GameObject == null || InMeeting) return;
            if (!t.activeFrozenTargets.Contains(targetId)) return;

            t.ReleaseTarget(targetId);
            if (t.arrow?.arrow != null) t.arrow.arrow.SetActive(false);
            t.triggerable = true;
        }, Trapper.trapDuration);
    }

    public override void Update()
    {
        // 效颦者借用期间，原始设陷师的旧陷阱不应继续显示或触发
        if (Imitator.IsImitating(Trapper.trapper, RoleId.Trapper) && Owner != Trapper.trapper)
        {
            GameObject.SetActive(false);
            return;
        }

        var player = PlayerControl.LocalPlayer;
        if (arrow.arrow.active) arrow.Update();

        var canSee = CanSeeGhostInfo || player == Owner || trapped.Any(x => x.PlayerId == player.PlayerId);
        GameObject.SetActive(canSee);

        if (revealed || !triggerable || trapped.Any(x => x.PlayerId == player.PlayerId)) return;

        if (player.inVent || !player.CanMove) return;
        var distance = Vector2.Distance(GameObject.transform.position, player.GetTruePosition());
        if (distance < 0.6f)
        {
            if (!revealed && player.PlayerId != Owner?.PlayerId && player.IsAlive())
            {
                var writer = StartRPC(CustomRPC.TriggerTrap);
                writer.Write(player.PlayerId);
                writer.Write(NetworkId);
                writer.EndRPC();
                triggerTrap(player.PlayerId, NetworkId);
            }
        }
    }

    private void FreezeTarget(PlayerControl target)
    {
        if (target == null || !activeFrozenTargets.Add(target.PlayerId)) return;

        if (activeFreezeCounts.TryGetValue(target.PlayerId, out var count))
        {
            activeFreezeCounts[target.PlayerId] = count + 1;
        }
        else
        {
            activeFreezeCounts[target.PlayerId] = 1;
            moveableBeforeTrapFreeze[target.PlayerId] = target.moveable;
        }
        target.moveable = false;
    }

    private void ReleaseTarget(byte playerId)
    {
        if (!activeFrozenTargets.Remove(playerId) || !activeFreezeCounts.TryGetValue(playerId, out var count)) return;

        if (count > 1)
        {
            activeFreezeCounts[playerId] = count - 1;
            return;
        }

        activeFreezeCounts.Remove(playerId);
        var moveable = moveableBeforeTrapFreeze.TryGetValue(playerId, out var before) && before;
        moveableBeforeTrapFreeze.Remove(playerId);

        var target = PlayerById(playerId);
        if (target != null && !InMeeting && ExileController.Instance == null && !KillTrap.isTrapped(target))
            target.moveable = moveable;
    }

    [OnGameStart, OnGameEnd]
    public static void ResetFreezeState()
    {
        activeFreezeCounts.Clear();
        moveableBeforeTrapFreeze.Clear();
    }
}
