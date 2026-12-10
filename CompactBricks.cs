using System;
using System.Collections.Generic;
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks;
using Kingmaker.Code.UI.MVVM.View.Tooltip.Bricks.AbilityPattern;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WeaponDamageTooltip
{
  /// <summary>
  /// Shrinks a brick's icon block (the square icon / pattern area) and remembers the original
  /// layout, so pooled views that get re-bound never shrink twice.
  /// </summary>
  internal static class IconShrinker
  {
    private sealed class Original
    {
      public float Width, Height;
      public readonly Dictionary<TMP_Text, float> FontSizes = new Dictionary<TMP_Text, float>();
      // Fixed-size children (anchors not stretched) don't follow the block's size; scale them by hand.
      public readonly List<(RectTransform rect, Vector2 size, Vector2 pos)> FixedChildren = new List<(RectTransform, Vector2, Vector2)>();
    }

    private static readonly Dictionary<RectTransform, Original> Originals = new Dictionary<RectTransform, Original>();
    private static readonly Dictionary<LayoutElement, float> OriginalMinHeights = new Dictionary<LayoutElement, float>();

    /// <summary>Walks up from <paramref name="inner"/> to the child of the nearest layout group (the block that takes up row space).</summary>
    public static RectTransform FindBlock(Transform inner, Transform root)
    {
      var t = inner;
      while (t != null && t != root)
      {
        var parent = t.parent;
        if (parent == null) break;
        if (parent.GetComponent<HorizontalOrVerticalLayoutGroup>() != null)
          return t as RectTransform;
        t = parent;
      }
      return inner as RectTransform;
    }

    /// <summary>
    /// Shrinks the block's layout slot, its fixed-size children and its text. Children inside
    /// <paramref name="skip"/> are left alone (e.g. ability pattern cells, which are rebuilt per binding).
    /// </summary>
    public static void Shrink(RectTransform block, float factor, Transform skip = null)
    {
      if (block == null) return;
      if (!Originals.TryGetValue(block, out var orig))
      {
        var size = MeasureOriginal(block);
        // A hidden block (e.g. the pattern of an ability without one) may not have a size yet.
        // Don't remember that: measure again on the next binding instead of never shrinking it.
        if (size.x <= 0f || size.y <= 0f) return;
        orig = new Original { Width = size.x, Height = size.y };
        foreach (var text in block.GetComponentsInChildren<TMP_Text>(true))
          if (skip == null || !text.transform.IsChildOf(skip))
            orig.FontSizes[text] = text.fontSize;
        foreach (var rect in block.GetComponentsInChildren<RectTransform>(true))
        {
          if (rect == block || (skip != null && rect.IsChildOf(skip))) continue;
          if (rect.anchorMin == rect.anchorMax)
            orig.FixedChildren.Add((rect, rect.sizeDelta, rect.anchoredPosition));
        }
        Originals[block] = orig;
      }
      if (orig.Width <= 0f || orig.Height <= 0f) return;

      var layout = block.GetComponent<LayoutElement>() ?? block.gameObject.AddComponent<LayoutElement>();
      layout.minWidth = layout.preferredWidth = orig.Width * factor;
      layout.minHeight = layout.preferredHeight = orig.Height * factor;
      layout.flexibleWidth = layout.flexibleHeight = 0f;
      var group = block.parent != null ? block.parent.GetComponent<HorizontalOrVerticalLayoutGroup>() : null;
      if (group == null || !group.childControlWidth)
        block.sizeDelta = new Vector2(orig.Width * factor, orig.Height * factor);

      foreach (var (rect, size, pos) in orig.FixedChildren)
      {
        if (rect == null) continue;
        rect.sizeDelta = size * factor;
        rect.anchoredPosition = pos * factor;
      }
      foreach (var pair in orig.FontSizes)
        if (pair.Key != null) pair.Key.fontSize = pair.Value * factor;
    }

    /// <summary>
    /// The block's unscaled size. Its own LayoutElement is read first because, unlike the layout
    /// system, it still reports a size while the block is hidden; then the layout system, then the rect.
    /// </summary>
    private static Vector2 MeasureOriginal(RectTransform block)
    {
      float width = 0f, height = 0f;
      var layout = block.GetComponent<LayoutElement>();
      if (layout != null && !layout.ignoreLayout)
      {
        width = Mathf.Max(layout.preferredWidth, layout.minWidth);
        height = Mathf.Max(layout.preferredHeight, layout.minHeight);
      }
      if (width <= 0f) width = LayoutUtility.GetPreferredWidth(block);
      if (height <= 0f) height = LayoutUtility.GetPreferredHeight(block);
      if (width <= 0f) width = block.rect.width;
      if (height <= 0f) height = block.rect.height;
      return new Vector2(width, height);
    }

    /// <summary>Scales a row's minimum height (some rows force a tall minimum that would keep the gap).</summary>
    public static void ShrinkMinHeight(LayoutElement layout, float factor)
    {
      if (layout == null) return;
      if (!OriginalMinHeights.TryGetValue(layout, out var minHeight))
        OriginalMinHeights[layout] = minHeight = layout.minHeight;
      if (minHeight > 0f) layout.minHeight = minHeight * factor;
    }
  }

  /// <summary>Weapon abilities ("Single Shot / Cost --- 1 AP"): smaller icons, name and cost on one line.</summary>
  [HarmonyPatch(typeof(TooltipBrickIconPatternView), "BindViewImplementation")]
  internal static class TooltipBrickIconPatternView_Bind_Patch
  {
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, Image> SkillIcon =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, Image>("m_SkillIcon");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, Image> Icon =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, Image>("m_Icon");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, AbilityPatternView> Pattern =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, AbilityPatternView>("m_AbilityPatternView");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, TextMeshProUGUI> Title =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, TextMeshProUGUI>("m_TitleText");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, TextMeshProUGUI> SecondaryText =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, TextMeshProUGUI>("m_SecondaryText");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, TextMeshProUGUI> SecondaryValue =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, TextMeshProUGUI>("m_SecondaryValue");
    private static readonly AccessTools.FieldRef<TooltipBrickIconPatternView, TextMeshProUGUI> TertiaryText =
      AccessTools.FieldRefAccess<TooltipBrickIconPatternView, TextMeshProUGUI>("m_TertiaryText");

    // Secondary row containers we hid, so a re-bound pooled view can show them again.
    private static readonly HashSet<GameObject> HiddenRows = new HashSet<GameObject>();

    private static readonly AccessTools.FieldRef<AbilityPatternView, float> PatternSize =
      AccessTools.FieldRefAccess<AbilityPatternView, float>("m_PatternContainerSize");
    private static readonly AccessTools.FieldRef<AbilityPatternView, float> PatternSpacing =
      AccessTools.FieldRefAccess<AbilityPatternView, float>("m_Spacing");
    private static readonly Dictionary<AbilityPatternView, (float size, float spacing)> PatternOriginals =
      new Dictionary<AbilityPatternView, (float, float)>();

    // The pattern cells are drawn at a fixed grid size during binding; shrink that size beforehand.
    [HarmonyPrefix]
    private static void Prefix(TooltipBrickIconPatternView __instance)
    {
      try
      {
        var pattern = Pattern(__instance);
        if (pattern == null || Main.Settings == null) return;
        if (!PatternOriginals.TryGetValue(pattern, out var orig))
          PatternOriginals[pattern] = orig = (PatternSize(pattern), PatternSpacing(pattern));
        var f = Mathf.Clamp(Main.Settings.IconScale, 0.3f, 1f);
        PatternSize(pattern) = orig.size * f;
        PatternSpacing(pattern) = orig.spacing * f;
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to scale ability pattern: {e}");
      }
    }

    [HarmonyPostfix]
    private static void Postfix(TooltipBrickIconPatternView __instance)
    {
      var settings = Main.Settings;
      if (settings == null) return;
      try
      {
        var root = __instance.transform;

        if (settings.IconScale < 0.999f)
        {
          var shrunk = new HashSet<RectTransform>();
          foreach (var inner in new Component[] { SkillIcon(__instance), Icon(__instance) })
          {
            if (inner == null) continue;
            var block = IconShrinker.FindBlock(inner.transform, root);
            if (block != null && block != root && shrunk.Add(block))
              IconShrinker.Shrink(block, settings.IconScale);
          }

          // The pattern grid's cells are rebuilt on every binding at a fixed size: scale their container.
          var pattern = Pattern(__instance);
          if (pattern != null)
          {
            // Cells are already drawn smaller (see Prefix); only the frame around them shrinks here.
            var container = pattern.transform.Find("PatternContainer");
            IconShrinker.Shrink(IconShrinker.FindBlock(pattern.transform, root), settings.IconScale, container);
          }
        }

        // Re-show the cost line a previous binding of this pooled view hid.
        ShowHiddenRow(__instance);
        if (AbilityRows.IsOurs(__instance))
          HideSecondaryRow(__instance);
        else if (settings.OneLineAbilities)
          MergeCostIntoTitle(__instance);
        AbilityRows.StyleView(__instance);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to compact ability row: {e}");
      }
    }

    private static void ShowHiddenRow(TooltipBrickIconPatternView view)
    {
      var title = Title(view);
      var secText = SecondaryText(view);
      if (title == null || secText == null) return;
      var row = RowOf(secText, SecondaryValue(view), title);
      if (row != null && HiddenRows.Remove(row)) row.SetActive(true);
    }

    // Our ability rows have no cost line (the AP is in the title): hide its now empty container too.
    private static void HideSecondaryRow(TooltipBrickIconPatternView view)
    {
      var title = Title(view);
      var secText = SecondaryText(view);
      if (title == null || secText == null) return;
      var row = RowOf(secText, SecondaryValue(view), title);
      if (row == null) return;
      row.SetActive(false);
      HiddenRows.Add(row);
    }

    private static void MergeCostIntoTitle(TooltipBrickIconPatternView view)
    {
      var title = Title(view);
      var secText = SecondaryText(view);
      var secValue = SecondaryValue(view);
      if (title == null || secText == null) return;
      var row = RowOf(secText, secValue, title);

      var tertiary = TertiaryText(view);
      bool hasTertiary = tertiary != null && tertiary.gameObject.activeSelf && !string.IsNullOrEmpty(tertiary.text);
      string sec = secText.gameObject.activeSelf ? secText.text : null;
      string val = secValue != null && secValue.gameObject.activeSelf ? secValue.text : null;
      // Only merge simple rows; glossary links in the secondary text would lose their hover.
      if (hasTertiary || string.IsNullOrEmpty(title.text) || string.IsNullOrEmpty(sec) || sec.Contains("<link"))
        return;

      title.text = $"{title.text}  <size=80%><color=#5a5a5a>{sec}{(string.IsNullOrEmpty(val) ? "" : " " + val)}</color></size>";
      if (row != null)
      {
        row.SetActive(false);
        HiddenRows.Add(row);
      }
      else
      {
        secText.gameObject.SetActive(false);
        if (secValue != null) secValue.gameObject.SetActive(false);
      }
    }

    // The container holding "Cost --- 1 AP", if it is separate from the title's container.
    private static GameObject RowOf(TMP_Text secText, TMP_Text secValue, TMP_Text title)
    {
      var parent = secText.transform.parent;
      if (parent == null || parent == title.transform.parent || title.transform.IsChildOf(parent)) return null;
      if (secValue != null && secValue.transform.parent != parent) return null;
      return parent.gameObject;
    }
  }

  /// <summary>Feature rows (e.g. prerequisites "Adeptus Astartes Equipment"): smaller icons.</summary>
  [HarmonyPatch(typeof(TooltipBrickFeatureView), "BindViewImplementation")]
  internal static class TooltipBrickFeatureView_Bind_Patch
  {
    internal static readonly AccessTools.FieldRef<TooltipBrickFeatureView, RectTransform> IconBlock =
      AccessTools.FieldRefAccess<TooltipBrickFeatureView, RectTransform>("m_IconBlock");

    [HarmonyPostfix]
    private static void Postfix(TooltipBrickFeatureView __instance)
    {
      var settings = Main.Settings;
      if (settings == null || settings.IconScale >= 0.999f) return;
      try
      {
        IconShrinker.Shrink(IconBlock(__instance), settings.IconScale);
        IconShrinker.ShrinkMinHeight(__instance.GetComponent<LayoutElement>(), settings.IconScale);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to compact feature row: {e}");
      }
    }
  }

  /// <summary>Damage-over-time rows on weapons (e.g. the flamer's "Burning"): smaller icon.</summary>
  [HarmonyPatch(typeof(TooltipBrickWeaponDOTInitialDamageView), "BindViewImplementation")]
  internal static class TooltipBrickWeaponDOTInitialDamageView_Bind_Patch
  {
    private static readonly AccessTools.FieldRef<TooltipBrickWeaponDOTInitialDamageView, Image> Icon =
      AccessTools.FieldRefAccess<TooltipBrickWeaponDOTInitialDamageView, Image>("m_Icon");

    [HarmonyPostfix]
    private static void Postfix(TooltipBrickWeaponDOTInitialDamageView __instance)
    {
      var settings = Main.Settings;
      if (settings == null || settings.IconScale >= 0.999f) return;
      try
      {
        var icon = Icon(__instance);
        if (icon == null) return;
        var block = IconShrinker.FindBlock(icon.transform, __instance.transform);
        if (block != null && block != __instance.transform)
          IconShrinker.Shrink(block, settings.IconScale);
        IconShrinker.ShrinkMinHeight(__instance.GetComponent<LayoutElement>(), settings.IconScale);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to compact damage-over-time row: {e}");
      }
    }
  }

  /// <summary>Some containers force the feature icon width afterwards; keep it scaled.</summary>
  [HarmonyPatch(typeof(TooltipBrickFeatureView), nameof(TooltipBrickFeatureView.UpdateElements))]
  internal static class TooltipBrickFeatureView_UpdateElements_Patch
  {
    private static readonly AccessTools.FieldRef<TooltipBrickFeatureView, bool> OverrideIconSize =
      AccessTools.FieldRefAccess<TooltipBrickFeatureView, bool>("m_OverrideIconSize");
    private static readonly AccessTools.FieldRef<TooltipBrickFeatureView, LayoutElement> IconBlockLayout =
      AccessTools.FieldRefAccess<TooltipBrickFeatureView, LayoutElement>("m_IconBlockLayout");

    [HarmonyPostfix]
    private static void Postfix(TooltipBrickFeatureView __instance, float size)
    {
      var settings = Main.Settings;
      if (settings == null || settings.IconScale >= 0.999f || !OverrideIconSize(__instance)) return;
      var layout = IconBlockLayout(__instance);
      if (layout == null) return;
      layout.minWidth = layout.preferredWidth = size * settings.IconScale;
    }
  }
}
