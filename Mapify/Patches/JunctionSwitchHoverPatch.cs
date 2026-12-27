using DV.Common;
using DV.Hovering;
using DV.Signs;
using DV.Utils;
using HarmonyLib;
using Mapify.SceneInitializers.Railway;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    /// Replaces Derail Valley's stock European switch hover icon with an American red/green
    /// target aspect on junctions whose stand was replaced by <see cref="SwitchStands"/>.
    /// Stock maps and vanilla stands (no <see cref="AmericanSwitchHover"/> component) are untouched.
    /// </summary>
    [HarmonyPatch(typeof(JunctionSwitchRemoteControllable), nameof(JunctionSwitchRemoteControllable.UpdateSignHover))]
    public static class JunctionSwitchRemoteControllable_UpdateSignHover_Patch
    {
        private static bool Prefix(JunctionSwitchRemoteControllable __instance)
        {
            if (__instance == null || VRManager.IsVREnabled())
                return true;

            var american = __instance.GetComponent<AmericanSwitchHover>();
            if (!american)
                return true;

            var hover = __instance.GetComponent<JunctionSignHover>();
            if (!hover || hover.signTypes == null || hover.signTypes.Count == 0)
                return true;

            Junction junction = __instance.VisualSwitch != null ? __instance.VisualSwitch.junction : null;
            if (!junction)
                return true;

            bool reversed = american.IsReversed(junction.selectedBranch);
            GameObject prefab = SwitchStandHoverIcons.GetPrefab(reversed);
            if (!prefab)
                return true;

            hover.signTypes[0] = new SignDisplayInstance { prefab = prefab };

            var hoverManager = SingletonBehaviour<NonVRHoverManager>.Instance;
            if (hoverManager != null)
            {
                (NonVRHoverManager.HoverType, object) currentlyHovered = hoverManager.CurrentlyHovered;
                if (currentlyHovered.Item1 == NonVRHoverManager.HoverType.Sign && currentlyHovered.Item2 as SignHover == hover)
                {
                    hover.Unhovered();
                    hover.Hovered();
                }
            }

            return false;
        }
    }
}
