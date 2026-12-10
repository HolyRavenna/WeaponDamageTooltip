using System;
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.View.Tooltip;
using UnityEngine;
using UnityModManagerNet;

namespace WeaponDamageTooltip
{
  public class Settings : UnityModManager.ModSettings
  {
    /// <summary>Scale of every tooltip window (text, icons and spacing). 1 = game default.</summary>
    public float TooltipScale = 0.85f;

    /// <summary>Extra scale for square icons in ability and feature rows, on top of TooltipScale.</summary>
    public float IconScale = 0.7f;

    /// <summary>Show "Single Shot  Cost 1 AP" on one line instead of two.</summary>
    public bool OneLineAbilities = true;

    /// <summary>Rate of fire, Range and Max ammo in one row (icons + values).</summary>
    public bool CombineStatRows = true;

    /// <summary>Average damage per ability in the ability rows instead of separate "Avg." rows.</summary>
    public bool DamageInAbilityRows = true;

    public override void Save(UnityModManager.ModEntry modEntry) => Save(this, modEntry);

    internal void Draw(UnityModManager.ModEntry modEntry)
    {
      GUILayout.BeginHorizontal();
      GUILayout.Label($"Tooltip size: {TooltipScale * 100f:0}% (game default 100%)", GUILayout.Width(320));
      TooltipScale = Mathf.Round(GUILayout.HorizontalSlider(TooltipScale, 0.6f, 1f, GUILayout.Width(250)) * 20f) / 20f;
      GUILayout.EndHorizontal();
      GUILayout.BeginHorizontal();
      GUILayout.Label($"Ability/feature icons: {IconScale * 100f:0}%", GUILayout.Width(320));
      IconScale = Mathf.Round(GUILayout.HorizontalSlider(IconScale, 0.4f, 1f, GUILayout.Width(250)) * 20f) / 20f;
      GUILayout.EndHorizontal();
      OneLineAbilities = GUILayout.Toggle(OneLineAbilities, " Ability name and cost on one line");
      CombineStatRows = GUILayout.Toggle(CombineStatRows, " Rate of fire, range and ammo in one row");
      DamageInAbilityRows = GUILayout.Toggle(DamageInAbilityRows, " Average damage in the ability rows (icon, AP, damage)");
      GUILayout.Label("Applies the next time a tooltip opens.");
    }
  }

  /// <summary>
  /// Shrinks the whole tooltip window uniformly. The game positions tooltips by their pivot,
  /// so scaling keeps them anchored to the same corner. Because height limits are measured in
  /// local units, a smaller tooltip also fits more rows before it starts scrolling.
  /// </summary>
  [HarmonyPatch(typeof(TooltipBaseView), "BindViewImplementation")]
  internal static class TooltipBaseView_Bind_Patch
  {
    [HarmonyPostfix]
    private static void Postfix(TooltipBaseView __instance)
    {
      try
      {
        var scale = Mathf.Clamp(Main.Settings?.TooltipScale ?? 1f, 0.5f, 1f);
        __instance.transform.localScale = new Vector3(scale, scale, 1f);
      }
      catch (Exception e)
      {
        Main.Log?.Error($"Failed to scale tooltip: {e}");
      }
    }
  }
}
