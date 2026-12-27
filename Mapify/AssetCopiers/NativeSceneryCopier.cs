using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeTechnologies.VegetationSystem;
using Mapify.Editor;
using UnityEngine;

namespace Mapify
{
    internal static class NativeSceneryCopier
    {
        private static readonly Dictionary<string, VanillaAsset> PrefabNames =
            new Dictionary<string, VanillaAsset>(StringComparer.Ordinal)
            {
                ["prefab_cliff_piece_02"] = VanillaAsset.CliffPiece02,
                ["prefab_cliff_overpaint_01"] = VanillaAsset.CliffOverpaint01,
                ["prefab_cliff_overpaint_02"] = VanillaAsset.CliffOverpaint02,
                ["prefab_m_rock_02"] = VanillaAsset.Rock02,
                ["prefab_m_rock_03"] = VanillaAsset.Rock03,
                ["prefab_dead_log_01"] = VanillaAsset.DeadLog01,
                ["prefab_stump_01_2"] = VanillaAsset.Stump01,
                ["prefab_beech_forest_stump_01_2"] = VanillaAsset.Stump01,
                ["prefab_maple_bush_01"] = VanillaAsset.MapleBush01
            };

        internal static void Capture(GameObject vegetationStudioPrefab, Transform session)
        {
            if (vegetationStudioPrefab == null)
            {
                Mapify.LogWarning("Stock vegetation studio prefab is missing; native vegetation scenery is unavailable.");
                return;
            }

            try
            {
                foreach (var system in vegetationStudioPrefab.GetComponentsInChildren<VegetationSystemPro>(true))
                {
                    if (system.VegetationPackageProList == null) continue;
                    foreach (var package in system.VegetationPackageProList)
                    {
                        if (package == null || package.VegetationInfoList == null) continue;
                        foreach (var item in package.VegetationInfoList)
                        {
                            var prefab = item?.VegetationPrefab;
                            if (prefab == null || !PrefabNames.TryGetValue(prefab.name, out var asset)) continue;
                            var template = AssetCopier.RegisterSharedTemplate(asset, prefab, session);
                            if (template == null) continue;
                            if (asset == VanillaAsset.Rock02 || asset == VanillaAsset.Rock03)
                                NormalizeRockLods(template);
                        }
                    }
                }
            }
            catch (Exception error)
            {
                Mapify.LogWarning($"Could not capture stock vegetation scenery: {error}");
            }
        }

        private static void NormalizeRockLods(GameObject template)
        {
            var groups = template.GetComponentsInChildren<LODGroup>(true);
            if (groups.Length == 0) return;

            var used = new HashSet<Renderer>(groups.SelectMany(group => group.GetLODs()).SelectMany(lod => lod.renderers));
            foreach (var renderer in template.GetComponentsInChildren<Renderer>(true))
                if (!used.Contains(renderer))
                    renderer.enabled = false;
        }
    }
}
