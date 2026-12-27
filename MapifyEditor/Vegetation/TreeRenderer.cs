using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Mapify.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Mapify.Editor
{
    /// <summary>
    /// Draws the trees of terrains whose prototypes carry a <see cref="TreeImpostor"/>
    /// with GPU instancing instead of Unity's terrain tree renderer, which does not
    /// follow terrains moved by a floating origin. Tree data stays in TerrainData
    /// (treePrototypes, treeInstances), so it streams with the terrain tiles.
    /// <para>
    /// Each tile keeps its instances in a compute buffer for a single indirect
    /// impostor draw, and in 64 m cells for the near LOD meshes, which are drawn
    /// with Graphics.DrawMeshInstanced. Positions are relative to the terrain, and
    /// the terrain's current position is applied when drawing, so an origin shift
    /// costs nothing. Each instance near the camera keeps its level (LOD 0, LOD 1 or
    /// impostor); a level changes with <see cref="Hysteresis"/> and then cross-fades over
    /// <see cref="FadeSeconds"/> with a screen dither (shaders Mapify/TreeFoliage and
    /// Mapify/TreeImpostor), so a tree is only dithered for a moment after it switches,
    /// never while it stands still. The tile's indirect impostor draw covers instances
    /// beyond the LOD 1 dead zone; inside it, the impostors this renderer tracks are drawn
    /// from a small per-frame buffer. Near meshes cast shadows only within
    /// <see cref="ShadowDistance"/>; beyond <see cref="ShadowLod1Distance"/>, LOD 0 trees
    /// cast shadows with their lighter LOD 1 mesh. Call <see cref="SetTerrains"/> and then
    /// <see cref="Render"/> for each camera every frame; the draws go to that camera only.
    /// </para>
    /// </summary>
    public sealed class TreeRenderer : IDisposable
    {
        public const string ImpostorShaderName = "Mapify/TreeImpostor";
        public const string FoliageShaderName = "Mapify/TreeFoliage";
        public const int MaxPrototypes = 32;
        private const float CellSize = 64f;
        private const int BatchSize = 1023;
        private const byte UnknownLevel = 255;

        /// <summary>Whether this device can run the renderer (compute buffers for the impostors).</summary>
        public static bool Supported => SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing;

        /// <summary>Multiplies every LOD distance, on top of QualitySettings.lodBias.</summary>
        public float DistanceScale = 1f;

        /// <summary>Upper limit for the impostor distance in meters.</summary>
        public float MaxDistance = 6000f;

        /// <summary>Tiles built per <see cref="SetTerrains"/> call; the rest wait for later frames.</summary>
        public int MaxBuildsPerFrame = 2;

        /// <summary>Whether near LOD meshes cast shadows (per their renderers' settings).</summary>
        public bool Shadows = true;

        /// <summary>Near meshes cast shadows up to this distance (and QualitySettings.shadowDistance).</summary>
        public float ShadowDistance = 160f;

        /// <summary>
        /// Distance beyond which LOD 0 trees cast shadows using their LOD 1 mesh (ShadowsOnly)
        /// instead of the high-polygon LOD 0 mesh. Default Infinity keeps LOD 0 shadows everywhere.
        /// </summary>
        public float ShadowLod1Distance = float.PositiveInfinity;

        /// <summary>
        /// Upper bound on any prototype's LOD 0 distance at instance scale 1 (scaled by DistanceScale).
        /// Default Infinity leaves LOD 0 uncapped.
        /// </summary>
        public float MaxLod0Distance = float.PositiveInfinity;

        /// <summary>
        /// Upper bound on any prototype's LOD 1 distance at instance scale 1 (scaled by DistanceScale).
        /// Small understory prototypes (Size &lt; 25 m) scale down proportionally so ferns and shrubs
        /// switch to impostors at closer range instead of rendering 3D meshes 500 m away.
        /// Default Infinity leaves LOD 1 uncapped.
        /// </summary>
        public float MaxLod1Distance = float.PositiveInfinity;

        /// <summary>
        /// When true, compress QualitySettings.lodBias above 1.5 with <see cref="TreeLod.EffectiveBias"/>
        /// so high graphics settings combined with high vegetation quality do not push LOD 0 past 350 m.
        /// </summary>
        public bool CompressLodBias;

        /// <summary>
        /// When true, build per-tile spatial grids and impostor arrays on a background thread pool
        /// worker and upload the GPU buffer on the main thread when ready. Leave false for synchronous
        /// editor previews.
        /// </summary>
        public bool AsyncBuild;

        /// <summary>Maximum unloaded tiles kept in the TerrainData LRU cache so revisiting a tile is free.</summary>
        public int MaxCachedTiles = 24;

        /// <summary>Duration of the cross-fade after an instance changes level, in seconds (0 switches hard).</summary>
        public float FadeSeconds = 0.5f;

        /// <summary>Dead zone around each LOD distance, as a fraction of it, so instances do not flip back and forth.</summary>
        public float Hysteresis = 0.03f;

        /// <summary>Clock for the cross-fades in seconds; Time.unscaledTime unless a tool supplies its own.</summary>
        public Func<float> Clock = () => Time.unscaledTime;

        /// <summary>Global wind for Mapify/TreeFoliage: strength 0-1, speed, world direction x and z.</summary>
        public Vector4 Wind = new Vector4(0.3f, 1.2f, 0.8f, 0.6f);

        public struct Statistics
        {
            public int Tiles, TilesDrawn, NearInstances, Lod0Instances, Lod1Instances, FadingInstances, ShadowCasters, ShadowLod1Casters;
            public int NearDrawCalls, ImpostorDrawCalls, TrackedImpostors, CacheHits;
            public long LoadedInstances, ImpostorCandidates;
            public double CpuMilliseconds;
            public float EffectiveBias;
        }

        public Statistics LastFrame;

        [StructLayout(LayoutKind.Sequential)]
        private struct GpuTree
        {
            public Vector3 Position;
            public float Rotation;
            public float Width;
            public float Height;
            public float Prototype;
            public float Variation;
            public float Fade;       // dither parameter for tracked impostors (TreeLod.NearDither / FarDither)
        }

        private struct PrototypeBuildInfo
        {
            public bool Valid;
            public float Size;
            public float Lod1ScreenHeight;
        }

        private sealed class Prototype
        {
            public bool Valid;
            public TreeImpostor Impostor;
            public float Size;
            public readonly float[] ScreenHeights = new float[3];
            public readonly Mesh[] Meshes = new Mesh[2];
            public readonly Material[][] Materials = new Material[2][];
            public readonly Matrix4x4[] Offsets = new Matrix4x4[2];
            public readonly bool[] IsIdentityOffset = new bool[2];
            public readonly ShadowCastingMode[] ShadowModes = new ShadowCastingMode[2];
            public readonly float[] Distances = new float[3];   // this frame's transitions at scale 1
            public int Stamp;                                    // the Render call that computed Distances
            public readonly Batch[] Batches = new Batch[8];      // indexed by (level << 2) | (int)shadowMode
        }

        private sealed class Tile
        {
            public Terrain Terrain;
            public TerrainData Data;
            public Prototype[] Prototypes;
            public float[] PosX, PosY, PosZ;
            public float[] Rotations;
            public float[] Widths, Heights;
            public float[] CosW, SinW;     // precomputed cos(rot) * width, sin(rot) * width
            public float[] Variations;     // -1 .. 1
            public byte[] Kinds;
            public int CellsX, CellsZ;
            public float InvCellSize;
            public int[] CellStart;        // CSR offsets into CellItems, CellsX * CellsZ + 1 entries
            public int[] CellItems;
            public float[] CellMinX, CellMinY, CellMinZ, CellMaxX, CellMaxY, CellMaxZ;
            public float[] CellReach;      // max (size / LOD 1 screen height) * height scale; times the frame's LOD factor gives the cell's mesh reach
            public float[] CellMaxScale;   // max height scale, for the MaxDistance cap
            public float MaxReach, MaxScale;
            public byte[] Levels;          // per instance: the level shown (0 LOD 0, 1 LOD 1, 2 impostor) or UnknownLevel
            public byte[] FromLevels;      // per instance: the level it is fading from
            public float[] FadeStarts;     // per instance: when it last switched level (unscaled time)
            public int[] Seen;             // per instance: the Render call that last drew it as a mesh
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public Bounds LocalBounds;
            public int Kept;
            public GpuTree[] PendingGpu;   // cleared once uploaded to Instances
            public ComputeBuffer Instances, Arguments;
            public Material ImpostorMaterial;
            public readonly Vector4[] Rects = new Vector4[MaxPrototypes];
            public readonly Vector4[] Sizes = new Vector4[MaxPrototypes];
            public int LastUsedStamp;
        }

        private sealed class PendingBuild
        {
            public Terrain Terrain;
            public TerrainData Data;
            public Task<Tile> Task;
        }

        private readonly struct BatchKey : IEquatable<BatchKey>
        {
            public readonly Prototype Prototype;
            public readonly int Level;
            public readonly ShadowCastingMode ShadowMode;

            public BatchKey(Prototype prototype, int level, ShadowCastingMode shadowMode)
            {
                Prototype = prototype;
                Level = level;
                ShadowMode = shadowMode;
            }

            public bool Equals(BatchKey other) =>
                ReferenceEquals(Prototype, other.Prototype) && Level == other.Level && ShadowMode == other.ShadowMode;

            public override bool Equals(object obj) => obj is BatchKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Prototype != null ? Prototype.GetHashCode() : 0;
                    h = (h * 397) ^ Level;
                    h = (h * 397) ^ (int)ShadowMode;
                    return h;
                }
            }
        }

        private sealed class Batch
        {
            public Prototype Prototype;
            public int Level;
            public ShadowCastingMode ShadowMode;
            public readonly Matrix4x4[] Matrices = new Matrix4x4[BatchSize];
            public readonly float[] Variations = new float[BatchSize];
            public readonly float[] Fades = new float[BatchSize];
            public int Count, Layer;
            public bool InActiveList;
        }

        private struct VisibleTile
        {
            public Tile Tile;
            public Vector3 Origin;
            public Bounds Bounds;
            public float DistanceSq;
        }

        private struct FastFrustum
        {
            public float Nx0, Ny0, Nz0, D0;
            public float Nx1, Ny1, Nz1, D1;
            public float Nx2, Ny2, Nz2, D2;
            public float Nx3, Ny3, Nz3, D3;
            public float Nx4, Ny4, Nz4, D4;
            public float Nx5, Ny5, Nz5, D5;

            public void Load(Plane[] planes)
            {
                Vector3 n;
                n = planes[0].normal; Nx0 = n.x; Ny0 = n.y; Nz0 = n.z; D0 = planes[0].distance;
                n = planes[1].normal; Nx1 = n.x; Ny1 = n.y; Nz1 = n.z; D1 = planes[1].distance;
                n = planes[2].normal; Nx2 = n.x; Ny2 = n.y; Nz2 = n.z; D2 = planes[2].distance;
                n = planes[3].normal; Nx3 = n.x; Ny3 = n.y; Nz3 = n.z; D3 = planes[3].distance;
                n = planes[4].normal; Nx4 = n.x; Ny4 = n.y; Nz4 = n.z; D4 = planes[4].distance;
                n = planes[5].normal; Nx5 = n.x; Ny5 = n.y; Nz5 = n.z; D5 = planes[5].distance;
            }

            /// <summary>Returns -1 outside, 0 intersecting, +1 completely inside.</summary>
            public int TestAABB(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
            {
                bool inside = true;
                if (Nx0 * (Nx0 >= 0f ? maxX : minX) + Ny0 * (Ny0 >= 0f ? maxY : minY) + Nz0 * (Nz0 >= 0f ? maxZ : minZ) + D0 < 0f) return -1;
                if (Nx0 * (Nx0 >= 0f ? minX : maxX) + Ny0 * (Ny0 >= 0f ? minY : maxY) + Nz0 * (Nz0 >= 0f ? minZ : maxZ) + D0 < 0f) inside = false;

                if (Nx1 * (Nx1 >= 0f ? maxX : minX) + Ny1 * (Ny1 >= 0f ? maxY : minY) + Nz1 * (Nz1 >= 0f ? maxZ : minZ) + D1 < 0f) return -1;
                if (Nx1 * (Nx1 >= 0f ? minX : maxX) + Ny1 * (Ny1 >= 0f ? minY : maxY) + Nz1 * (Nz1 >= 0f ? minZ : maxZ) + D1 < 0f) inside = false;

                if (Nx2 * (Nx2 >= 0f ? maxX : minX) + Ny2 * (Ny2 >= 0f ? maxY : minY) + Nz2 * (Nz2 >= 0f ? maxZ : minZ) + D2 < 0f) return -1;
                if (Nx2 * (Nx2 >= 0f ? minX : maxX) + Ny2 * (Ny2 >= 0f ? minY : maxY) + Nz2 * (Nz2 >= 0f ? minZ : maxZ) + D2 < 0f) inside = false;

                if (Nx3 * (Nx3 >= 0f ? maxX : minX) + Ny3 * (Ny3 >= 0f ? maxY : minY) + Nz3 * (Nz3 >= 0f ? maxZ : minZ) + D3 < 0f) return -1;
                if (Nx3 * (Nx3 >= 0f ? minX : maxX) + Ny3 * (Ny3 >= 0f ? minY : maxY) + Nz3 * (Nz3 >= 0f ? minZ : maxZ) + D3 < 0f) inside = false;

                if (Nx4 * (Nx4 >= 0f ? maxX : minX) + Ny4 * (Ny4 >= 0f ? maxY : minY) + Nz4 * (Nz4 >= 0f ? maxZ : minZ) + D4 < 0f) return -1;
                if (Nx4 * (Nx4 >= 0f ? minX : maxX) + Ny4 * (Ny4 >= 0f ? minY : maxY) + Nz4 * (Nz4 >= 0f ? minZ : maxZ) + D4 < 0f) inside = false;

                if (Nx5 * (Nx5 >= 0f ? maxX : minX) + Ny5 * (Ny5 >= 0f ? maxY : minY) + Nz5 * (Nz5 >= 0f ? maxZ : minZ) + D5 < 0f) return -1;
                if (Nx5 * (Nx5 >= 0f ? minX : maxX) + Ny5 * (Ny5 >= 0f ? minY : maxY) + Nz5 * (Nz5 >= 0f ? minZ : maxZ) + D5 < 0f) inside = false;

                return inside ? 1 : 0;
            }

            public bool TestSphere(float cx, float cy, float cz, float radius)
            {
                float negR = -radius;
                if (Nx0 * cx + Ny0 * cy + Nz0 * cz + D0 < negR) return false;
                if (Nx1 * cx + Ny1 * cy + Nz1 * cz + D1 < negR) return false;
                if (Nx2 * cx + Ny2 * cy + Nz2 * cz + D2 < negR) return false;
                if (Nx3 * cx + Ny3 * cy + Nz3 * cz + D3 < negR) return false;
                if (Nx4 * cx + Ny4 * cy + Nz4 * cz + D4 < negR) return false;
                if (Nx5 * cx + Ny5 * cy + Nz5 * cz + D5 < negR) return false;
                return true;
            }
        }

        private readonly Dictionary<GameObject, Prototype> prototypes = new Dictionary<GameObject, Prototype>();
        private readonly Dictionary<Terrain, Tile> tiles = new Dictionary<Terrain, Tile>();
        private readonly Dictionary<TerrainData, Tile> cache = new Dictionary<TerrainData, Tile>();
        private readonly Dictionary<Terrain, TerrainData> rejected = new Dictionary<Terrain, TerrainData>();
        private readonly Dictionary<Terrain, PendingBuild> pending = new Dictionary<Terrain, PendingBuild>();
        private readonly HashSet<Terrain> seen = new HashSet<Terrain>();
        private readonly HashSet<Terrain> switchedOff = new HashSet<Terrain>();
        private readonly List<Terrain> stale = new List<Terrain>();
        private readonly List<Terrain> terrainScratch = new List<Terrain>();
        private readonly List<VisibleTile> visibleTiles = new List<VisibleTile>();
        private readonly Plane[] planes = new Plane[6];
        private FastFrustum frustum;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly Vector4[] ranges = new Vector4[MaxPrototypes];
        private int renderIndex = 1;   // Render calls so far; Tile.Seen compares against it
        private int cacheStamp;
        private int lastSetTerrainsCacheHits;

        // Impostors of tracked instances inside the LOD 1 dead zone, drawn per tile from one buffer.
        private struct TrackedRange
        {
            public Tile Tile;
            public int Start, Count, Layer;
            public Vector3 Origin;
            public Bounds Bounds;
        }
        private readonly List<TrackedRange> trackedRanges = new List<TrackedRange>();
        private GpuTree[] tracked = new GpuTree[1024];
        private int trackedCount;
        private ComputeBuffer trackedBuffer, trackedArguments;
        private uint[] trackedArgumentData = new uint[5 * 16];
        private readonly List<Batch> activeBatches = new List<Batch>(64);
        private readonly Dictionary<TerrainData, bool> usesRendererCache = new Dictionary<TerrainData, bool>();
        private readonly Dictionary<int, Stack<ComputeBuffer>> instanceBufferPool = new Dictionary<int, Stack<ComputeBuffer>>();
        private readonly Stack<ComputeBuffer> argumentBufferPool = new Stack<ComputeBuffer>();
        private readonly uint[] singleArgScratch = new uint[5];
        private int pooledInstanceCount;
        private const int MaxPooledInstanceBuffers = 32;
        private const int MaxPooledArgBuffers = 32;
        private readonly float[] lod0 = new float[MaxPrototypes], lod1 = new float[MaxPrototypes];
        private readonly float[] protoSize = new float[MaxPrototypes];
        private readonly Stopwatch watch = new Stopwatch();
        private Mesh quad;
        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private static readonly int OriginId = Shader.PropertyToID("_TileOrigin");
        private static readonly int RectId = Shader.PropertyToID("_ProtoRect");
        private static readonly int SizeId = Shader.PropertyToID("_ProtoSize");
        private static readonly int RangeId = Shader.PropertyToID("_ProtoRange");
        private static readonly int VariationId = Shader.PropertyToID("_TreeVariation");
        private static readonly int FadeId = Shader.PropertyToID("_TreeFade");
        private static readonly int WindId = Shader.PropertyToID("_MapifyTreeWind");
        private static readonly int SunFadeId = Shader.PropertyToID("_MapifyTreeSunFade");
        private static readonly int TrackedId = Shader.PropertyToID("_Tracked");
        private static readonly int OffsetId = Shader.PropertyToID("_InstanceOffset");

        /// <summary>Sun share of meshes beyond the shadow distance (matches the impostor's _DirectScale).</summary>
        public float UnshadowedSunShare = 0.75f;

        /// <summary>
        /// When true in play mode, clear TerrainData.treeInstances once the tile's instances
        /// have been copied for GPU rendering. Even with drawTreesAndFoliage = false, Unity
        /// re-transforms every TerrainData's native TreeDatabase on every floating-origin shift,
        /// costing ~1.7 ms per full tile (~80 ms across 47 tiles). Leave false in the Editor
        /// so authored TerrainData assets on disk are never modified.
        /// </summary>
        public bool ClearTerrainTreeInstancesAfterBuild;

        /// <summary>Whether a TerrainData's trees are drawn by this renderer.</summary>
        public static bool UsesRenderer(TerrainData data)
        {
            if (data == null || data.treeInstanceCount == 0) return false;
            foreach (TreePrototype p in data.treePrototypes)
                if (p.prefab != null && p.prefab.GetComponent<TreeImpostor>() != null)
                    return true;
            return false;
        }

        /// <summary>True while any background tile build is still in flight.</summary>
        public bool HasPendingBuilds => pending.Count > 0;

        /// <summary>True when active terrains still need to be started or finished building.</summary>
        public bool HasUnbuiltTerrains { get; private set; }

        /// <summary>
        /// Poll only in-flight async tile builds without re-scanning all active terrains.
        /// Uploads at most 1 completed tile per call to avoid main-thread spikes.
        /// </summary>
        public int PollPendingBuilds()
        {
            if (pending.Count == 0) return 0;
            Terrain readyTerrain = null;
            PendingBuild readyJob = null;
            foreach (KeyValuePair<Terrain, PendingBuild> pair in pending)
            {
                if (pair.Value.Task.IsCompleted)
                {
                    readyTerrain = pair.Key;
                    readyJob = pair.Value;
                    break;
                }
            }
            if (readyTerrain == null) return 0;
            pending.Remove(readyTerrain);
            if (readyJob.Task.IsFaulted)
            {
                Debug.LogException(readyJob.Task.Exception);
                return 0;
            }
            if (readyTerrain == null || readyTerrain.terrainData != readyJob.Data)
                return 0;
            Tile built = readyJob.Task.Result;
            UploadTile(built);
            if (tiles.TryGetValue(readyTerrain, out Tile existing) && existing != null)
                StashOrRelease(existing);
            built.Terrain = readyTerrain;
            built.LastUsedStamp = ++cacheStamp;
            tiles[readyTerrain] = built;
            return 1;
        }

        private bool UsesRendererCached(TerrainData data)
        {
            if (data == null) return false;
            if (usesRendererCache.TryGetValue(data, out bool cached)) return cached;
            if (usesRendererCache.Count >= 128)
            {
                List<TerrainData> dead = null;
                foreach (TerrainData key in usesRendererCache.Keys)
                {
                    if (key == null)
                    {
                        if (dead == null) dead = new List<TerrainData>();
                        dead.Add(key);
                    }
                }
                if (dead != null)
                    for (int i = 0; i < dead.Count; i++)
                        usesRendererCache.Remove(dead[i]);
            }
            bool result = UsesRenderer(data);
            usesRendererCache[data] = result;
            return result;
        }

        /// <summary>
        /// Track the terrains to draw: builds tiles for new terrains (or terrains
        /// given new TerrainData) and caches or frees tiles that are no longer listed.
        /// Terrains whose trees this renderer draws get drawTreesAndFoliage = false.
        /// Returns the number of newly built tiles activated this call.
        /// </summary>
        public int SetTerrains(IEnumerable<Terrain> terrains)
        {
            if (terrains is List<Terrain> list) return SetTerrains(list);
            terrainScratch.Clear();
            foreach (Terrain t in terrains) terrainScratch.Add(t);
            return SetTerrains(terrainScratch);
        }

        /// <summary>Zero-boxing overload of <see cref="SetTerrains(IEnumerable{Terrain})"/>.</summary>
        public int SetTerrains(List<Terrain> terrains)
        {
            seen.Clear();
            int builds = 0;
            int cacheHits = 0;
            int started = 0;
            int unbuiltRemaining = 0;
            int maxPending = Math.Max(MaxBuildsPerFrame, 3);

            for (int idx = 0; idx < terrains.Count; idx++)
            {
                Terrain terrain = terrains[idx];
                if (terrain == null || terrain.terrainData == null) continue;
                seen.Add(terrain);
                TerrainData data = terrain.terrainData;

                if (tiles.TryGetValue(terrain, out Tile existing) && existing.Data == data) continue;
                if (rejected.TryGetValue(terrain, out TerrainData known) && known == data) continue;

                if (!UsesRendererCached(data))
                {
                    rejected[terrain] = data;
                    if (switchedOff.Remove(terrain)) terrain.drawTreesAndFoliage = true;
                    continue;
                }
                rejected.Remove(terrain);
                terrain.drawTreesAndFoliage = false;
                switchedOff.Add(terrain);

                // Reuse a recently unloaded tile for the same TerrainData without rebuilding.
                if (cache.TryGetValue(data, out Tile cached))
                {
                    cache.Remove(data);
                    if (existing != null) StashOrRelease(existing);
                    cached.Terrain = terrain;
                    cached.LastUsedStamp = ++cacheStamp;
                    tiles[terrain] = cached;
                    pending.Remove(terrain);
                    cacheHits++;
                    continue;
                }

                // Finish an in-flight background build if it matches this terrain's current data.
                // Cap main-thread uploads to 1 per frame so multiple completions never spike one frame.
                if (pending.TryGetValue(terrain, out PendingBuild job))
                {
                    if (job.Data == data)
                    {
                        if (job.Task.IsCompleted && builds == 0)
                        {
                            pending.Remove(terrain);
                            if (job.Task.IsFaulted)
                            {
                                Debug.LogException(job.Task.Exception);
                            }
                            else
                            {
                                Tile built = job.Task.Result;
                                UploadTile(built);
                                if (existing != null) StashOrRelease(existing);
                                built.Terrain = terrain;
                                built.LastUsedStamp = ++cacheStamp;
                                tiles[terrain] = built;
                                builds++;
                            }
                        }
                        else
                        {
                            unbuiltRemaining++;
                        }
                        continue;
                    }
                    // Terrain was reassigned to a different TerrainData while building; drop reference.
                    pending.Remove(terrain);
                }

                if (AsyncBuild)
                {
                    if (started >= MaxBuildsPerFrame || pending.Count >= maxPending)
                    {
                        unbuiltRemaining++;
                        continue;
                    }
                    pending[terrain] = StartAsyncBuild(terrain);
                    started++;
                    unbuiltRemaining++;
                }
                else
                {
                    if (builds >= MaxBuildsPerFrame)
                    {
                        unbuiltRemaining++;
                        continue;
                    }
                    if (existing != null) StashOrRelease(existing);
                    Tile built = Build(terrain);
                    built.LastUsedStamp = ++cacheStamp;
                    tiles[terrain] = built;
                    builds++;
                }
            }

            // Move unloaded active tiles to the LRU cache (or release if cache disabled).
            stale.Clear();
            foreach (KeyValuePair<Terrain, Tile> pair in tiles)
                if (pair.Key == null || !seen.Contains(pair.Key) || pair.Key.terrainData != pair.Value.Data)
                    stale.Add(pair.Key);
            foreach (Terrain terrain in stale)
            {
                StashOrRelease(tiles[terrain]);
                tiles.Remove(terrain);
            }

            // Drop pending builds whose terrain left the active set.
            if (pending.Count > 0)
            {
                stale.Clear();
                foreach (KeyValuePair<Terrain, PendingBuild> pair in pending)
                    if (pair.Key == null || !seen.Contains(pair.Key) || pair.Key.terrainData != pair.Value.Data)
                        stale.Add(pair.Key);
                foreach (Terrain terrain in stale)
                    pending.Remove(terrain);
            }

            stale.Clear();
            foreach (Terrain terrain in rejected.Keys)
                if (terrain == null || !seen.Contains(terrain))
                    stale.Add(terrain);
            foreach (Terrain terrain in stale) rejected.Remove(terrain);

            PruneCache();
            HasUnbuiltTerrains = unbuiltRemaining > 0;
            lastSetTerrainsCacheHits = cacheHits;
            return builds;
        }

        private void StashOrRelease(Tile tile)
        {
            if (tile == null) return;
            tile.Terrain = null;
            if (MaxCachedTiles > 0 && tile.Data != null && !cache.ContainsKey(tile.Data))
            {
                tile.LastUsedStamp = ++cacheStamp;
                cache[tile.Data] = tile;
                return;
            }
            Release(tile);
        }

        private void PruneCache()
        {
            if (cache.Count == 0) return;
            // Remove entries whose TerrainData Unity destroyed.
            List<TerrainData> dead = null;
            foreach (KeyValuePair<TerrainData, Tile> pair in cache)
            {
                if (pair.Key == null)
                {
                    if (dead == null) dead = new List<TerrainData>();
                    dead.Add(pair.Key);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    Release(cache[dead[i]]);
                    cache.Remove(dead[i]);
                }
            }
            while (cache.Count > MaxCachedTiles)
            {
                TerrainData oldestKey = null;
                int oldestStamp = int.MaxValue;
                foreach (KeyValuePair<TerrainData, Tile> pair in cache)
                {
                    if (pair.Value.LastUsedStamp < oldestStamp)
                    {
                        oldestStamp = pair.Value.LastUsedStamp;
                        oldestKey = pair.Key;
                    }
                }
                if (oldestKey == null) break;
                Release(cache[oldestKey]);
                cache.Remove(oldestKey);
            }
        }

        /// <summary>Issue this frame's tree draws for <paramref name="camera"/>.</summary>
        public void Render(Camera camera)
        {
            watch.Restart();
            var stats = new Statistics { Tiles = tiles.Count, CacheHits = lastSetTerrainsCacheHits };
            if (camera == null || tiles.Count == 0)
            {
                LastFrame = stats;
                return;
            }
            EnsureQuad();
            Shader.SetGlobalVector(WindId, Wind);
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            frustum.Load(planes);
            Vector3 eye = camera.transform.position;
            float bias = CompressLodBias
                ? TreeLod.EffectiveBias(QualitySettings.lodBias, DistanceScale)
                : Mathf.Max(0.01f, QualitySettings.lodBias * DistanceScale);
            stats.EffectiveBias = bias;
            float fov = camera.orthographic ? 60f : camera.fieldOfView;
            float margin = Mathf.Clamp(Hysteresis, 0f, 0.25f);
            float ownedScale = 1f + 2f * margin;
            float shadowReach = Shadows ? Mathf.Min(ShadowDistance, QualitySettings.shadowDistance) : 0f;
            float shadowReachSq = shadowReach * shadowReach;
            float shadowLod1Dist = ShadowLod1Distance;
            float maxLod0 = float.IsInfinity(MaxLod0Distance) ? MaxDistance : Mathf.Min(MaxLod0Distance * Mathf.Max(DistanceScale, 0.1f), MaxDistance);
            float maxLod1 = float.IsInfinity(MaxLod1Distance) ? MaxDistance : Mathf.Min(MaxLod1Distance * Mathf.Max(DistanceScale, 0.1f), MaxDistance);
            Shader.SetGlobalVector(SunFadeId, new Vector4(shadowReach, shadowReach * 1.6f + 1f, UnshadowedSunShare, 0));
            int frame = ++renderIndex;
            float now = Clock != null ? Clock() : Time.unscaledTime;
            trackedCount = 0;
            trackedRanges.Clear();
            float lodFactor = TreeLod.Distance(1f, 1f, fov, bias);   // distance = size / screen height * lodFactor

            // Transition distances per prototype, computed once per Render (no allocation).
            foreach (Tile tile in tiles.Values)
                foreach (Prototype p in tile.Prototypes)
                {
                    if (p == null || !p.Valid || p.Stamp == frame) continue;
                    float protoMaxLod1 = float.IsInfinity(MaxLod1Distance) ? MaxDistance : maxLod1 * Mathf.Clamp(p.Size / 25f, 0.45f, 1f);
                    p.Distances[0] = Mathf.Min(TreeLod.Distance(p.Size, p.ScreenHeights[0], fov, bias), maxLod0);
                    p.Distances[1] = Mathf.Min(TreeLod.Distance(p.Size, p.ScreenHeights[1], fov, bias), protoMaxLod1);
                    if (p.Distances[0] > p.Distances[1]) p.Distances[0] = p.Distances[1];
                    p.Distances[2] = Mathf.Min(TreeLod.Distance(p.Size, p.ScreenHeights[2], fov, bias), MaxDistance);
                    p.Stamp = frame;
                }
            for (int bIdx = 0; bIdx < activeBatches.Count; bIdx++)
            {
                Batch b = activeBatches[bIdx];
                b.Count = 0;
                b.InActiveList = false;
            }
            activeBatches.Clear();

            // Collect frustum-visible tiles and sort front-to-back so closer ridges write depth first.
            visibleTiles.Clear();
            foreach (Tile tile in tiles.Values)
            {
                stats.LoadedInstances += tile.Kept;
                if (!tile.Terrain.isActiveAndEnabled) continue;
                Vector3 origin = tile.Terrain.GetPosition();
                float wMinX = tile.MinX + origin.x, wMinY = tile.MinY + origin.y, wMinZ = tile.MinZ + origin.z;
                float wMaxX = tile.MaxX + origin.x, wMaxY = tile.MaxY + origin.y, wMaxZ = tile.MaxZ + origin.z;
                if (frustum.TestAABB(wMinX, wMinY, wMinZ, wMaxX, wMaxY, wMaxZ) < 0) continue;
                float distSq = TreeLod.DistanceToBoxSq(eye.x, eye.y, eye.z, wMinX, wMinY, wMinZ, wMaxX, wMaxY, wMaxZ);
                visibleTiles.Add(new VisibleTile
                {
                    Tile = tile,
                    Origin = origin,
                    Bounds = new Bounds(tile.LocalBounds.center + origin, tile.LocalBounds.size),
                    DistanceSq = distSq,
                });
            }
            SortVisibleTiles(visibleTiles);

            for (int tIdx = 0; tIdx < visibleTiles.Count; tIdx++)
            {
                VisibleTile vt = visibleTiles[tIdx];
                Tile tile = vt.Tile;
                Vector3 origin = vt.Origin;
                stats.TilesDrawn++;
                int layer = tile.Terrain.gameObject.layer;

                // Impostors: one indirect draw for the tile; the shader hides instances
                // inside the LOD 1 dead zone (tracked here) or beyond the cull distance.
                bool impostors = tile.ImpostorMaterial != null && tile.Instances != null;
                float maxTileImpostorDist = MaxDistance * tile.MaxScale;
                if (impostors && vt.DistanceSq <= maxTileImpostorDist * maxTileImpostorDist)
                {
                    SetImpostorBlock(tile, origin, tile.Instances, 0f, margin);
                    Graphics.DrawMeshInstancedIndirect(quad, 0, tile.ImpostorMaterial, vt.Bounds, tile.Arguments, 0, block,
                                                       ShadowCastingMode.Off, false, layer, camera, LightProbeUsage.Off);
                    stats.ImpostorDrawCalls++;
                    stats.ImpostorCandidates += tile.Kept;
                }

                // Tile-level near-mesh early-out: skip all 256 cells when the entire tile is beyond LOD 1 reach.
                float tileReach = Mathf.Min(tile.MaxReach * lodFactor, maxLod1 * tile.MaxScale) * ownedScale;
                if (vt.DistanceSq > tileReach * tileReach) continue;

                // Near meshes: only iterate 64 m cells within tileReach of the camera.
                int protoCount = tile.Prototypes.Length;
                for (int i = 0; i < protoCount; i++)
                {
                    Prototype p = tile.Prototypes[i];
                    bool valid = p != null && p.Valid;
                    lod0[i] = valid ? p.Distances[0] : 0f;
                    lod1[i] = valid ? p.Distances[1] : 0f;
                    protoSize[i] = valid ? p.Size : 0f;
                }

                float ox = origin.x, oy = origin.y, oz = origin.z;
                float lx = eye.x - ox, ly = eye.y - oy, lz = eye.z - oz;
                float invCell = tile.InvCellSize;
                int cx0 = Mathf.Max(0, Mathf.FloorToInt((lx - tileReach) * invCell));
                int cx1 = Mathf.Min(tile.CellsX - 1, Mathf.FloorToInt((lx + tileReach) * invCell));
                int cz0 = Mathf.Max(0, Mathf.FloorToInt((lz - tileReach) * invCell));
                int cz1 = Mathf.Min(tile.CellsZ - 1, Mathf.FloorToInt((lz + tileReach) * invCell));
                if (cx0 > cx1 || cz0 > cz1) continue;

                int[] cellStart = tile.CellStart;
                int[] cellItems = tile.CellItems;
                float[] cMinX = tile.CellMinX, cMinY = tile.CellMinY, cMinZ = tile.CellMinZ;
                float[] cMaxX = tile.CellMaxX, cMaxY = tile.CellMaxY, cMaxZ = tile.CellMaxZ;
                float[] cReach = tile.CellReach, cMaxScale = tile.CellMaxScale;
                float[] posX = tile.PosX, posY = tile.PosY, posZ = tile.PosZ;
                float[] heights = tile.Heights, widths = tile.Widths;
                byte[] kinds = tile.Kinds;
                byte[] levels = tile.Levels, fromLevels = tile.FromLevels;
                float[] fadeStarts = tile.FadeStarts;
                int[] seenFrames = tile.Seen;
                Prototype[] tileProtos = tile.Prototypes;

                int trackedStart = trackedCount;
                for (int cz = cz0; cz <= cz1; cz++)
                {
                    int rowOffset = cz * tile.CellsX;
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        int c = rowOffset + cx;
                        int start = cellStart[c], end = cellStart[c + 1];
                        if (start == end) continue;
                        float reach = Mathf.Min(cReach[c] * lodFactor, maxLod1 * cMaxScale[c]) * ownedScale;
                        if (TreeLod.DistanceToBoxSq(lx, ly, lz, cMinX[c], cMinY[c], cMinZ[c], cMaxX[c], cMaxY[c], cMaxZ[c]) > reach * reach) continue;
                        int cellVis = frustum.TestAABB(cMinX[c] + ox, cMinY[c] + oy, cMinZ[c] + oz, cMaxX[c] + ox, cMaxY[c] + oy, cMaxZ[c] + oz);
                        if (cellVis < 0) continue;

                        for (int k = start; k < end; k++)
                        {
                            int i = cellItems[k];
                            int kind = kinds[i];
                            float hs = heights[i];
                            float lod1End = lod1[kind] * hs;
                            float owned = lod1End * ownedScale;   // beyond this the tile's impostor draw has it
                            float dx = lx - posX[i], dy = ly - posY[i], dz = lz - posZ[i];
                            float sqr = dx * dx + dy * dy + dz * dz;
                            if (sqr >= owned * owned) continue;

                            bool shadowRange = sqr < shadowReachSq;
                            // For cells straddling the frustum edge, skip non-shadow-casting trees outside the view.
                            if (cellVis == 0 && !shadowRange)
                            {
                                float halfH = protoSize[kind] * hs * 0.5f;
                                float radius = halfH + protoSize[kind] * widths[i] * 0.35f + 1f;
                                if (!frustum.TestSphere(ox + posX[i], oy + posY[i] + halfH, oz + posZ[i], radius))
                                    continue;
                            }

                            float distance = Mathf.Sqrt(sqr);
                            float lod0End = lod0[kind] * hs;

                            // Level with hysteresis; after a change, cross-fade for FadeSeconds. An
                            // instance not tracked in the previous Render starts settled.
                            byte level = levels[i];
                            if (level == UnknownLevel || seenFrames[i] != frame - 1)
                            {
                                level = (byte)TreeLod.SettledLevel(distance, lod0End, lod1End);
                                fromLevels[i] = level;
                                fadeStarts[i] = float.MinValue;
                            }
                            else
                            {
                                int next = TreeLod.NextLevel(level, distance, lod0End, lod1End, margin);
                                if (next != level)
                                {
                                    // A change during a fade starts from the level that was fading in.
                                    fromLevels[i] = level;
                                    level = (byte)next;
                                    fadeStarts[i] = now;
                                }
                            }
                            levels[i] = level;
                            seenFrames[i] = frame;
                            int from = fromLevels[i];
                            float progress = fadeStarts[i] == float.MinValue ? 1f : TreeLod.TimeFade(now, fadeStarts[i], FadeSeconds);
                            if (progress >= 1f && from != level)
                            {
                                fromLevels[i] = level;
                                from = level;
                            }
                            bool fading = from != level;
                            if (level < 2 || from < 2) stats.NearInstances++;
                            if (fading) stats.FadingInstances++;

                            Prototype p = tileProtos[kind];
                            // The level fading out keeps the pixels a NearDither keeps, the level
                            // fading in the complementary ones; shadows come from the nearer mesh.
                            if (fading)
                            {
                                int shadowLevel = Math.Min(from, level);
                                Draw(tile, i, p, from, TreeLod.NearDither(progress), shadowRange && from == shadowLevel, distance >= shadowLod1Dist, ox, oy, oz, layer, impostors, camera, ref stats);
                                Draw(tile, i, p, level, TreeLod.FarDither(progress), shadowRange && level == shadowLevel && from != shadowLevel, distance >= shadowLod1Dist, ox, oy, oz, layer, impostors, camera, ref stats);
                            }
                            else
                            {
                                Draw(tile, i, p, level, 0f, shadowRange, distance >= shadowLod1Dist, ox, oy, oz, layer, impostors, camera, ref stats);
                            }
                        }
                    }
                }
                if (trackedCount > trackedStart)
                    trackedRanges.Add(new TrackedRange { Tile = tile, Start = trackedStart, Count = trackedCount - trackedStart, Layer = layer, Origin = origin, Bounds = vt.Bounds });
            }
            for (int bIdx = 0; bIdx < activeBatches.Count; bIdx++)
            {
                Batch b = activeBatches[bIdx];
                Flush(b.Prototype, b.Level, b.ShadowMode, b, camera, ref stats);
            }
            DrawTracked(camera, margin, ref stats);
            stats.CpuMilliseconds = watch.Elapsed.TotalMilliseconds;
            LastFrame = stats;
        }

        private static void SortVisibleTiles(List<VisibleTile> list)
        {
            // Insertion sort: tiny N (10-49 tiles), zero allocation, fast on nearly-sorted orders.
            for (int i = 1; i < list.Count; i++)
            {
                VisibleTile key = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].DistanceSq > key.DistanceSq)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        /// <summary>Draw instance <paramref name="i"/> at <paramref name="level"/> with dither parameter <paramref name="fade"/>.</summary>
        private void Draw(Tile tile, int i, Prototype p, int level, float fade, bool shadows, bool useLod1Shadow,
                          float ox, float oy, float oz, int layer, bool impostors, Camera camera, ref Statistics stats)
        {
            if (level == 2)
            {
                if (!impostors) return;
                if (trackedCount == tracked.Length) Array.Resize(ref tracked, tracked.Length * 2);
                tracked[trackedCount++] = new GpuTree
                {
                    Position = new Vector3(tile.PosX[i], tile.PosY[i], tile.PosZ[i]),
                    Rotation = tile.Rotations[i],
                    Width = tile.Widths[i],
                    Height = tile.Heights[i],
                    Prototype = tile.Kinds[i],
                    Variation = tile.Variations[i],
                    Fade = fade,
                };
                stats.TrackedImpostors++;
                return;
            }

            float cosW = tile.CosW[i], sinW = tile.SinW[i], hs = tile.Heights[i];
            float tx = ox + tile.PosX[i], ty = oy + tile.PosY[i], tz = oz + tile.PosZ[i];
            float variation = tile.Variations[i];
            bool casts = shadows && p.ShadowModes[level] != ShadowCastingMode.Off;

            // Beyond ShadowLod1Distance, cast shadows from the lighter LOD 1 mesh instead of LOD 0.
            if (casts && level == 0 && useLod1Shadow && p.Meshes[1] != null && p.ShadowModes[1] != ShadowCastingMode.Off)
            {
                Add(p, 0, cosW, sinW, hs, tx, ty, tz, variation, fade, ShadowCastingMode.Off, layer, camera, ref stats);
                Add(p, 1, cosW, sinW, hs, tx, ty, tz, variation, 0f, ShadowCastingMode.ShadowsOnly, layer, camera, ref stats);
                stats.ShadowCasters++;
                stats.ShadowLod1Casters++;
                stats.Lod0Instances++;
                return;
            }

            ShadowCastingMode mode = casts ? p.ShadowModes[level] : ShadowCastingMode.Off;
            if (casts) stats.ShadowCasters++;
            Add(p, level, cosW, sinW, hs, tx, ty, tz, variation, fade, mode, layer, camera, ref stats);
            if (level == 0) stats.Lod0Instances++;
            else stats.Lod1Instances++;
        }

        private void SetImpostorBlock(Tile tile, Vector3 origin, ComputeBuffer instances, float trackedMode, float margin)
        {
            for (int i = 0; i < tile.Prototypes.Length && i < MaxPrototypes; i++)
            {
                Prototype p = tile.Prototypes[i];
                ranges[i] = p != null && p.Valid ? new Vector4(p.Distances[1], p.Distances[2], 2 * margin, 0) : Vector4.zero;
            }
            block.Clear();
            block.SetBuffer(InstancesId, instances);
            block.SetVector(OriginId, origin);
            block.SetVectorArray(RectId, tile.Rects);
            block.SetVectorArray(SizeId, tile.Sizes);
            block.SetVectorArray(RangeId, ranges);
            block.SetFloat(TrackedId, trackedMode);
        }

        /// <summary>Upload this frame's tracked impostors and draw them, one indirect draw per tile.</summary>
        private void DrawTracked(Camera camera, float margin, ref Statistics stats)
        {
            if (trackedRanges.Count == 0) return;
            int stride = Marshal.SizeOf(typeof(GpuTree));
            if (trackedBuffer == null || trackedBuffer.count < trackedCount)
            {
                trackedBuffer?.Release();
                trackedBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Math.Max(trackedCount, 1024)), stride);
            }
            trackedBuffer.SetData(tracked, 0, 0, trackedCount);
            int slots = trackedRanges.Count;
            if (trackedArgumentData.Length < 5 * slots) trackedArgumentData = new uint[5 * Mathf.NextPowerOfTwo(slots)];
            if (trackedArguments == null || trackedArguments.count < trackedArgumentData.Length)
            {
                trackedArguments?.Release();
                trackedArguments = new ComputeBuffer(trackedArgumentData.Length, sizeof(uint), ComputeBufferType.IndirectArguments);
            }
            uint indexCount = quad.GetIndexCount(0);
            for (int j = 0; j < slots; j++)
            {
                trackedArgumentData[5 * j] = indexCount;
                trackedArgumentData[5 * j + 1] = (uint)trackedRanges[j].Count;
                trackedArgumentData[5 * j + 2] = trackedArgumentData[5 * j + 3] = trackedArgumentData[5 * j + 4] = 0;
            }
            trackedArguments.SetData(trackedArgumentData, 0, 0, 5 * slots);
            for (int j = 0; j < slots; j++)
            {
                TrackedRange r = trackedRanges[j];
                SetImpostorBlock(r.Tile, r.Origin, trackedBuffer, 1f, margin);
                block.SetFloat(OffsetId, r.Start);
                Graphics.DrawMeshInstancedIndirect(quad, 0, r.Tile.ImpostorMaterial, r.Bounds, trackedArguments, 5 * sizeof(uint) * j, block,
                                                   ShadowCastingMode.Off, false, r.Layer, camera, LightProbeUsage.Off);
                stats.ImpostorDrawCalls++;
            }
        }

        private void Add(Prototype p, int level, float cosW, float sinW, float hs, float tx, float ty, float tz,
                         float variation, float fade, ShadowCastingMode shadowMode, int layer, Camera camera, ref Statistics stats)
        {
            int slot = (level << 2) | ((int)shadowMode & 3);
            Batch batch = p.Batches[slot];
            if (batch == null)
            {
                batch = new Batch { Prototype = p, Level = level, ShadowMode = shadowMode };
                p.Batches[slot] = batch;
            }
            if (!batch.InActiveList)
            {
                batch.InActiveList = true;
                activeBatches.Add(batch);
            }
            batch.Layer = layer;
            int idx = batch.Count;
            if (p.IsIdentityOffset[level])
            {
                ref Matrix4x4 dst = ref batch.Matrices[idx];
                dst.m00 = cosW;  dst.m01 = 0f; dst.m02 = sinW; dst.m03 = tx;
                dst.m10 = 0f;    dst.m11 = hs; dst.m12 = 0f;   dst.m13 = ty;
                dst.m20 = -sinW; dst.m21 = 0f; dst.m22 = cosW; dst.m23 = tz;
                dst.m30 = 0f;    dst.m31 = 0f; dst.m32 = 0f;   dst.m33 = 1f;
            }
            else
            {
                var m = new Matrix4x4
                {
                    m00 = cosW,  m01 = 0f, m02 = sinW, m03 = tx,
                    m10 = 0f,    m11 = hs, m12 = 0f,   m13 = ty,
                    m20 = -sinW, m21 = 0f, m22 = cosW, m23 = tz,
                    m30 = 0f,    m31 = 0f, m32 = 0f,   m33 = 1f,
                };
                batch.Matrices[idx] = m * p.Offsets[level];
            }
            batch.Variations[idx] = variation;
            batch.Fades[idx] = fade;
            batch.Count = idx + 1;
            if (batch.Count == BatchSize) Flush(p, level, shadowMode, batch, camera, ref stats);
        }

        private void Flush(Prototype p, int level, ShadowCastingMode shadowMode, Batch batch, Camera camera, ref Statistics stats)
        {
            if (batch.Count == 0) return;
            Mesh mesh = p.Meshes[level];
            // Unity can destroy the shared mesh before the last camera pass during unload.
            // Discard the queued matrices even when a full batch cannot be drawn.
            if (mesh == null)
            {
                batch.Count = 0;
                return;
            }
            Material[] materials = p.Materials[level];
            block.Clear();
            block.SetFloatArray(VariationId, batch.Variations);
            block.SetFloatArray(FadeId, batch.Fades);
            bool receiveShadows = shadowMode != ShadowCastingMode.ShadowsOnly;
            for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
            {
                if (materials[s] == null) continue;
                Graphics.DrawMeshInstanced(mesh, s, materials[s], batch.Matrices, batch.Count, block, shadowMode, receiveShadows, batch.Layer, camera,
                                           LightProbeUsage.Off);
                stats.NearDrawCalls++;
            }
            batch.Count = 0;
        }

        private static bool IsNearIdentity(Matrix4x4 m)
        {
            return Mathf.Abs(m.m00 - 1f) < 1e-5f && Mathf.Abs(m.m11 - 1f) < 1e-5f && Mathf.Abs(m.m22 - 1f) < 1e-5f && Mathf.Abs(m.m33 - 1f) < 1e-5f
                && Mathf.Abs(m.m01) < 1e-5f && Mathf.Abs(m.m02) < 1e-5f && Mathf.Abs(m.m03) < 1e-5f
                && Mathf.Abs(m.m10) < 1e-5f && Mathf.Abs(m.m12) < 1e-5f && Mathf.Abs(m.m13) < 1e-5f
                && Mathf.Abs(m.m20) < 1e-5f && Mathf.Abs(m.m21) < 1e-5f && Mathf.Abs(m.m23) < 1e-5f
                && Mathf.Abs(m.m30) < 1e-5f && Mathf.Abs(m.m31) < 1e-5f && Mathf.Abs(m.m32) < 1e-5f;
        }

        private Prototype GetPrototype(GameObject prefab)
        {
            if (prefab == null) return null;
            if (prototypes.TryGetValue(prefab, out Prototype p)) return p;
            p = new Prototype { Impostor = prefab.GetComponent<TreeImpostor>() };
            LODGroup group = prefab.GetComponent<LODGroup>();
            if (p.Impostor != null && group != null)
            {
                LOD[] lods = group.GetLODs();
                p.Size = group.size * Mathf.Max(prefab.transform.lossyScale.x, prefab.transform.lossyScale.y);
                p.Valid = lods.Length >= 3 && p.Size > 0;
                for (int level = 0; level < 2 && p.Valid; level++)
                {
                    Renderer renderer = lods[level].renderers != null && lods[level].renderers.Length > 0 ? lods[level].renderers[0] : null;
                    MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
                    if (filter == null || filter.sharedMesh == null)
                    {
                        p.Valid = false;
                        break;
                    }
                    p.Meshes[level] = filter.sharedMesh;
                    p.Materials[level] = renderer.sharedMaterials;
                    p.ShadowModes[level] = renderer.shadowCastingMode;
                    p.Offsets[level] = prefab.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                    p.IsIdentityOffset[level] = IsNearIdentity(p.Offsets[level]);
                }
                if (p.Valid)
                {
                    p.ScreenHeights[0] = lods[0].screenRelativeTransitionHeight;
                    p.ScreenHeights[1] = lods[1].screenRelativeTransitionHeight;
                    p.ScreenHeights[2] = Mathf.Max(lods[lods.Length - 1].screenRelativeTransitionHeight, 1e-4f);
                }
            }
            if (!p.Valid) Debug.LogWarning($"Mapify trees: prototype '{prefab.name}' needs a TreeImpostor and an LODGroup with three levels and mesh renderers");
            prototypes[prefab] = p;
            return p;
        }

        /// <summary>A stable per-tile salt (string.GetHashCode differs between runtimes).</summary>
        private static int Salt(string name)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in name ?? "")
                    h = (h ^ ch) * 16777619;
                return (int)h;
            }
        }

        private Tile PrepareTileShell(Terrain terrain, out TreeInstance[] instances, out PrototypeBuildInfo[] protoInfos, out Vector3 size, out int salt)
        {
            TerrainData data = terrain.terrainData;
            TreePrototype[] treePrototypes = data.treePrototypes;
            instances = data.treeInstances;
            if (ClearTerrainTreeInstancesAfterBuild && Application.isPlaying && instances.Length > 0)
                data.SetTreeInstances(Array.Empty<TreeInstance>(), false);
            size = data.size;
            salt = Salt(data.name);
            int protoCount = Mathf.Min(treePrototypes.Length, MaxPrototypes);
            var tile = new Tile
            {
                Terrain = terrain,
                Data = data,
                Prototypes = new Prototype[protoCount],
                CellsX = Mathf.Max(1, Mathf.CeilToInt(size.x / CellSize)),
                CellsZ = Mathf.Max(1, Mathf.CeilToInt(size.z / CellSize)),
                InvCellSize = 1f / CellSize,
            };
            protoInfos = new PrototypeBuildInfo[protoCount];
            for (int i = 0; i < protoCount; i++)
            {
                Prototype p = GetPrototype(treePrototypes[i].prefab);
                tile.Prototypes[i] = p;
                if (p == null || !p.Valid) continue;
                protoInfos[i] = new PrototypeBuildInfo { Valid = true, Size = p.Size, Lod1ScreenHeight = p.ScreenHeights[1] };
                if (tile.ImpostorMaterial == null) tile.ImpostorMaterial = p.Impostor.material;
                Rect r = p.Impostor.atlasRect;
                tile.Rects[i] = new Vector4(r.x, r.y, r.width, r.height);
                tile.Sizes[i] = new Vector4(p.Impostor.width, p.Impostor.height, p.Impostor.bottom, Mathf.Max(1, p.Impostor.frames));
            }
            return tile;
        }

        private static readonly object ScratchPoolLock = new object();
        private static readonly Stack<GpuTree[]> GpuScratchPool = new Stack<GpuTree[]>();
        private static readonly Stack<int[]> CellOfScratchPool = new Stack<int[]>();

        private static GpuTree[] RentGpuScratch(int minLength)
        {
            lock (ScratchPoolLock)
            {
                if (GpuScratchPool.Count > 0)
                {
                    GpuTree[] buf = GpuScratchPool.Pop();
                    if (buf.Length >= minLength) return buf;
                }
            }
            return new GpuTree[Math.Max(minLength, 4096)];
        }

        private static void ReturnGpuScratch(GpuTree[] buf)
        {
            if (buf == null) return;
            lock (ScratchPoolLock)
            {
                if (GpuScratchPool.Count < 4) GpuScratchPool.Push(buf);
            }
        }

        private static int[] RentCellOfScratch(int minLength)
        {
            lock (ScratchPoolLock)
            {
                if (CellOfScratchPool.Count > 0)
                {
                    int[] buf = CellOfScratchPool.Pop();
                    if (buf.Length >= minLength) return buf;
                }
            }
            return new int[Math.Max(minLength, 4096)];
        }

        private static void ReturnCellOfScratch(int[] buf)
        {
            if (buf == null) return;
            lock (ScratchPoolLock)
            {
                if (CellOfScratchPool.Count < 4) CellOfScratchPool.Push(buf);
            }
        }

        private static Tile BuildCpuData(Tile tile, TreeInstance[] instances, PrototypeBuildInfo[] protoInfos, Vector3 size, int salt)
        {
            int count = instances.Length;
            int cellsX = tile.CellsX, cellsZ = tile.CellsZ;
            int cells = cellsX * cellsZ;

            var posX = new float[count];
            var posY = new float[count];
            var posZ = new float[count];
            var rotations = new float[count];
            var widths = new float[count];
            var heights = new float[count];
            var cosW = new float[count];
            var sinW = new float[count];
            var variations = new float[count];
            var kinds = new byte[count];
            var levels = new byte[count];
            var fromLevels = new byte[count];
            var fadeStarts = new float[count];
            var seenFrames = new int[count];

            var counts = new int[cells + 1];
            int[] cellOf = RentCellOfScratch(count);
            GpuTree[] gpu = RentGpuScratch(count);
            var cMinX = new float[cells];
            var cMinY = new float[cells];
            var cMinZ = new float[cells];
            var cMaxX = new float[cells];
            var cMaxY = new float[cells];
            var cMaxZ = new float[cells];
            var cReach = new float[cells];
            var cMaxScale = new float[cells];

            for (int i = 0; i < count; i++) levels[i] = UnknownLevel;
            for (int c = 0; c < cells; c++)
            {
                cMinX[c] = cMinY[c] = cMinZ[c] = float.PositiveInfinity;
                cMaxX[c] = cMaxY[c] = cMaxZ[c] = float.NegativeInfinity;
            }

            float bMinX = float.PositiveInfinity, bMinY = float.PositiveInfinity, bMinZ = float.PositiveInfinity;
            float bMaxX = float.NegativeInfinity, bMaxY = float.NegativeInfinity, bMaxZ = float.NegativeInfinity;
            float maxReach = 0f, maxScale = 0f;
            float sx = size.x, sy = size.y, sz = size.z;
            int protoLen = protoInfos.Length;
            int kept = 0;

            for (int i = 0; i < count; i++)
            {
                TreeInstance t = instances[i];
                int kind = t.prototypeIndex;
                if (kind < 0 || kind >= protoLen || !protoInfos[kind].Valid)
                {
                    cellOf[i] = -1;
                    continue;
                }
                float px = t.position.x * sx;
                float py = t.position.y * sy;
                float pz = t.position.z * sz;
                float rot = t.rotation;
                float w = t.widthScale;
                float h = t.heightScale;
                float variation = TreeLod.Variation(i, salt);

                posX[i] = px;
                posY[i] = py;
                posZ[i] = pz;
                rotations[i] = rot;
                widths[i] = w;
                heights[i] = h;
                cosW[i] = (float)Math.Cos(rot) * w;
                sinW[i] = (float)Math.Sin(rot) * w;
                variations[i] = variation;
                kinds[i] = (byte)kind;

                int c = TreeLod.Cell(pz, sz, cellsZ) * cellsX + TreeLod.Cell(px, sx, cellsX);
                cellOf[i] = c;
                counts[c + 1]++;

                float pSize = protoInfos[kind].Size;
                float top = py + pSize * h;
                float rHalf = pSize * 0.5f * w;
                float loX = px - rHalf, loY = py - 1f, loZ = pz - rHalf;
                float hiX = px + rHalf, hiY = top, hiZ = pz + rHalf;

                if (loX < cMinX[c]) cMinX[c] = loX;
                if (loY < cMinY[c]) cMinY[c] = loY;
                if (loZ < cMinZ[c]) cMinZ[c] = loZ;
                if (hiX > cMaxX[c]) cMaxX[c] = hiX;
                if (hiY > cMaxY[c]) cMaxY[c] = hiY;
                if (hiZ > cMaxZ[c]) cMaxZ[c] = hiZ;

                float instReach = pSize / protoInfos[kind].Lod1ScreenHeight * h;
                if (instReach > cReach[c]) cReach[c] = instReach;
                if (h > cMaxScale[c]) cMaxScale[c] = h;
                if (instReach > maxReach) maxReach = instReach;
                if (h > maxScale) maxScale = h;

                if (loX < bMinX) bMinX = loX;
                if (loY < bMinY) bMinY = loY;
                if (loZ < bMinZ) bMinZ = loZ;
                if (hiX > bMaxX) bMaxX = hiX;
                if (hiY > bMaxY) bMaxY = hiY;
                if (hiZ > bMaxZ) bMaxZ = hiZ;

                gpu[kept++] = new GpuTree
                {
                    Position = new Vector3(px, py, pz),
                    Rotation = rot,
                    Width = w,
                    Height = h,
                    Prototype = kind,
                    Variation = variation,
                };
            }

            for (int c = 0; c < cells; c++) counts[c + 1] += counts[c];
            var cellStart = new int[cells + 1];
            Array.Copy(counts, cellStart, cells + 1);
            var cellItems = new int[counts[cells]];
            for (int i = 0; i < count; i++)
            {
                int c = cellOf[i];
                if (c >= 0) cellItems[counts[c]++] = i;
            }
            ReturnCellOfScratch(cellOf);

            tile.PosX = posX; tile.PosY = posY; tile.PosZ = posZ;
            tile.Rotations = rotations;
            tile.Widths = widths; tile.Heights = heights;
            tile.CosW = cosW; tile.SinW = sinW;
            tile.Variations = variations;
            tile.Kinds = kinds;
            tile.Levels = levels;
            tile.FromLevels = fromLevels;
            tile.FadeStarts = fadeStarts;
            tile.Seen = seenFrames;
            tile.CellStart = cellStart;
            tile.CellItems = cellItems;
            tile.CellMinX = cMinX; tile.CellMinY = cMinY; tile.CellMinZ = cMinZ;
            tile.CellMaxX = cMaxX; tile.CellMaxY = cMaxY; tile.CellMaxZ = cMaxZ;
            tile.CellReach = cReach;
            tile.CellMaxScale = cMaxScale;
            tile.MaxReach = maxReach;
            tile.MaxScale = maxScale;
            tile.Kept = kept;

            if (kept > 0)
            {
                tile.MinX = bMinX; tile.MinY = bMinY; tile.MinZ = bMinZ;
                tile.MaxX = bMaxX; tile.MaxY = bMaxY; tile.MaxZ = bMaxZ;
                tile.LocalBounds = new Bounds(
                    new Vector3((bMinX + bMaxX) * 0.5f, (bMinY + bMaxY) * 0.5f, (bMinZ + bMaxZ) * 0.5f),
                    new Vector3(bMaxX - bMinX, bMaxY - bMinY, bMaxZ - bMinZ));
            }
            else
            {
                tile.MinX = 0f; tile.MinY = 0f; tile.MinZ = 0f;
                tile.MaxX = sx; tile.MaxY = sy; tile.MaxZ = sz;
                tile.LocalBounds = new Bounds(size * 0.5f, size);
            }
            if (kept > 0)
            {
                tile.PendingGpu = gpu;
            }
            else
            {
                ReturnGpuScratch(gpu);
                tile.PendingGpu = null;
            }
            return tile;
        }

        private ComputeBuffer RentInstanceBuffer(int count)
        {
            int cap = Mathf.NextPowerOfTwo(Math.Max(count, 256));
            if (instanceBufferPool.TryGetValue(cap, out Stack<ComputeBuffer> stack) && stack.Count > 0)
            {
                pooledInstanceCount--;
                return stack.Pop();
            }
            return new ComputeBuffer(cap, Marshal.SizeOf(typeof(GpuTree)));
        }

        private void ReturnInstanceBuffer(ComputeBuffer buf)
        {
            if (buf == null) return;
            if (pooledInstanceCount < MaxPooledInstanceBuffers)
            {
                if (!instanceBufferPool.TryGetValue(buf.count, out Stack<ComputeBuffer> stack))
                    instanceBufferPool[buf.count] = stack = new Stack<ComputeBuffer>();
                if (stack.Count < 8)
                {
                    stack.Push(buf);
                    pooledInstanceCount++;
                    return;
                }
            }
            buf.Release();
        }

        private ComputeBuffer RentArgBuffer()
        {
            if (argumentBufferPool.Count > 0) return argumentBufferPool.Pop();
            return new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
        }

        private void ReturnArgBuffer(ComputeBuffer buf)
        {
            if (buf == null) return;
            if (argumentBufferPool.Count < MaxPooledArgBuffers)
            {
                argumentBufferPool.Push(buf);
                return;
            }
            buf.Release();
        }

        private void UploadTile(Tile tile)
        {
            GpuTree[] gpu = tile.PendingGpu;
            tile.PendingGpu = null;
            if (tile.Kept > 0 && gpu != null && tile.ImpostorMaterial != null)
            {
                tile.Instances = RentInstanceBuffer(tile.Kept);
                tile.Instances.SetData(gpu, 0, 0, tile.Kept);
                tile.Arguments = RentArgBuffer();
                EnsureQuad();
                singleArgScratch[0] = quad.GetIndexCount(0);
                singleArgScratch[1] = (uint)tile.Kept;
                singleArgScratch[2] = 0;
                singleArgScratch[3] = 0;
                singleArgScratch[4] = 0;
                tile.Arguments.SetData(singleArgScratch);
            }
            ReturnGpuScratch(gpu);
        }

        private PendingBuild StartAsyncBuild(Terrain terrain)
        {
            Tile shell = PrepareTileShell(terrain, out TreeInstance[] instances, out PrototypeBuildInfo[] protoInfos, out Vector3 size, out int salt);
            return new PendingBuild
            {
                Terrain = terrain,
                Data = shell.Data,
                Task = Task.Run(() => BuildCpuData(shell, instances, protoInfos, size, salt)),
            };
        }

        private Tile Build(Terrain terrain)
        {
            Tile shell = PrepareTileShell(terrain, out TreeInstance[] instances, out PrototypeBuildInfo[] protoInfos, out Vector3 size, out int salt);
            BuildCpuData(shell, instances, protoInfos, size, salt);
            UploadTile(shell);
            return shell;
        }

        private void EnsureQuad()
        {
            if (quad != null) return;
            quad = new Mesh { name = "Mapify tree impostor quad", hideFlags = HideFlags.DontSave };
            quad.vertices = new[] { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(0.5f, 1, 0), new Vector3(-0.5f, 1, 0) };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        }

        private void Release(Tile tile)
        {
            ReturnInstanceBuffer(tile.Instances);
            ReturnArgBuffer(tile.Arguments);
            tile.Instances = tile.Arguments = null;
            tile.PendingGpu = null;
        }

        public void Dispose()
        {
            foreach (Tile tile in tiles.Values) Release(tile);
            tiles.Clear();
            foreach (Tile tile in cache.Values) Release(tile);
            cache.Clear();
            foreach (Stack<ComputeBuffer> stack in instanceBufferPool.Values)
                while (stack.Count > 0) stack.Pop().Release();
            instanceBufferPool.Clear();
            pooledInstanceCount = 0;
            while (argumentBufferPool.Count > 0) argumentBufferPool.Pop().Release();
            pending.Clear();
            rejected.Clear();
            usesRendererCache.Clear();
            switchedOff.Clear();
            prototypes.Clear();
            activeBatches.Clear();
            visibleTiles.Clear();
            if (quad != null) Object.DestroyImmediate(quad);
            quad = null;
            trackedBuffer?.Release();
            trackedArguments?.Release();
            trackedBuffer = trackedArguments = null;
        }
    }
}
