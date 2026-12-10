using System;
using System.Linq;
using Kingmaker.Blueprints.Root;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats.Base;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UI.Common;
using Kingmaker.UnitLogic.Abilities;

namespace WeaponDamageTooltip
{
  /// <summary>
  /// Estimates how many shots of a burst fly along the main line (straight at the target).
  ///
  /// The game rolls each burst shot onto the main line, near scatter or far scatter
  /// (RuleCalculateScatterShotHitDirectionProbability):
  ///   effectiveBS = clamp(BS * scaling + bonus - penalties + modifiers + weapon hit bonus
  ///                       - recoil (shots after the first only), min, max)
  ///   mainLine    = max(effectiveBS / 2, minMainLine)
  /// </summary>
  internal static class BurstAccuracy
  {
    internal readonly struct Result
    {
      /// <summary>Sum of each shot's main-line chance, i.e. expected shots flying at the target.</summary>
      public readonly double ExpectedShotsOnTarget;
      public readonly int FirstShotChance;
      public readonly int FollowUpShotChance;
      /// <summary>True when the game's own rule was used (weapon equipped by the character).</summary>
      public readonly bool Exact;

      public Result(double expected, int first, int followUp, bool exact)
      {
        ExpectedShotsOnTarget = expected;
        FirstShotChance = first;
        FollowUpShotChance = followUp;
        Exact = exact;
      }
    }

    /// <summary>Returns null when the weapon doesn't fire scatter bursts or no character is available.</summary>
    public static Result? TryCalculate(ItemEntity item, int shots)
    {
      if (!(item is ItemEntityWeapon weapon) || shots <= 1 || !weapon.Blueprint.IsRanged)
        return null;
      var unit = item.Owner as BaseUnitEntity ?? UIUtility.GetCurrentSelectedUnit();
      if (unit == null)
        return null;

      // Preferred: the weapon is equipped by this character, so ask the game directly.
      // That includes talents and penalties that hook into the rule.
      var burst = item.Owner == unit
        ? item.Abilities.Select(a => a.Data).FirstOrDefault(d => d != null && d.IsBurstAttack && d.IsScatter)
        : null;
      if (burst != null)
      {
        int first = MainLineChance(unit, burst, 0);
        int followUp = MainLineChance(unit, burst, 1);
        return new Result(Expected(first, followUp, shots), first, followUp, exact: true);
      }

      // Fallback (e.g. weapon in the stash): same formula from the character's Ballistic Skill,
      // without situational penalties or rule-based talent modifiers.
      var stats = weapon.GetWeaponStats(unit);
      var root = BlueprintWarhammerRoot.Instance.CombatRoot;
      int bs = unit.GetAttributeOptional(StatType.WarhammerBallisticSkill)?.ModifiedValue ?? 0;
      int baseBs = bs * root.BallisticSkillPercentScaling / 100 + root.BallisticSkillBonus + stats.ResultAdditionalHitChance;
      int firstChance = MainLine(baseBs, root);
      int followUpChance = MainLine(baseBs - stats.ResultRecoil, root);
      return new Result(Expected(firstChance, followUpChance, shots), firstChance, followUpChance, exact: false);
    }

    /// <summary>
    /// The game's own rule for exactly this ability, also for a weapon the character doesn't carry
    /// (the game does the same for its tooltip hit chances). Null for non-scatter attacks.
    /// </summary>
    public static Result? FromAbility(BaseUnitEntity unit, AbilityData ability, int shots)
    {
      if (unit == null || ability == null || shots <= 1 || !ability.IsScatter)
        return null;
      int first = MainLineChance(unit, ability, 0);
      int followUp = MainLineChance(unit, ability, 1);
      return new Result(Expected(first, followUp, shots), first, followUp, exact: true);
    }

    private static int MainLineChance(BaseUnitEntity unit, AbilityData ability, int shotIndex) =>
      Rulebook.Trigger(new RuleCalculateScatterShotHitDirectionProbability(unit, ability, shotIndex)).ResultMainLine;

    private static int MainLine(int effectiveBs, Kingmaker.Blueprints.Root.SystemMechanics.BlueprintCombatRoot root)
    {
      int clamped = Math.Max(root.MinEffectiveBallisticSkill, Math.Min(root.MaxEffectiveBallisticSkill, effectiveBs));
      return Math.Max(clamped / 2, root.MinResultMainLineChance);
    }

    // Only the first shot ignores recoil; every later shot has the same (flat) penalty.
    private static double Expected(int firstChance, int followUpChance, int shots) =>
      (firstChance + followUpChance * (shots - 1)) / 100.0;
  }
}
