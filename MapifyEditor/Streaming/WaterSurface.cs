using System.Collections.Generic;
using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>
    /// Marks a visual-only water mesh (a river, creek, or pond), normally in the
    /// Streaming scene. At map load Mapify replaces the editor material with the
    /// copied vanilla water material, shared so the game's reflection-quality
    /// setting keeps applying, and moves the object to the vanilla water layer.
    /// Buoyancy, splashes and underwater effects still follow the single
    /// MapInfo.waterLevel; these surfaces only render.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class WaterSurface : MonoBehaviour
    {
        private static readonly HashSet<WaterSurface> enabledSurfaces = new HashSet<WaterSurface>();
        private static Material runtimeMaterial;
        private static int runtimeLayer = -1;

        /// <summary>Number of enabled surfaces, for diagnostics.</summary>
        public static int EnabledCount => enabledSurfaces.Count;

        /// <summary>
        /// Called by the Mapify runtime when the vanilla water is available, and
        /// with null when the map unloads. Applies to enabled and later surfaces.
        /// </summary>
        public static void UseMaterial(Material material, int layer)
        {
            runtimeMaterial = material;
            runtimeLayer = layer;
            foreach (WaterSurface surface in enabledSurfaces)
                surface.Apply();
        }

        private void OnEnable()
        {
            enabledSurfaces.Add(this);
            Apply();
        }

        private void OnDisable()
        {
            enabledSurfaces.Remove(this);
        }

        private void Apply()
        {
            if (runtimeMaterial == null)
                return;
            GetComponent<MeshRenderer>().sharedMaterial = runtimeMaterial;
            if (runtimeLayer >= 0)
                gameObject.layer = runtimeLayer;
        }
    }
}
