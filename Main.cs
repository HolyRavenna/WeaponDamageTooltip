using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Bricks;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Templates;
using Kingmaker.Code.UI.MVVM.VM.Tooltip.Templates.TooltipTemplateItemParts;
using Kingmaker.Items;
using Kingmaker.UI.Models.Tooltip;
using Owlcat.Runtime.UI.Tooltips;
using UnityModManagerNet;

namespace WeaponDamageTooltip
{
  public static class Main
  {
    internal static UnityModManager.ModEntry.ModLogger Log;
    internal static Settings Settings;
    private static Harmony HarmonyInstance;

    // Entry point named in Info.json.
    public static bool Load(UnityModManager.ModEntry modEntry)
    {
      Log = modEntry.Logger;
      Settings = UnityModManager.ModSettings.Load<Settings>(modEntry);
      modEntry.OnGUI = Settings.Draw;
      modEntry.OnSaveGUI = e => Settings.Save(e);
      HarmonyInstance = new Harmony(modEntry.Info.Id);
      HarmonyInstance.PatchAll(typeof(Main).Assembly);
      Log.Log("Loaded");
      return true;
    }
  }

  /// <summary>
  /// Adds combined damage numbers to the weapon tooltip, right below the game's
  /// "Damage | Penetration" row.
  /// </summary>
  [HarmonyPatch(typeof(WeaponItemPart), nameof(WeaponItemPart.GetBody))]
  internal static class WeaponItemPart_GetBody_Patch
  {
    // ItemTooltipData is protected on BaseItemPart; read it via a field accessor.
    private static readonly AccessTools.FieldRef<BaseItemPart, ItemTooltipData> TooltipDataRef =
      AccessTools.FieldRefAccess<BaseItemPart, ItemTooltipData>("ItemTooltipData");

    // The weapon entity (null when the tooltip is for a blueprint, e.g. some vendor/encyclopedia views).
    private static readonly AccessTools.FieldRef<BaseItemPart, ItemEntity> ItemRef =
      AccessTools.FieldRefAccess<BaseItemPart, ItemEntity>("Item");

    [HarmonyPostfix]
    private static void Postfix(WeaponItemPart __instance, ref IEnumerable<ITooltipBrick> __result)
    {
      try
      {
        var data = TooltipDataRef(__instance);
        if (data == null || !DamageCalculator.TryCalculate(data, out var stats))
          return;

        var bricks = __result.ToList();
        var item = ItemRef(__instance);
        // Preferred: each ability row shows its own average damage (and hover breakdown).
        bool inAbilityRows = Main.Settings?.DamageInAbilityRows != false
          && AbilityRows.Apply(bricks, data, item, stats);
        if (!inAbilityRows)
          bricks = AddSummaryRows(bricks, item, stats);
        if (Main.Settings?.CombineStatRows != false)
          StatRowCombiner.Combine(bricks, data);
        __result = bricks;
      }
      catch (Exception e)
      {
        // Never break the tooltip because of this mod.
        Main.Log?.Error($"Failed to add damage summary: {e}");
      }
    }

    // Separate "Avg. hit" / "Avg. burst" rows, for weapons without ability rows or with the option off.
    private static List<ITooltipBrick> AddSummaryRows(List<ITooltipBrick> bricks, ItemEntity item, DamageStats stats)
    {
      // Hovering this row opens a breakdown of the selected character's damage modifiers.
      var breakdown = DamageBreakdownTooltip.TryCreate(item);
      var extra = new List<ITooltipBrick>
      {
        new TooltipBrickIconStatValue(
          "Avg. hit", Format(stats.AveragePerHit),
          addValue: breakdown != null ? "hover: details" : null,
          tooltip: breakdown),
      };
      if (stats.RateOfFire > 1)
        extra.Add(BurstBrick(item, stats));

      // Insert right after the game's damage/penetration row; fall back to the top.
      var damageRow = bricks.FindIndex(b => b is TooltipBrickTwoColumnsStat);
      bricks.InsertRange(damageRow >= 0 ? damageRow + 1 : 0, extra);
      return bricks;
    }

