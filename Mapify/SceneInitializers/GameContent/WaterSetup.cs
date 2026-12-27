// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Linq;
using DV.Utils;
using Mapify.Editor;
using UnityEngine;

namespace Mapify.SceneInitializers.GameContent
{
    public class WaterSetup : SceneSetup
    {
        public override void Run()
        {
            GameObject water = AssetCopier.Instantiate(VanillaAsset.Water);
            water.transform.position = new Vector3(0, SingletonBehaviour<LevelInfo>.Instance.waterLevel, 0);

            // Custom river, creek and pond meshes (WaterSurface) share the vanilla
            // material, so WaterQuality's reflection settings keep applying to them.
            MeshRenderer template = water.GetComponentsInChildren<MeshRenderer>(true)
                .FirstOrDefault(renderer => renderer.sharedMaterial != null);
            if (template == null)
            {
                Mapify.LogError("The vanilla water has no material; custom water surfaces keep their editor material");
                return;
            }
            WaterSurface.UseMaterial(template.sharedMaterial, template.gameObject.layer);
            Mapify.LogInfo($"Water surfaces use '{template.sharedMaterial.name}' ({template.sharedMaterial.shader.name}) " +
                           $"on layer {LayerMask.LayerToName(template.gameObject.layer)}; {WaterSurface.EnabledCount} loaded so far");
        }
    }
}
