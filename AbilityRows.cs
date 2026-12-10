using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks;
using Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.AbilityPattern;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Bricks;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Utils;
using Kingmaker.ElementsSystem.ContextData;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UI.Common;
using Kingmaker.UI.Models.Tooltip;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility.StatefulRandom;
using Owlcat.Runtime.UI.Tooltips;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WeaponDamageTooltip
{
  /// <summary>
  /// Weapon ability rows ("Single Shot / Cost --- 1 AP") become: icon, pattern (single-target attacks
  /// get a one-cell pattern), then the ability name in small print above the AP cost and the average
  /// damage of that ability, centred on the icon. Hovering the text shows the damage breakdown.
  /// </summary>
  internal static class AbilityRows
  {
    private sealed class RowInfo
    {
      public TooltipBaseTemplate Hover;
    }

    // The title values object travels unchanged from the brick into the view model, so it marks our rows.
    private static readonly ConditionalWeakTable<TooltipBrickIconPattern.TextFieldValues, RowInfo> Rows =
      new ConditionalWeakTable<TooltipBrickIconPattern.TextFieldValues, RowInfo>();

    private static readonly AccessTools.FieldRef<TooltipBrickIconPattern, Sprite> BrickIcon =
      AccessTools.FieldRefAccess<TooltipBrickIconPattern, Sprite>("m_Icon");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPattern, TooltipBrickIconPattern.TextFieldValues> BrickTitle =
      AccessTools.FieldRefAccess<TooltipBrickIconPattern, TooltipBrickIconPattern.TextFieldValues>("m_TitleValues");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPattern, TooltipBrickIconPattern.TextFieldValues> BrickSecondary =
      AccessTools.FieldRefAccess<TooltipBrickIconPattern, TooltipBrickIconPattern.TextFieldValues>("m_SecondaryValues");

    /// <summary>Rewrites the weapon's ability rows. Returns false when no row was rewritten.</summary>
    public static bool Apply(List<ITooltipBrick> bricks, ItemTooltipData data, ItemEntity item, DamageStats weaponStats)
    {
      var abilities = data.Abilities
        .Where(a => a?.BlueprintAbility != null && !a.BlueprintAbility.HiddenInUI)
        .ToList();
      if (abilities.Count == 0) return false;

      bool any = false;
      foreach (var brick in bricks.OfType<TooltipBrickIconPattern>())
      {
        // The game adds one row per visible ability, in order; the icon confirms the match.
        var icon = BrickIcon(brick);
        var ability = abilities.FirstOrDefault(a => a.Icon == icon);
        if (ability == null) continue;
        abilities.Remove(ability);

        var title = BrickTitle(brick);
        if (title == null) continue;
        var secondary = BrickSecondary(brick);

        AbilityDamage damage = null;
        try
        {
          damage = AbilityDamage.TryCalculate(ability, item, weaponStats);
        }
        catch (Exception e)
        {
          Main.Log?.Error($"Failed to calculate damage of {ability.Name}: {e}");
        }

        string ap = !string.IsNullOrEmpty(secondary?.Value) ? secondary.Value : ability.CostAP;
        // Small name on top; <pos> puts the damage into the same column in every row.
        title.Text = $"<size=75%><color=#5a5a5a>{ability.Name}</color></size>\n<b>{ap}</b>"
          + (damage != null ? $"<pos=3.2em>{damage.RowText}" : "");
        if (secondary != null)
        {
          secondary.Text = null;
          secondary.Value = null;
        }
        Rows.Remove(title);
        Rows.Add(title, new RowInfo { Hover = damage?.Hover });
        any = true;
      }
      return any;
    }

    // ViewModel is protected on the game's view base class.
    private static TooltipBrickIconPatternVM VmOf(TooltipBrickIconPatternView view) =>
      Traverse.Create(view).Property("ViewModel").GetValue<TooltipBrickIconPatternVM>();

    public static bool IsOurs(TooltipBrickIconPatternView view)
    {
      var values = VmOf(view)?.TitleValues;
      return values != null && Rows.TryGetValue(values, out _);
    }

    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, TextMeshProUGUI> TitleText =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, TextMeshProUGUI>("m_TitleText");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, AbilityPatternView> PatternView =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, AbilityPatternView>("m_AbilityPatternView");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, Image> SkillIcon =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, Image>("m_SkillIcon");

    // Original child alignment of the row and text block layout groups (pooled views are shared).
    private static readonly Dictionary<HorizontalOrVerticalLayoutGroup, TextAnchor> Alignments =
      new Dictionary<HorizontalOrVerticalLayoutGroup, TextAnchor>();

    private static void CenterVertically(HorizontalOrVerticalLayoutGroup group, bool center)
    {
      if (group == null) return;
      if (!Alignments.TryGetValue(group, out var original))
        Alignments[group] = original = group.childAlignment;
      // Keep the horizontal part (left/center/right), switch the vertical part to middle.
      var wanted = center ? (TextAnchor)(3 + (int)original % 3) : original;
      if (group.childAlignment != wanted)
        group.childAlignment = wanted;
    }

    // Pooled views are re-bound for other rows: remember the title's own margin and hover setting.
    private static readonly Dictionary<TMP_Text, (Vector4 margin, bool raycast)> TitleDefaults =
      new Dictionary<TMP_Text, (Vector4, bool)>();

    /// <summary>
    /// Called after every binding of an ability row view (after the icons were shrunk). Resets what a
    /// previous binding changed; for our rows it keeps the text column aligned when the ability has
    /// no pattern, and puts the damage breakdown on the text's hover.
    /// </summary>
    public static void StyleView(TooltipBrickIconPatternView view)
    {
      var title = TitleText(view);
      if (title == null) return;
      if (!TitleDefaults.TryGetValue(title, out var defaults))
        TitleDefaults[title] = defaults = (title.margin, title.raycastTarget);
      title.margin = defaults.margin;
      title.raycastTarget = defaults.raycast;

      var vm = VmOf(view);
      var values = vm?.TitleValues;
      RowInfo info = null;
      bool ours = values != null && Rows.TryGetValue(values, out info);

      // Centre the text on the icon: the row places its blocks at the top by default.
      var skill = SkillIcon(view);
      var rowContainer = skill != null ? IconShrinker.FindBlock(skill.transform, view.transform)?.parent : null;
      if (rowContainer != null)
      {
        CenterVertically(rowContainer.GetComponent<HorizontalOrVerticalLayoutGroup>(), ours);
        var textBlock = title.transform;
        while (textBlock != null && textBlock.parent != rowContainer) textBlock = textBlock.parent;
        if (textBlock != null)
          CenterVertically(textBlock.GetComponent<HorizontalOrVerticalLayoutGroup>(), ours);
      }
      if (!ours) return;

      // Single-target attacks have a one-cell pattern, which the game hides: draw it anyway, so the
      // row shows "one target" where other abilities show their area or scatter pattern.
      var pattern = PatternView(view);
      if (pattern != null && !pattern.gameObject.activeSelf && vm.PatternData?.PatternCells.Count == 1)
      {
        Traverse.Create(pattern).Method("DrawCells").GetValue();
        pattern.gameObject.SetActive(true);
      }

      // Still no pattern: the text would move left into the pattern's place, so keep that space empty.
      var block = pattern != null ? IconShrinker.FindBlock(pattern.transform, view.transform) : null;
      if (block != null && block != view.transform && (!pattern.gameObject.activeSelf || !block.gameObject.activeSelf))
      {
        var layout = block.GetComponent<LayoutElement>();
        var group = block.parent != null ? block.parent.GetComponent<HorizontalOrVerticalLayoutGroup>() : null;
        float width = (layout != null ? Mathf.Max(layout.preferredWidth, layout.minWidth) : 0f)
          + (group != null ? group.spacing : 0f);
        if (width > 0f)
          title.margin = defaults.margin + new Vector4(width, 0f, 0f, 0f);
      }

      if (info.Hover != null)
      {
        title.raycastTarget = true;
        IDisposable handler = title.SetTooltip(info.Hover);
        // Tie the hover to this binding, like the game does for its own row elements.
        Traverse.Create(view).Method("AddDisposable", new[] { typeof(IDisposable) }).GetValue(handler);
      }
    }
  }

  /// <summary>Average damage of one weapon ability for the selected character.</summary>
  internal sealed class AbilityDamage
  {
    public string RowText;
    public TooltipBaseTemplate Hover;

    public static AbilityDamage TryCalculate(UIUtilityItem.UIAbilityData ability, ItemEntity item, DamageStats weaponStats)
    {
      var weapon = item as ItemEntityWeapon ?? ability.Weapon;
      var unit = weapon?.Owner as BaseUnitEntity ?? UIUtility.GetCurrentSelectedUnit();
      var blueprint = ability.BlueprintAbility;

      using (ContextData<DisableStatefulRandomContext>.Request())
      {
        double min, max;
        AbilityData abilityData = null;
        if (weapon != null && unit != null)
        {
          // Same setup the game uses for the tooltip's ability data, so ability-specific bonuses count.
          abilityData = new AbilityData(blueprint, unit) { OverrideWeapon = weapon };
          int slot = weapon.Blueprint.WeaponAbilities.Select(w => w.Ability).ToList().IndexOf(blueprint);
          abilityData.ItemSlotIndex = Math.Max(0, slot);
          var damage = abilityData.GetWeaponStats()?.ResultDamage;
          if (damage == null) return null;
          min = Math.Max(0, damage.MinValue);
          max = Math.Max(0, damage.MaxValue);
        }
        else
        {
          // No weapon or character (e.g. some vendor views): the weapon damage from the tooltip.
          min = max = weaponStats.AveragePerHit;
        }
        if (max <= 0) return null;

        double perHit = (min + max) / 2.0;
        int shots = blueprint.IsBurst ? Math.Max(1, abilityData?.BurstAttacksCount ?? ability.BurstAttacksCount) : 1;
        var summary = new List<(string name, string value)>();
        string row;

        if (shots > 1)
        {
          BurstAccuracy.Result? accuracy = null;
          if (abilityData != null && abilityData.IsScatter)
            accuracy = BurstAccuracy.FromAbility(unit, abilityData, shots);

          if (accuracy is BurstAccuracy.Result a)
          {
            double expected = perHit * a.ExpectedShotsOnTarget;
            row = Value(expected) + Note($"avg dmg  ~{Format(a.ExpectedShotsOnTarget)}/{shots} hits");
            summary.Add(("Average damage per burst", Format(expected)));
            summary.Add(("Shots flying at the target", $"~{Format(a.ExpectedShotsOnTarget)} of {shots}"));
            summary.Add(("Chance: first shot", a.FirstShotChance + "%"));
            summary.Add(("Chance: each later shot (recoil)", a.FollowUpShotChance + "%"));
            summary.Add(("Average damage per hit", Format(perHit)));
            summary.Add(("If every shot hits", Format(perHit * shots)));
          }
          else
          {
            row = Value(perHit * shots) + Note($"avg dmg  {shots} hits");
            summary.Add(("Average damage, all hits", Format(perHit * shots)));
            summary.Add(("Hits", shots.ToString(CultureInfo.InvariantCulture)));
            summary.Add(("Average damage per hit", Format(perHit)));
          }
        }
        else
        {
          bool area = abilityData?.GetPatternSettings()?.Pattern != null;
          row = Value(perHit) + Note(area ? "avg dmg per target" : "avg dmg");
          summary.Add((area ? "Average damage per target" : "Average damage", Format(perHit)));
        }

        var hover = weapon != null && unit != null
          ? DamageBreakdownTooltip.Create(weapon, unit, abilityData, ability.Name, summary)
          : null;
        return new AbilityDamage { RowText = row, Hover = hover };
      }
    }

    private static string Value(double value) => $"<b>{Format(value)}</b>";
    private static string Note(string text) => $" <size=80%><color=#5a5a5a>{text}</color></size>";
    internal static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
  }
}