    // Burst damage weighted by how many shots fly straight at the target (recoil and BS included).
    // Falls back to the "all shots hit" number for weapons without scatter bursts (e.g. melee).
    private static ITooltipBrick BurstBrick(ItemEntity item, DamageStats stats)
    {
      BurstAccuracy.Result? accuracy = null;
      try
      {
        accuracy = BurstAccuracy.TryCalculate(item, stats.RateOfFire);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to calculate burst accuracy: {e}");
      }

      if (accuracy is BurstAccuracy.Result a)
      {
        var expected = stats.AveragePerHit * a.ExpectedShotsOnTarget;
        // One short line in the row; the full explanation sits in the hover hint.
        var shortText = $"~{Format(a.ExpectedShotsOnTarget)}/{stats.RateOfFire} hits";
        var hint = $"About {Format(a.ExpectedShotsOnTarget)} of {stats.RateOfFire} shots fly straight at the target.\n"
          + $"First shot: {a.FirstShotChance}%, each later shot: {a.FollowUpShotChance}% (after recoil).\n"
          + $"If every shot hits: {Format(stats.AveragePerBurst)}."
          + (a.Exact ? "" : "\nEstimate: weapon not equipped, situational penalties not included.");
        return new TooltipBrickIconStatValue("Avg. burst", Format(expected),
          addValue: shortText + (a.Exact ? "" : " (est.)"), tooltip: new TooltipTemplateHint(hint));
      }

      return new TooltipBrickIconStatValue(
        "Avg. burst", Format(stats.AveragePerBurst), $"{stats.RateOfFire}/{stats.RateOfFire} hits");
    }

    private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
  }

  internal readonly struct DamageStats
  {
    public readonly double AveragePerHit;
    public readonly int RateOfFire;
    public double AveragePerBurst => AveragePerHit * RateOfFire;

    public DamageStats(double averagePerHit, int rateOfFire)
    {
      AveragePerHit = averagePerHit;
      RateOfFire = rateOfFire;
    }
  }

  internal static class DamageCalculator
  {
    /// <summary>
    /// Uses the numbers the game already put into the tooltip, so wielder bonuses are included
    /// whenever the game includes them ("EquipDamage" is the damage with the selected character).
    /// </summary>
    public static bool TryCalculate(ItemTooltipData data, out DamageStats stats)
    {
      stats = default;
      var damageText = data.GetText(TooltipElement.EquipDamage);
      if (string.IsNullOrEmpty(damageText))
        damageText = data.GetText(TooltipElement.Damage);
      if (!TryParseRange(damageText, out var min, out var max))
        return false;

      var rofText = data.GetText(TooltipElement.RateOfFire);
      if (string.IsNullOrEmpty(rofText))
        rofText = data.GetText(TooltipElement.RateOfFireMelee);
      if (!int.TryParse(rofText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rateOfFire) || rateOfFire < 1)
        rateOfFire = 1;

      stats = new DamageStats((min + max) / 2.0, rateOfFire);
      return true;
    }

