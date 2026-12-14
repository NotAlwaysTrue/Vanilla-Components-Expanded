using System.Globalization;

namespace VCE_ArmorSystem;

// VCE's OnContentLoaded runs before dependent packages register their armor and items.
[HarmonyPatch(typeof(ContentPackageManager.EnabledPackages), nameof(ContentPackageManager.EnabledPackages.SortContent))]
internal static class ArmorDescriptions
{
    private static readonly List<(ItemPrefab Item, LocalizedString Original, LocalizedString Applied)> changes = [];

    [HarmonyPostfix]
    public static void Apply()
    {
        Restore();
        foreach (var armor in ArmorPrefab.Prefabs)
        {
            if (!ItemPrefab.Prefabs.TryGet(armor.Identifier, out var item)) { continue; }

            var original = item.Description;
            var description = LocalizedString.JoinIfNotNullOrEmpty("\n", original, BuildDetails(armor));
            changes.Add((item, original, description));
            item.Description = description;
        }
    }

    private static string Number(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static LocalizedString AfflictionName(Identifier id)
    {
        var name = AfflictionPrefab.Prefabs.TryGet(id, out var prefab)
            ? prefab.Name
            : TextManager.Get($"afflictionname.{id}", $"afflictiontype.{id}");
        return name.Fallback(id.Value);
    }

    private static LocalizedString BuildDetails(ArmorPrefab armor)
    {
        var level = TextManager.GetWithVariable("vce.armor.level", "[level]", armor.Level.ToString());
        if (armor.ArmorType != ArmorType.None)
        {
            level += " · " + TextManager.Get($"vce.armor.type.{armor.ArmorType}").Fallback(armor.ArmorType.ToString());
        }
        var lines = new List<LocalizedString> { level };
        if (armor.ProtectionAreas.Count > 0)
        {
            var limbs = armor.ProtectionAreas.Select(limb => TextManager.Get(limb.ToString()).Fallback(limb.ToString()));
            lines.Add(TextManager.GetWithVariable("vce.armor.coverage", "[limbs]", LocalizedString.Join(" / ", limbs.ToArray())));
        }

        var targets = armor.TargetsAny ? TextManager.Get("vce.armor.any")
            : armor.Targets.Count == 0 ? TextManager.Get("vce.armor.none")
            : LocalizedString.Join(" / ", armor.Targets.Select(AfflictionName).ToArray());
        lines.Add(TextManager.GetWithVariable("vce.armor.targets", "[targets]", targets));

        if (armor.Resistance != 0f)
        {
            lines.Add(TextManager.GetWithVariables("vce.armor.resistance",
                ("[percent]", Number(armor.Resistance * 100f)),
                ("[levels]", Number(MathF.Floor(armor.Level * armor.Resistance)))));
        }
        if (armor.AfterEffectMultiplier != 1f)
        {
            lines.Add(TextManager.GetWithVariable("vce.armor.damage", "[multiplier]", Number(armor.AfterEffectMultiplier)));
        }
        if (armor.ClampPen) { lines.Add(TextManager.Get("vce.armor.clamp")); }
        if (armor.RicochetChance > 0f)
        {
            // The game rolls a whole number from 1 to 100 and uses a strict level difference check.
            lines.Add(TextManager.GetWithVariables("vce.armor.ricochet",
                ("[chance]", Number(MathF.Floor(armor.RicochetChance * 100f))),
                ("[limit]", (armor.Level + armor.RicochetLevelOverride).ToString())));
        }

        lines.Add(Durability(armor));
        foreach (var correction in armor.Corrections)
        {
            float factor = armor.CorrectionMultiplier * correction.Amount;
            if (factor <= 0f) { continue; }
            var effect = TextManager.GetWithVariables("vce.armor.effect",
                ("[name]", AfflictionName(correction.Affliction)), ("[factor]", Number(factor)));
            if (correction.MultiplyByMaxVitality) { effect += TextManager.Get("vce.armor.vitality"); }
            lines.Add(effect);
        }
        if (armor.PlateCarrier)
        {
            lines.Add(armor.PlatePosition < 0
                ? TextManager.Get("vce.armor.platecarrier")
                : TextManager.GetWithVariable("vce.armor.plateslot", "[slot]", (armor.PlatePosition + 1).ToString()));
        }
        if (armor.MaskHelmet) { lines.Add(TextManager.Get("vce.armor.helmet")); }
        return LocalizedString.Join("\n", lines);
    }

    private static LocalizedString Durability(ArmorPrefab armor)
    {
        if (armor.IgnoreDamage || armor.MaxHits <= 0 || armor.ArmorType == ArmorType.None
            || (armor.ArmorType == ArmorType.Custom && armor.CustomDamageDivisor <= 0f))
        {
            return TextManager.Get("vce.armor.nowear");
        }

        var wear = TextManager.GetWithVariable("vce.armor.hits", "[hits]", armor.MaxHits.ToString());
        if (armor.MaxCondition > 0f)
        {
            wear += " · " + TextManager.GetWithVariable("vce.armor.condition", "[condition]", Number(armor.MaxCondition));
        }
        if (armor.ArmorType == ArmorType.Custom)
        {
            wear += " · " + TextManager.GetWithVariable("vce.armor.divisor", "[divisor]", Number(armor.CustomDamageDivisor));
        }
        return wear;
    }

    public static void Restore()
    {
        foreach (var (item, original, applied) in changes)
        {
            // Leave a later replacement by another mod intact.
            if (ReferenceEquals(item.Description, applied)) { item.Description = original; }
        }
        changes.Clear();
    }
}
