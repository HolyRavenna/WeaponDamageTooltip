using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Bricks;
using Kingmaker.ElementsSystem.ContextData;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.RuleSystem.Rules.Modifiers;
using Kingmaker.UI.Common;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Mechanics.Damage;
using Kingmaker.Utility.StatefulRandom;
using Owlcat.Runtime.UI.Tooltips;

namespace WeaponDamageTooltip
{
  /// <summary>
  /// Hover tooltip listing every damage modifier the selected character gets with this weapon,
  /// in the order the game applies them:
  /// ((base + flat) × (1 + percent) × multipliers + extra flat) × extra multipliers.
  /// </summary>
  internal class DamageBreakdownTooltip : TooltipBaseTemplate
  {
    private readonly ItemEntityWeapon m_Weapon;
    private readonly BaseUnitEntity m_Unit;
    // Set for an ability row: damage with that ability (its own bonuses), plus a short summary on top.
    private readonly AbilityData m_Ability;
    private readonly string m_AbilityName;
    private readonly List<(string name, string value)> m_Summary;
    private readonly List<ITooltipBrick> m_Body = new List<ITooltipBrick>();
    private string m_Title = "Damage breakdown";

    private DamageBreakdownTooltip(ItemEntityWeapon weapon, BaseUnitEntity unit, AbilityData ability = null,
      string abilityName = null, List<(string name, string value)> summary = null)
    {
      m_Weapon = weapon;
      m_Unit = unit;
      m_Ability = ability;
      m_AbilityName = abilityName;
      m_Summary = summary;
    }

    /// <summary>Breakdown for one weapon ability (ability may be null: then the weapon's plain damage).</summary>
    public static DamageBreakdownTooltip Create(ItemEntityWeapon weapon, BaseUnitEntity unit, AbilityData ability,
      string abilityName, List<(string name, string value)> summary) =>
      new DamageBreakdownTooltip(weapon, unit, ability, abilityName, summary);

    /// <summary>Returns null when there is no weapon entity or no character to calculate for.</summary>
    public static DamageBreakdownTooltip TryCreate(ItemEntity item)
    {
      if (!(item is ItemEntityWeapon weapon))
        return null;
      var unit = item.Owner as BaseUnitEntity ?? UIUtility.GetCurrentSelectedUnit();
      return unit == null ? null : new DamageBreakdownTooltip(weapon, unit);
    }

    public override void Prepare(TooltipTemplateType type)
    {
      m_Body.Clear();
      try
      {
        DamageData damage;
        using (ContextData<DisableStatefulRandomContext>.Request())
          damage = (m_Ability != null ? m_Ability.GetWeaponStats() : m_Weapon.GetWeaponStats(m_Unit))?.ResultDamage;
        m_Title = string.IsNullOrEmpty(m_AbilityName)
          ? $"Damage breakdown: {m_Unit.CharacterName}"
          : $"{m_AbilityName}: {m_Unit.CharacterName}";
        if (m_Summary != null && m_Summary.Count > 0)
        {
          foreach (var (name, value) in m_Summary)
            Row(name, value);
          m_Body.Add(new TooltipBrickSeparator(TooltipBrickElementType.Small));
        }
        if (damage == null)
        {
          m_Body.Add(new TooltipBrickText("No damage data for this weapon."));
          return;
        }
        Build(damage);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to build damage breakdown: {e}");
        m_Body.Clear();
        m_Body.Add(new TooltipBrickText("Could not calculate the damage breakdown."));
      }
    }

    private void Build(DamageData damage)
    {
      // 1. Weapon base damage and anything that shifts only the min or max.
      m_Body.Add(new TooltipBrickTitle("Weapon", TooltipTitleType.H3));
      Row("Base damage", $"{damage.MinValueBase}-{damage.MaxValueBase}");
      foreach (var mod in damage.MinValueModifiers.List)
        Row($"Min damage: {Source(mod)}", Signed(mod.Value));
      foreach (var mod in damage.MaxValueModifiers.List)
        Row($"Max damage: {Source(mod)}", Signed(mod.Value));

      // 2. Modifiers on the whole damage roll, grouped the way the game applies them.
      var mods = damage.Modifiers;
      Section("Flat bonuses", mods.ValueModifiersList, m => Signed(m.Value));
      Section("Percent bonuses", mods.PercentModifiersList, m => Signed(m.Value) + "%");
      Section("Multipliers", mods.PercentMultipliersList, m => Multiplier(m.Value));
      Section("Flat bonuses (after multipliers)", mods.ValueModifiersExtraList, m => Signed(m.Value));
      Section("Final multipliers", mods.PercentMultipliersExtraList, m => Multiplier(m.Value));

      // 3. Penetration, which reduces the target's armour absorption.
      Section("Penetration", damage.Penetration.AllModifiersList, m => Signed(m.Value));

      // 4. Result, before the target's armour and before crits.
      m_Body.Add(new TooltipBrickSeparator(TooltipBrickElementType.Small));
      int min = damage.MinInitialValue, max = damage.MaxInitialValue;
      Row("Total damage", $"{min}-{max}");
      Row("Average", ((min + max) / 2.0).ToString("0.#", CultureInfo.InvariantCulture));
      Row("Total penetration", damage.Penetration.Value.ToString(CultureInfo.InvariantCulture));

      m_Body.Add(new TooltipBrickText(
        "Before the target's armour and critical hits. Bonuses that depend on the target or the situation "
        + "(e.g. against certain enemies, flanking, buffs that trigger on attack) only apply in combat and "
        + "aren't shown here.",
        TooltipTextType.Italic));
    }

    private void Section(string title, IEnumerable<Modifier> modifiers, Func<Modifier, string> format)
    {
      var list = modifiers?.Where(m => m.Value != 0).ToList();
      if (list == null || list.Count == 0)
        return;
      m_Body.Add(new TooltipBrickTitle(title, TooltipTitleType.H3));
      foreach (var mod in list)
        Row(Source(mod), format(mod));
    }

    private void Row(string name, string value) => m_Body.Add(new TooltipBrickIconStatValue(name, value));

    private static string Source(Modifier mod)
    {
      var text = StatModifiersBreakdown.GetBonusSourceText(mod);
      return string.IsNullOrWhiteSpace(text) ? mod.Descriptor.ToString() : text;
    }

    private static string Signed(int value) => value > 0 ? $"+{value}" : value.ToString(CultureInfo.InvariantCulture);

    private static string Multiplier(int percent) =>
      "×" + (percent / 100.0).ToString("0.##", CultureInfo.InvariantCulture);

    public override IEnumerable<ITooltipBrick> GetHeader(TooltipTemplateType type)
    {
      yield return new TooltipBrickTitle(m_Title, TooltipTitleType.H2);
    }

    public override IEnumerable<ITooltipBrick> GetBody(TooltipTemplateType type) => m_Body;
  }
}
