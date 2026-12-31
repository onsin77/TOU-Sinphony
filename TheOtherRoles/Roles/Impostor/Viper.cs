namespace TheOtherRoles.Roles.Impostor;

public static class Viper
{
    public static PlayerControl Player;
    public static Color color = Palette.ImpostorRed;

    public static float dissolveTime = 15f;
    public static float extraCooldown = 5f;

    public static bool ignoreBait = true;
    public static bool ignoreVip = true;
    public static bool ignoreBloody = true;

    public static bool ignoreVeteran = true;
    public static bool ignoreMedic = true;
    public static bool ignoreDreamcatcher = true;

    private static bool pendingDoubleCooldown;
    private static readonly HashSet<byte> hiddenPetPlayerIds = new();

    public static void SetPendingDoubleCooldown(bool value)
    {
        pendingDoubleCooldown = value;
    }

    public static bool ConsumeDoubleCooldown()
    {
        var value = pendingDoubleCooldown;
        pendingDoubleCooldown = false;
        return value;
    }

    public static void ClearPendingDoubleCooldown()
    {
        pendingDoubleCooldown = false;
    }

    /// <summary>模拟原版 CosmeticsLayer.HidePetViper：尸体溶解完毕后隐藏死者宠物，避免暴露尸体位置。</summary>
    public static void HideVictimPet(PlayerControl victim)
    {
        if (victim?.cosmetics?.CurrentPet == null) return;
        victim.cosmetics.CurrentPet.gameObject.SetActive(false);
        hiddenPetPlayerIds.Add(victim.PlayerId);
    }

    public static void RestoreHiddenPet(PlayerControl player)
    {
        if (player == null || !hiddenPetPlayerIds.Remove(player.PlayerId)) return;
        if (player.cosmetics?.CurrentPet != null)
            player.cosmetics.CurrentPet.gameObject.SetActive(true);
    }

    public static void RestoreHiddenPets()
    {
        if (hiddenPetPlayerIds.Count == 0) return;
        foreach (var id in hiddenPetPlayerIds.ToArray())
        {
            var player = PlayerById(id);
            if (player?.cosmetics?.CurrentPet != null)
                player.cosmetics.CurrentPet.gameObject.SetActive(true);
        }
        hiddenPetPlayerIds.Clear();
    }

    public static void OnRoundStart()
    {
        RestoreHiddenPets();
        ClearPendingDoubleCooldown();
    }

    public static void ClearAndReload()
    {
        clearAndReload();
    }

    public static void clearAndReload()
    {
        RestoreHiddenPets();
        Player = null;
        pendingDoubleCooldown = false;

        dissolveTime = Math.Max(0f, CustomOptionHolder.viperDissolveTime.GetFloat());
        extraCooldown = Math.Max(0f, CustomOptionHolder.viperExtraCooldown.GetFloat());

        ignoreBait = CustomOptionHolder.viperIgnoreBait.GetBool();
        ignoreVip = CustomOptionHolder.viperIgnoreVip.GetBool();
        ignoreBloody = CustomOptionHolder.viperIgnoreBloody.GetBool();

        ignoreVeteran = CustomOptionHolder.viperIgnoreVeteran.GetBool();
        ignoreMedic = CustomOptionHolder.viperIgnoreMedic.GetBool();
        ignoreDreamcatcher = CustomOptionHolder.viperIgnoreDreamcatcher.GetBool();
    }
}
