namespace TheOtherRoles.Objects;

/// <summary>
/// 毒蛇的酸液溶解尸体控制器，按原版 ViperDeadBody 的三阶段比例（&gt;0.8、0.3~0.8、&lt;=0.3）推进溶解，
/// 溶解期间尸体仍可报告；归零后销毁尸体、隐藏死者宠物并清理拖拽/追踪关联。
/// </summary>
public sealed class ViperDissolveBody : CustomObjectBase<ViperDissolveBody>
{
    private static readonly Sprite AcidStage0Sprite = new ResourceSprite("ViperAcidStage0.png", 190f);
    private static readonly Sprite AcidStage1Sprite = new ResourceSprite("ViperAcidStage1.png", 190f);
    private static readonly Sprite AcidStage2Sprite = new ResourceSprite("ViperAcidStage2.png", 190f);

    private static readonly Color AcidTint = new(0.28f, 0.90f, 0.18f, 0.85f);

    public DeadBody DeadBody { get; private set; }
    public PlayerControl Target { get; private set; }

    private readonly float maxDissolveTime;
    private float dissolveCurrentTime;
    private int dissolveStage;
    private bool finished;

    public ViperDissolveBody(PlayerControl killer, PlayerControl target, DeadBody deadBody, float maxTime) : base(killer)
    {
        DeadBody = deadBody;
        Target = target;
        maxDissolveTime = Math.Max(0f, maxTime);
        dissolveCurrentTime = maxDissolveTime;
        dissolveStage = 0;

        GameObject.name = $"ViperDissolveBody {Id}";
        GameObject.layer = deadBody.gameObject.layer;
        GameObject.transform.SetParent(deadBody.transform, false);
        GameObject.transform.localPosition = new Vector3(0f, -0.05f, -0.002f);
        GameObject.transform.localScale = Vector3.one * 0.55f;

        Renderer.sprite = AcidStage0Sprite;
        Renderer.color = Color.white;
        if (deadBody.bloodSplatter != null)
            deadBody.bloodSplatter.color = AcidTint;

        GameObject.SetActive(true);
        IsActive = true;
    }

    public static bool HasFor(DeadBody body)
        => body != null && AllObjects.Any(x => x != null && x.DeadBody == body);

    public override void Update()
    {
        if (finished) return;

        if (DeadBody == null || DeadBody.gameObject == null || DeadBody.Reported || InMeeting)
        {
            Destroy();
            return;
        }

        // 等待原版 KillAnimation.CoPerformKill 播放完并将 deadBody.enabled 置为 true 后再开始计时/溶解，
        // 避免动画未结束就销毁 DeadBody 导致 CoPerformKill 抛空引用并永久锁死毒蛇镜头。
        if (!DeadBody.enabled) return;

        if (maxDissolveTime <= 0f)
        {
            FinishDissolve();
            return;
        }

        dissolveCurrentTime -= Time.deltaTime;
        if (dissolveCurrentTime <= 0f)
        {
            FinishDissolve();
            return;
        }

        var ratio = Mathf.Clamp01(dissolveCurrentTime / maxDissolveTime);
        var pulse = 1f + 0.04f * Mathf.Sin(Time.time * 8f);

        if (ratio > 0.8f)
        {
            // 阶段 0（0% ~ 20% 进度）：新鲜酸液泼洒扩展
            var t = (1f - ratio) / 0.2f;
            if (GameObject != null) GameObject.transform.localScale = Vector3.one * Mathf.Lerp(0.55f, 1f, t);
            SetBodyAlpha(1f);
        }
        else if (ratio > 0.3f)
        {
            // 阶段 1（20% ~ 70% 进度）：酸液沸腾，尸体逐步融化
            if (dissolveStage != 1)
            {
                dissolveStage = 1;
                if (Renderer != null) Renderer.sprite = AcidStage1Sprite;
            }

            var t = (0.8f - ratio) / 0.5f;
            SetBodyAlpha(Mathf.Lerp(1f, 0.35f, t));
            if (DeadBody.bloodSplatter != null)
                DeadBody.bloodSplatter.color = AcidTint.SetAlpha(Mathf.Lerp(0.85f, 0f, t));
            if (GameObject != null) GameObject.transform.localScale = Vector3.one * pulse;
        }
        else
        {
            // 阶段 2（70% ~ 100% 进度）：仅剩酸液与骸骨，末段淡出消失
            if (dissolveStage != 2)
            {
                dissolveStage = 2;
                if (Renderer != null) Renderer.sprite = AcidStage2Sprite;
            }

            var t = (0.3f - ratio) / 0.3f;
            SetBodyAlpha(Mathf.Lerp(0.35f, 0f, t));
            if (DeadBody.bloodSplatter != null)
                DeadBody.bloodSplatter.color = Color.clear;

            if (ratio < 0.15f)
            {
                var fade = Mathf.Clamp01(ratio / 0.15f);
                if (Renderer != null) Renderer.color = Color.white.SetAlpha(fade);
                if (GameObject != null) GameObject.transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, fade);
            }
            else if (GameObject != null)
            {
                GameObject.transform.localScale = Vector3.one * pulse;
            }
        }
    }

    public override void OnMeetingStart()
    {
        Destroy();
    }

    private void SetBodyAlpha(float alpha)
    {
        if (DeadBody?.bodyRenderers == null) return;
        foreach (var sr in DeadBody.bodyRenderers)
        {
            if (sr == null) continue;
            sr.color = sr.color.SetAlpha(alpha);
        }
    }

    private void FinishDissolve()
    {
        if (finished) return;
        finished = true;

        var body = DeadBody;
        var target = Target;
        var owner = Owner;

        if (body != null)
        {
            if (body.myCollider != null) body.myCollider.enabled = false;
            body.Reported = true;

            if (Undertaker.dragedBody == body)
                Undertaker.dragedBody = null;

            if (Jester.dragedBodys != null && Jester.dragedBodys.Count > 0)
            {
                foreach (var key in Jester.dragedBodys.Where(kv => kv.Value == body).Select(kv => kv.Key).ToArray())
                    Jester.dragedBodys.Remove(key);
            }
        }

        if (target != null)
        {
            if (Alchemyst.futureDeadBodies != null)
            {
                var entry = Alchemyst.futureDeadBodies.Find(x => x.Item1.Player.PlayerId == target.PlayerId)?.Item1;
                if (entry != null) entry.wasCleaned = true;
            }

            Viper.HideVictimPet(target);
        }

        if (AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost)
            GameDataManager.RecordEvent("ViperBodyDissolved", owner?.PlayerId, target?.PlayerId);

        var bodyObj = body != null ? body.gameObject : null;
        DeadBody = null;
        Destroy();
        if (bodyObj != null) UObject.Destroy(bodyObj);
    }
}
