using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>
    /// Marks a terrain detail prototype prefab (a mesh detail, usePrototypeMesh) for
    /// Mapify's instanced grass renderer (<see cref="GrassRenderer"/>). Unity's own
    /// detail renderer builds patch meshes on the CPU and does not follow Derail
    /// Valley's floating origin; on terrains whose detail prototypes carry this
    /// component Mapify turns it off (detailObjectDistance 0) and draws the plants
    /// itself, near the camera, with GPU instancing.
    /// <para>
    /// The terrain's detail layer for this prototype holds a density level per detail
    /// cell, 0 to 15: a cell grows <see cref="maxDensity"/> × (value / 15)² plants per
    /// m² on average (Mapify.Core.GrassPlacement), at random positions, rotations and
    /// sizes fixed by the cell. The prefab's MeshFilter mesh is drawn with its
    /// MeshRenderer's first material, which must use the Mapify/Grass shader. The
    /// mesh stands on its origin; one unit of height scale is its own height.
    /// </para>
    /// <para>
    /// Put the card texture in <see cref="texture"/> and leave the material's main texture
    /// empty. Unity's detail database reads the main texture of every mesh detail
    /// prototype's material whenever a TerrainData loads, to build a detail atlas the
    /// renderer never uses; textures in a map's asset bundles are not readable, so each
    /// prototype on each loaded tile would log "Could not read texture data".
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class GrassPrototype : MonoBehaviour
    {
        /// <summary>
        /// The card texture (the material's _MainTex when drawn). Older maps that left it empty
        /// and put the texture in the material still draw.
        /// </summary>
        public Texture texture;

        /// <summary>Plants per m² at detail value 15.</summary>
        public float maxDensity = 2f;

        /// <summary>
        /// Draw distance in meters at Derail Valley's HIGH vegetation quality (the game's
        /// plant distance there is 150 m); other quality levels scale it like the game's
        /// own grass.
        /// </summary>
        public float distance = 80f;

        /// <summary>Fraction of <see cref="distance"/> from which plants thin out toward it.</summary>
        [Range(0, 1)]
        public float falloffStart = 0.75f;

        /// <summary>Height scale range (1 = the mesh's own height).</summary>
        public float minHeight = 0.8f, maxHeight = 1.2f;

        /// <summary>Width scale relative to the height scale, as a range.</summary>
        public float minWidth = 0.9f, maxWidth = 1.1f;

        /// <summary>
        /// How much a cell's density level also sets plant height: 0 none, 1 plants in
        /// the sparsest cells are half height. Thinning grass at a verge also grows shorter.
        /// </summary>
        [Range(0, 1)]
        public float densityHeight = 0.3f;

        /// <summary>Depth the base is sunk into the ground (m), plus slope × footprint radius.</summary>
        public float sink = 0.04f;

        /// <summary>Footprint radius (m) at scale 1, for the slope sink.</summary>
        public float radius = 0.3f;
    }
}