    // The game formats damage as "min-max", e.g. "8-12".
    internal static bool TryParseRange(string text, out int min, out int max)
    {
      min = max = 0;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      var parts = text.Split('-');
      return parts.Length == 2
        && int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out min)
        && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out max)
        && max > 0;
    }
  }

  /// <summary>
  /// Puts Rate of fire, Range and Max ammo into one row: icon + value (with its extra text) each.
  /// The full labels stay available in the game's own rows when the option is turned off.
  /// </summary>
  internal static class StatRowCombiner
  {
    private static readonly AccessTools.FieldRef<TooltipBrickIconStatValue, string> Name =
      AccessTools.FieldRefAccess<TooltipBrickIconStatValue, string>("m_Name");
    private static readonly AccessTools.FieldRef<TooltipBrickIconStatValue, string> Value =
      AccessTools.FieldRefAccess<TooltipBrickIconStatValue, string>("m_Value");
    private static readonly AccessTools.FieldRef<TooltipBrickIconStatValue, string> AddValue =
      AccessTools.FieldRefAccess<TooltipBrickIconStatValue, string>("m_AddValue");
    private static readonly AccessTools.FieldRef<TooltipBrickIconStatValue, UnityEngine.Sprite> Icon =
      AccessTools.FieldRefAccess<TooltipBrickIconStatValue, UnityEngine.Sprite>("m_Icon");

    private static readonly TooltipElement[] Elements =
      { TooltipElement.RateOfFire, TooltipElement.RateOfFireMelee, TooltipElement.Range, TooltipElement.MaxAmmo };

    public static void Combine(List<ITooltipBrick> bricks, ItemTooltipData data)
    {
      var labels = new HashSet<string>(Elements.Select(e => data.GetLabel(e)).Where(l => !string.IsNullOrEmpty(l)));
      var rows = bricks
        .Select((b, i) => (brick: b as TooltipBrickIconStatValue, index: i))
        .Where(r => r.brick != null && labels.Contains(Name(r.brick)))
        .ToList();
      if (rows.Count < 2 || rows.Count > 3) return;

      var cells = rows.Select(r => (text: Cell(r.brick), icon: Icon(r.brick))).ToList();
      // Two stats go left and right; three fill left, middle, right.
      var left = cells[0];
      var middle = cells.Count == 3 ? cells[1] : (text: (string)null, icon: (UnityEngine.Sprite)null);
      var right = cells[cells.Count - 1];
      var combined = new CombinedStatsBrick(left.text, middle.text, right.text, left.icon, middle.icon, right.icon);

      var first = rows[0].index;
      foreach (var r in rows.OrderByDescending(r => r.index))
        bricks.RemoveAt(r.index);
      bricks.Insert(first, combined);
    }

    private static string Cell(TooltipBrickIconStatValue brick)
    {
      var add = AddValue(brick);
      return string.IsNullOrEmpty(add) ? Value(brick) : $"{Value(brick)} <size=80%>{add}</size>";
    }
  }

  /// <summary>Our combined stats row; a marker in its text lets the view patch restyle only this row.</summary>
  internal class CombinedStatsBrick : TooltipBrickTripleText
  {
    // Invisible TMP tag at the start of the left text; marks the row as ours when its view is bound.
    internal const string Marker = "<voffset=0>";

    public CombinedStatsBrick(string left, string middle, string right,
      UnityEngine.Sprite leftIcon, UnityEngine.Sprite middleIcon, UnityEngine.Sprite rightIcon)
      : base(Marker + left, middle, right, leftIcon, middleIcon, rightIcon) { }
  }

  /// <summary>
  /// Styles the combined stats row like the other rows: dark icons (the triple-text row shows them
  /// white by default) and no line wrapping. Pooled views used elsewhere get their defaults back.
  ///
  /// The game reuses these views for different rows and only sets a font style or colour when a row
  /// asks for one, so a row without its own style (like ours) kept the style of the row shown there
  /// before, e.g. bold and struck through. The prefix puts the prefab's font style and colour back
  /// before every bind; rows that ask for a style still get it from the game afterwards.
  /// </summary>
  [HarmonyPatch(typeof(Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.TooltipBrickTripleTextView), "BindViewImplementation")]
  internal static class TooltipBrickTripleTextView_Bind_Patch
  {
    private sealed class Defaults
    {
      public readonly Dictionary<UnityEngine.UI.Image, UnityEngine.Color> IconColors = new Dictionary<UnityEngine.UI.Image, UnityEngine.Color>();
      public readonly Dictionary<TMPro.TMP_Text, bool> Wrapping = new Dictionary<TMPro.TMP_Text, bool>();
      public readonly Dictionary<TMPro.TMP_Text, TMPro.FontStyles> FontStyles = new Dictionary<TMPro.TMP_Text, TMPro.FontStyles>();
      public readonly Dictionary<TMPro.TMP_Text, UnityEngine.Color> TextColors = new Dictionary<TMPro.TMP_Text, UnityEngine.Color>();
    }

    private static readonly Dictionary<UnityEngine.Component, Defaults> Saved = new Dictionary<UnityEngine.Component, Defaults>();

    private static List<UnityEngine.UI.Image> Icons(Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.TooltipBrickTripleTextView view) =>
      new[] { "m_LeftIcon", "m_MiddleIcon", "m_RightIcon" }
        .Select(f => Traverse.Create(view).Field(f).GetValue<UnityEngine.UI.Image>())
        .Where(i => i != null).ToList();

    // The first bind of a view sees the prefab's settings, so that is when they are saved.
    private static Defaults GetDefaults(Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.TooltipBrickTripleTextView view)
    {
      if (Saved.TryGetValue(view, out var defaults)) return defaults;
      Saved[view] = defaults = new Defaults();
      foreach (var icon in Icons(view)) defaults.IconColors[icon] = icon.color;
      foreach (var label in view.GetComponentsInChildren<TMPro.TMP_Text>(true))
      {
#pragma warning disable CS0618
        defaults.Wrapping[label] = label.enableWordWrapping;
#pragma warning restore CS0618
        defaults.FontStyles[label] = label.fontStyle;
        defaults.TextColors[label] = label.color;
      }
      return defaults;
    }

    [HarmonyPrefix]
    private static void Prefix(Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.TooltipBrickTripleTextView __instance)
    {
      try
      {
        var defaults = GetDefaults(__instance);
        foreach (var pair in defaults.FontStyles) if (pair.Key != null) pair.Key.fontStyle = pair.Value;
        foreach (var pair in defaults.TextColors) if (pair.Key != null) pair.Key.color = pair.Value;
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to reset the text style of a triple-text row: {e}");
      }
    }

    [HarmonyPostfix]
    private static void Postfix(Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.TooltipBrickTripleTextView __instance)
    {
      try
      {
        var leftLabel = Traverse.Create(__instance).Field("m_LeftLabel").GetValue<TMPro.TMP_Text>();
        bool ours = leftLabel != null && leftLabel.text != null && leftLabel.text.StartsWith(CombinedStatsBrick.Marker);
        var icons = Icons(__instance);
        var labels = __instance.GetComponentsInChildren<TMPro.TMP_Text>(true);
        var defaults = GetDefaults(__instance);

        if (!ours)
        {
          foreach (var pair in defaults.IconColors)
            if (pair.Key != null) { pair.Key.color = pair.Value; IconShrinker.Shrink(pair.Key.rectTransform, 1f); }
#pragma warning disable CS0618
          foreach (var pair in defaults.Wrapping) if (pair.Key != null) pair.Key.enableWordWrapping = pair.Value;
#pragma warning restore CS0618
          return;
        }

        var textColor = labels.Length > 0 ? labels[0].color : new UnityEngine.Color(0.25f, 0.25f, 0.25f);
        foreach (var icon in icons)
        {
          icon.color = textColor;
          icon.preserveAspect = true;
          IconShrinker.Shrink(icon.rectTransform, 0.75f);
        }
#pragma warning disable CS0618
        foreach (var label in labels) label.enableWordWrapping = false;
#pragma warning restore CS0618
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to style combined stats row: {e}");
      }
    }
  }

  /// <summary>Range row: "10 (maximum 20)" becomes "10 (max 20)" so it fits on one line.</summary>
  [HarmonyPatch(typeof(ItemTooltipData), nameof(ItemTooltipData.GetAddText))]
  internal static class ItemTooltipData_GetAddText_Patch
  {
    [HarmonyPostfix]
    private static void Postfix(TooltipElement type, ref string __result)
    {
      if (type == TooltipElement.Range && !string.IsNullOrEmpty(__result))
        __result = System.Text.RegularExpressions.Regex.Replace(__result, "maximum", "max",
          System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
  }
}
