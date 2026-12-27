using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>
    /// Marks a terrain tree prototype prefab for Mapify's instanced tree renderer
    /// (<see cref="TreeRenderer"/>). Unity's own terrain tree renderer caches tree
    /// positions, so trees stay behind when Derail Valley's floating origin moves
    /// the terrain every 100 m; Terrain.Flush fixes that but rebuilds every tile's
    /// trees (hundreds of milliseconds). On terrains whose prototypes carry this
    /// component Mapify turns Unity's trees off and draws them itself:
    /// <list type="bullet">
    /// <item>the prefab's LODGroup LOD 0 and LOD 1 renderers near the camera, with
    /// GPU instancing (their materials need "Enable GPU Instancing"), and</item>
    /// <item>beyond LOD 1, a camera-facing impostor quad cut from
    /// <see cref="material"/>'s atlas, drawn for a whole tile in one indirect call,
    /// until the LODGroup's last transition (the cull height).</item>
    /// </list>
    /// The prefab's LODGroup needs at least three levels; transitions use
    /// QualitySettings.lodBias like any LODGroup.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(LODGroup))]
    public class TreeImpostor : MonoBehaviour
    {
        /// <summary>The shared impostor atlas material. Its shader must be Mapify/TreeImpostor.</summary>
        public Material material;

        /// <summary>
        /// The species' views in the atlas, in UV units (x, y, width, height):
        /// <see cref="frames"/> equal cells side by side, cell k rendered from
        /// prefab azimuth k * 360 / frames degrees (from +Z toward +X).
        /// </summary>
        public Rect atlasRect = new Rect(0, 0, 1, 1);

        /// <summary>Number of views in <see cref="atlasRect"/>; 1 is a single side view.</summary>
        public int frames = 1;

        /// <summary>Impostor quad width and height in prefab units at scale 1.</summary>
        public float width = 10f, height = 20f;

        /// <summary>Height of the quad's bottom edge above the prefab origin, at scale 1.</summary>
        public float bottom;
    }
}
