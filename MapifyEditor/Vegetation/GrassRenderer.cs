using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Mapify.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Mapify.Editor
{
    /// <summary>
    /// Draws terrain grass and wildflowers: the detail layers of terrains whose detail
    /// prototypes carry a <see cref="GrassPrototype"/>, with GPU instancing instead of
    /// Unity's detail renderer (which builds patch meshes on the CPU and does not follow
    /// a floating origin). The density data stays in TerrainData, so it streams with
    /// the terrain tiles.
    /// <para>
    /// Only cells (<see cref="CellSize"/> m squares) within a prototype's draw distance
    /// of the camera hold instances: a cell is built when it comes into range (nearest
    /// first, within <see cref="BuildBudgetMilliseconds"/> per frame) from its detail values
    /// and heightmap with <see cref="GrassPlacement"/>, into a pooled compute buffer sorted
    /// by prototype, and returned to the pool when the camera leaves its XZ range. Each
    /// prototype in a visible cell is one DrawMeshInstancedIndirect call with the Mapify/Grass
    /// shader, which places each instance relative to the terrain's current position (origin
    /// shifts cost nothing) and thins and fades plants toward the draw distance. Plants cast
    /// no shadows, as in Derail Valley's own grass. Call <see cref="SetTerrains"/> and then
    /// <see cref="Render"/> for each camera every frame; the draws go to that camera only.
    /// </para>
    /// </summary>
    public sealed class GrassRenderer : IDisposable
    {
        public const string ShaderName = "Mapify/Grass";
        public const int MaxPrototypes = 32;
        private const int ArgumentsPerDraw = 5;
        private const int SubGrid = 3;
        private const int SubCount = SubGrid * SubGrid;
        private const int KeyBuckets = 16;
        private const int SubSplit2Threshold = 450;
        private const int SubSplit3Threshold = 3500;
        private const int OctantSortMinCount = 64;
        private const int MaxPooledPerBucket = 16;
        private const int MaxPooledTotal = 96;
        private const int MaxPooledBlocks = 4096;
        private const long MaxOctantGpuBytes = 24L * 1024 * 1024;
        private const long MaxPooledGpuBytes = 16L * 1024 * 1024;
        private const long MaxPooledWorkerOctantBytes = 16L * 1024 * 1024;
        private static readonly int GpuGrassStride = Marshal.SizeOf(typeof(GpuGrass));

        /// <summary>Whether this device can run the renderer (compute buffers and instancing).</summary>
        public static bool Supported => SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing;

        /// <summary>Side of a cell, the unit of building, culling and drawing, in meters.</summary>
        public float CellSize = 64f;

        /// <summary>Multiplies every prototype's draw distance (the game's vegetation quality); 0 draws nothing.</summary>
        public float DistanceScale = 1f;

        /// <summary>Share of the plants drawn (the game's grass density), 0 to 1.</summary>
        public float Density = 1f;

        /// <summary>Most cells built per <see cref="Render"/> call; the rest wait for later frames.</summary>
        public int MaxBuildsPerFrame = 2;

        /// <summary>
        /// When true, run grass placement math on a background thread pool worker and upload
        /// at most one completed cell per frame to eliminate main-thread cell-build spikes.
        /// Leave false for synchronous editor previews.
        /// </summary>
        public bool AsyncBuild;

        /// <summary>
        /// Time for building cells per <see cref="Render"/> call, in milliseconds: after the first
        /// cell, building stops once this is spent.
        /// </summary>
        public double BuildBudgetMilliseconds = 1.5;

        /// <summary>Meters over which pixel coverage fades. Retain the field name for older callers.</summary>
        public float Shrink = 3f;

        /// <summary>Global wind for Mapify/Grass: strength 0-1, speed, world direction x and z.</summary>
        public Vector4 Wind = new Vector4(0.3f, 1.2f, 0.8f, 0.6f);

        public struct Statistics
        {
            public int Tiles, CellsLoaded, CellsDrawn, DrawCalls, CellsBuilt, CellsWaiting;
            public long InstancesLoaded, InstancesDrawn;
            public long LiveGpuBytes, PooledGpuBytes, LiveOctantBytes, PeakGpuBytes, PeakOctantBytes;
            public double BuildMilliseconds, CpuMilliseconds;
        }

        public Statistics LastFrame;

        [StructLayout(LayoutKind.Sequential)]
        private struct GpuGrass
        {
            public Vector3 Position;   // terrain-local
            public float Rotation;     // radians about Y
            public float Height;       // height scale
            public float Width;        // width scale
            public float Variation;    // -1 .. 1 or GrassPlacement.PackSlope for conforming meshes
            public float Key;          // 0 .. 1: distance falloff and density threshold
        }

        private sealed class Prototype
        {
            public bool Valid, Conform, PreTerrain;
            public Mesh Mesh;
            public Material Material;
            public bool OwnsMaterial;          // a runtime copy carrying GrassPrototype.texture
            public float MaxDensity, Distance, FalloffStart, MinHeight, MaxHeight, MinWidth, MaxWidth, DensityHeight, Sink, Radius, Top;
            public float TopScaled, HorizReach, VertMinPad, VertMaxPad;
            public uint IndexCount, IndexStart, BaseVertex;
        }

        private struct DrawGroup
        {
            public int Layer, Start, Count, PrefixOffset, ArgsOffset, OctantStart;
            // Exact root AABB (terrain-local) for guaranteed conservative min-distance key culling.
            public float RootMinX, RootMinY, RootMinZ, RootMaxX, RootMaxY, RootMaxZ;
            // Expanded AABB (terrain-local) including plant height and sway reach, for frustum culling and draw bounds.
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public Vector3 BoundsCenter, BoundsSize;
        }

        private sealed class Cell
        {
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public float CellX0, CellZ0, CellX1, CellZ1; // horizontal footprint for consistent XZ eviction
            public ComputeBuffer Instances;
            public ComputeBuffer OctantInstances;
            public ComputeBuffer Arguments;
            public DrawGroup[] Groups;
            public int[] KeyPrefixes;
            public MaterialPropertyBlock[] Blocks;
            public MaterialPropertyBlock[] OctantBlocks;
            public Bounds[] CachedBounds;
            public Vector3 CachedOrigin;
            public float CachedDistScale, CachedDensity, CachedShrink;
            public bool BlocksReady;
            public GpuGrass[] PendingOctantData;
            public int OctantStride;
            public byte OctantReadyMask;
            public int Total, Stamp, DrawStamp;
            public bool IncludesNear;
        }

        private struct PrototypeSnapshot
        {
            public bool Valid, Conform;
            public float MaxDensity, MinHeight, MaxHeight, MinWidth, MaxWidth, DensityHeight, Sink, Radius, Top;
            public float TopScaled, HorizReach, VertMinPad, VertMaxPad;
        }

        private sealed class BuiltCellResult
        {
            public Cell Cell;
            public GpuGrass[] Data;
            public GpuGrass[] OctantData;
            public int OctantStride;
        }

        private static readonly object WorkerPoolLock = new object();
        private static readonly Stack<List<GpuGrass>[]> WorkerBucketsPool = new Stack<List<GpuGrass>[]>();
        private static readonly Stack<GpuGrass[]> WorkerDataPool = new Stack<GpuGrass[]>();
        private static readonly Stack<GpuGrass[]> WorkerOctantPool = new Stack<GpuGrass[]>();
        private static long workerOctantPooledBytes;

        private static List<GpuGrass>[] RentWorkerBuckets(int layers)
        {
            List<GpuGrass>[] arr = null;
            lock (WorkerPoolLock)
            {
                if (WorkerBucketsPool.Count > 0) arr = WorkerBucketsPool.Pop();
            }
            if (arr == null || arr.Length < layers)
            {
                int oldLen = arr != null ? arr.Length : 0;
                Array.Resize(ref arr, layers);
                for (int i = oldLen; i < layers; i++) arr[i] = new List<GpuGrass>(512);
            }
            for (int i = 0; i < layers; i++)
            {
                if (arr[i] == null) arr[i] = new List<GpuGrass>(512);
                else arr[i].Clear();
            }
            return arr;
        }

        private static void ReturnWorkerBuckets(List<GpuGrass>[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) arr[i]?.Clear();
            lock (WorkerPoolLock)
            {
                if (WorkerBucketsPool.Count < 4) WorkerBucketsPool.Push(arr);
            }
        }

        private static GpuGrass[] RentWorkerData(int minLength)
        {
            lock (WorkerPoolLock)
            {
                if (WorkerDataPool.Count > 0)
                {
                    GpuGrass[] buf = WorkerDataPool.Pop();
                    if (buf.Length >= minLength) return buf;
                }
            }
            return new GpuGrass[Mathf.NextPowerOfTwo(Math.Max(minLength, 512))];
        }

        private static void ReturnWorkerData(GpuGrass[] buf)
        {
            if (buf == null) return;
            lock (WorkerPoolLock)
            {
                if (WorkerDataPool.Count < 4) WorkerDataPool.Push(buf);
            }
        }

        private static GpuGrass[] RentWorkerOctantData(int minLength)
        {
            lock (WorkerPoolLock)
            {
                if (WorkerOctantPool.Count > 0)
                {
                    GpuGrass[] buf = WorkerOctantPool.Pop();
                    workerOctantPooledBytes -= (long)buf.Length * GpuGrassStride;
                    if (buf.Length >= minLength) return buf;
                }
            }
            return new GpuGrass[Mathf.NextPowerOfTwo(Math.Max(minLength, 4096))];
        }

        private static void ReturnWorkerOctantData(GpuGrass[] buf)
        {
            if (buf == null) return;
            long bytes = (long)buf.Length * GpuGrassStride;
            lock (WorkerPoolLock)
            {
                if (WorkerOctantPool.Count < 4 && workerOctantPooledBytes + bytes <= MaxPooledWorkerOctantBytes)
                {
                    WorkerOctantPool.Push(buf);
                    workerOctantPooledBytes += bytes;
                }
            }
        }

        private sealed class PendingCellBuild
        {
            public Tile Tile;
            public TerrainData Data;
            public int Cx, Cz, Key;
            public bool IncludesNear;
            public Task<BuiltCellResult> Task;
        }

        private sealed class Tile
        {
            public Terrain Terrain;
            public Transform Transform;
            public TerrainData Data;
            public Prototype[] Prototypes;   // by detail layer
            public float MaxDistance;        // largest prototype distance at scale 1
            public int Resolution, DetailPerCell, CellsX, CellsZ, Salt;
            public float DetailMeters, CellMeters, Top;  // tallest prototype at its largest scale
            public Vector3 Size;
            public float MinY, MaxY;         // terrain-local height range
            public readonly Dictionary<int, Cell> Cells = new Dictionary<int, Cell>();
        }

        private struct Candidate
        {
            public Tile Tile;
            public int Cx, Cz;
            public float DistanceSq;
            public bool NeedNear;
        }

        private struct DrawableGroup
        {
            public Tile Tile;
            public Cell Cell;
            public Prototype Proto;
            public int GroupIndex, Count, ArgsOffset, Bucket, OctantStart;
            public float Range, Distance, CenterDistSq, OccludeHeight;
            public int Layer, ProtoLayer;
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

            public bool IntersectsAABB(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
            {
                if (Nx0 * (Nx0 >= 0f ? maxX : minX) + Ny0 * (Ny0 >= 0f ? maxY : minY) + Nz0 * (Nz0 >= 0f ? maxZ : minZ) + D0 < 0f) return false;
                if (Nx1 * (Nx1 >= 0f ? maxX : minX) + Ny1 * (Ny1 >= 0f ? maxY : minY) + Nz1 * (Nz1 >= 0f ? maxZ : minZ) + D1 < 0f) return false;
                if (Nx2 * (Nx2 >= 0f ? maxX : minX) + Ny2 * (Ny2 >= 0f ? maxY : minY) + Nz2 * (Nz2 >= 0f ? maxZ : minZ) + D2 < 0f) return false;
                if (Nx3 * (Nx3 >= 0f ? maxX : minX) + Ny3 * (Ny3 >= 0f ? maxY : minY) + Nz3 * (Nz3 >= 0f ? maxZ : minZ) + D3 < 0f) return false;
                if (Nx4 * (Nx4 >= 0f ? maxX : minX) + Ny4 * (Ny4 >= 0f ? maxY : minY) + Nz4 * (Nz4 >= 0f ? maxZ : minZ) + D4 < 0f) return false;
                if (Nx5 * (Nx5 >= 0f ? maxX : minX) + Ny5 * (Ny5 >= 0f ? maxY : minY) + Nz5 * (Nz5 >= 0f ? maxZ : minZ) + D5 < 0f) return false;
                return true;
            }
        }

        private readonly Dictionary<GameObject, Prototype> prototypes = new Dictionary<GameObject, Prototype>();
        private readonly Dictionary<Terrain, Tile> tiles = new Dictionary<Terrain, Tile>();
        private readonly List<Tile> tileList = new List<Tile>();
        private readonly Dictionary<Terrain, TerrainData> rejected = new Dictionary<Terrain, TerrainData>();
        private readonly Dictionary<Terrain, float> switchedOff = new Dictionary<Terrain, float>();
        private readonly Dictionary<int, Stack<ComputeBuffer>> instanceBufferPool = new Dictionary<int, Stack<ComputeBuffer>>();
        private readonly Dictionary<int, Stack<ComputeBuffer>> argsBufferPool = new Dictionary<int, Stack<ComputeBuffer>>();
        private readonly Stack<MaterialPropertyBlock> blockPool = new Stack<MaterialPropertyBlock>();
        private int pooledInstanceCount;
        private int pooledArgsCount;
        private long liveInstanceBytes, liveOctantBytes, liveArgsBytes;
        private long pooledInstanceBytes, pooledArgsBytes;
        private long peakGpuBytes, peakOctantBytes;
        private uint[] argsUploadScratch = new uint[0];
        private int loadedCells;
        private long loadedInstances;
        private readonly HashSet<Terrain> seen = new HashSet<Terrain>();
        private readonly List<Terrain> stale = new List<Terrain>();
        private readonly List<Terrain> terrainScratch = new List<Terrain>();
        private readonly List<int> release = new List<int>();
        private readonly List<Candidate> candidates = new List<Candidate>();
        private readonly List<DrawableGroup> drawQueue = new List<DrawableGroup>();
        private readonly List<PendingCellBuild> pendingCells = new List<PendingCellBuild>();
        private readonly HashSet<long> pendingKeys = new HashSet<long>();
        private static long PendingCellId(Tile tile, int key) => ((long)tile.Salt << 32) ^ (uint)key;
        private readonly Plane[] planes = new Plane[6];
        private FastFrustum frustum;
        private readonly Stopwatch watch = new Stopwatch();
        private readonly Stopwatch buildWatch = new Stopwatch();
        private List<GpuGrass>[] buckets = new List<GpuGrass>[0];
        private GpuGrass[] uploadScratch = new GpuGrass[0];
        private int stamp;
        private static readonly int InstancesId = Shader.PropertyToID("_Instances");
        private static readonly int OriginId = Shader.PropertyToID("_TileOrigin");
        private static readonly int OffsetId = Shader.PropertyToID("_InstanceOffset");
        private static readonly int RangeId = Shader.PropertyToID("_GrassRange");
        private static readonly int WindId = Shader.PropertyToID("_MapifyGrassWind");

        /// <summary>
        /// Set <see cref="DistanceScale"/> and <see cref="Density"/> from Derail Valley's
        /// vegetation quality index (0 OFF ... 7 ULTRA_HIGH), as the game scales its own grass.
        /// </summary>
        public void ApplyQuality(int vegetationQuality)
        {
            DistanceScale = GrassPlacement.DistanceScale(vegetationQuality);
            Density = GrassPlacement.DensityScale(vegetationQuality);
        }

        /// <summary>Whether a TerrainData's details are drawn by this renderer.</summary>
        public static bool UsesRenderer(TerrainData data) => UsesRenderer(data, out _);

        private static bool UsesRenderer(TerrainData data, out DetailPrototype[] details)
        {
            details = null;
            if (data == null || data.detailResolution <= 0) return false;
            details = data.detailPrototypes;
            for (int i = 0; i < details.Length; i++)
                if (details[i].usePrototypeMesh && details[i].prototype != null && details[i].prototype.GetComponent<GrassPrototype>() != null)
                    return true;
            return false;
        }

        /// <summary>
        /// Track the terrains to draw: registers terrains (or terrains given new
        /// TerrainData) whose details this renderer draws, turning Unity's detail
        /// rendering off on them, and frees tiles that are no longer listed. Cells are
        /// built later, in <see cref="Render"/>. Returns the number of tiles registered.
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
            int added = 0;
            for (int idx = 0; idx < terrains.Count; idx++)
            {
                Terrain terrain = terrains[idx];
                if (terrain == null || terrain.terrainData == null) continue;
                seen.Add(terrain);
                TerrainData data = terrain.terrainData;
                if (tiles.TryGetValue(terrain, out Tile tile) && tile.Data == data) continue;
                if (rejected.TryGetValue(terrain, out TerrainData known) && known == data) continue;
                if (!UsesRenderer(data, out DetailPrototype[] details))
                {
                    // A pooled terrain that now shows a tile without Mapify grass.
                    rejected[terrain] = data;
                    if (switchedOff.TryGetValue(terrain, out float distance))
                    {
                        terrain.detailObjectDistance = distance;
                        switchedOff.Remove(terrain);
                    }
                    continue;
                }
                rejected.Remove(terrain);
                if (!switchedOff.ContainsKey(terrain)) switchedOff[terrain] = terrain.detailObjectDistance;
                terrain.detailObjectDistance = 0f;
                if (tile != null)
                {
                    Release(tile);
                    tileList.Remove(tile);
                }
                Tile registered = Register(terrain, details);
                tiles[terrain] = registered;
                tileList.Add(registered);
                added++;
            }
            stale.Clear();
            foreach (KeyValuePair<Terrain, Tile> pair in tiles)
                if (pair.Key == null || !seen.Contains(pair.Key) || pair.Key.terrainData != pair.Value.Data)
                    stale.Add(pair.Key);
            foreach (Terrain terrain in stale)
            {
                Tile old = tiles[terrain];
                Release(old);
                tiles.Remove(terrain);
                tileList.Remove(old);
            }
            stale.Clear();
            foreach (Terrain terrain in rejected.Keys)
                if (terrain == null || !seen.Contains(terrain))
                    stale.Add(terrain);
            foreach (Terrain terrain in stale) rejected.Remove(terrain);
            return added;
        }

        /// <summary>Build cells coming into range and issue this frame's grass draws for <paramref name="camera"/>.</summary>
        public void Render(Camera camera)
        {
            watch.Restart();
            var stats = new Statistics { Tiles = tiles.Count };
            if (camera == null || tiles.Count == 0 || !(DistanceScale > 0) || !(Density > 0))
            {
                if (!(DistanceScale > 0) || !(Density > 0))
                {
                    foreach (Tile t in tiles.Values) Release(t);
                    DrainPools();
                }
                stats.LiveGpuBytes = liveInstanceBytes + liveOctantBytes + liveArgsBytes;
                stats.PooledGpuBytes = pooledInstanceBytes + pooledArgsBytes;
                stats.LiveOctantBytes = liveOctantBytes;
                stats.PeakGpuBytes = peakGpuBytes;
                stats.PeakOctantBytes = peakOctantBytes;
                stats.CpuMilliseconds = watch.Elapsed.TotalMilliseconds;
                LastFrame = stats;
                return;
            }
            Shader.SetGlobalVector(WindId, Wind);
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            frustum.Load(planes);
            Vector3 eye = camera.transform.position;
            int frame = ++stamp;
            candidates.Clear();
            drawQueue.Clear();

            for (int tIdx = 0; tIdx < tileList.Count; tIdx++)
            {
                Tile tile = tileList[tIdx];
                float range = tile.MaxDistance * DistanceScale;
                float cellMeters = tile.CellMeters;
                float releaseRange = range + 2f * cellMeters;
                float releaseRangeSq = releaseRange * releaseRange;
                Vector3 origin = tile.Transform.position;
                float lx = eye.x - origin.x, ly = eye.y - origin.y, lz = eye.z - origin.z;
                float rangeSq = range * range;
                float nearThresh = 70f * DistanceScale;
                float nearThreshSq = nearThresh * nearThresh;
                bool inTileRange = range > 0 && TreeLod.DistanceToBoxXZSq(lx, lz, 0f, 0f, tile.Size.x, tile.Size.z) <= rangeSq;
                bool active = (inTileRange || tile.Cells.Count > 0) && tile.Terrain.isActiveAndEnabled;

                if (active && inTileRange)
                {
                    int cx0 = Mathf.Max(0, Mathf.FloorToInt((lx - range) / cellMeters));
                    int cx1 = Mathf.Min(tile.CellsX - 1, Mathf.FloorToInt((lx + range) / cellMeters));
                    int cz0 = Mathf.Max(0, Mathf.FloorToInt((lz - range) / cellMeters));
                    int cz1 = Mathf.Min(tile.CellsZ - 1, Mathf.FloorToInt((lz + range) / cellMeters));
                    int layer = tile.Terrain.gameObject.layer;
                    for (int cz = cz0; cz <= cz1; cz++)
                    {
                        float z0 = cz * cellMeters, z1 = Mathf.Min(z0 + cellMeters, tile.Size.z);
                        int rowOffset = cz * tile.CellsX;
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            float x0 = cx * cellMeters, x1 = Mathf.Min(x0 + cellMeters, tile.Size.x);
                            float xzSq = TreeLod.DistanceToBoxXZSq(lx, lz, x0, z0, x1, z1);
                            if (xzSq > rangeSq) continue;
                            int key = rowOffset + cx;
                            bool needNear = !AsyncBuild || xzSq <= nearThreshSq;
                            if (tile.Cells.TryGetValue(key, out Cell cell))
                            {
                                // Keep the cell alive while within XZ range so hillside elevation
                                // never causes build/evict thrashing; Draw checks tight 3D bounds.
                                cell.Stamp = frame;
                                QueueDraw(tile, cell, origin, lx, ly, lz, rangeSq, layer);
                                if (needNear && !cell.IncludesNear && !pendingKeys.Contains(PendingCellId(tile, key)))
                                    candidates.Add(new Candidate { Tile = tile, Cx = cx, Cz = cz, DistanceSq = xzSq, NeedNear = true });
                            }
                            else if (!pendingKeys.Contains(PendingCellId(tile, key)))
                            {
                                candidates.Add(new Candidate { Tile = tile, Cx = cx, Cz = cz, DistanceSq = xzSq, NeedNear = needNear });
                            }
                        }
                    }
                }
                // Free cells the camera has left in XZ (with a cell-width margin, matching the candidate test),
                // and drop octant buffers on cells well past the near ring so integrated GPUs stay within budget.
                if (tile.Cells.Count > 0)
                {
                    float octantRelease = nearThresh + cellMeters;
                    float octantReleaseSq = octantRelease * octantRelease;
                    release.Clear();
                    foreach (KeyValuePair<int, Cell> pair in tile.Cells)
                    {
                        Cell cell = pair.Value;
                        if (cell.Stamp == frame) continue;
                        float cellDistSq = TreeLod.DistanceToBoxXZSq(lx, lz, cell.CellX0, cell.CellZ0, cell.CellX1, cell.CellZ1);
                        if (!active || cellDistSq > releaseRangeSq)
                            release.Add(pair.Key);
                        else if ((cell.OctantInstances != null || cell.PendingOctantData != null) && cellDistSq > octantReleaseSq)
                            ReleaseOctants(cell);
                    }
                    for (int i = 0; i < release.Count; i++)
                    {
                        int key = release[i];
                        Release(tile.Cells[key]);
                        tile.Cells.Remove(key);
                    }
                }
            }

            // Build the nearest missing cells, and queue them for drawing this frame.
            if (candidates.Count > 1)
                SortCandidates(candidates);
            buildWatch.Reset();
            if (AsyncBuild)
            {
                // Finish at most 1 completed background cell upload per frame.
                bool didMainWork = false;
                for (int pIdx = 0; pIdx < pendingCells.Count; pIdx++)
                {
                    PendingCellBuild job = pendingCells[pIdx];
                    if (!job.Task.IsCompleted) continue;
                    pendingCells.RemoveAt(pIdx);
                    pendingKeys.Remove(PendingCellId(job.Tile, job.Key));
                    if (job.Task.IsFaulted)
                    {
                        Debug.LogException(job.Task.Exception);
                        break;
                    }
                    if (job.Tile.Terrain == null || job.Tile.Terrain.terrainData != job.Data || !tiles.ContainsKey(job.Tile.Terrain))
                    {
                        BuiltCellResult discarded = job.Task.Result;
                        ReturnWorkerData(discarded.Data);
                        ReturnWorkerOctantData(discarded.OctantData);
                        break;
                    }
                    buildWatch.Start();
                    BuiltCellResult built = job.Task.Result;
                    Cell cell = built.Cell;
                    if (cell.Total > 0 && built.Data != null)
                    {
                        cell.Instances = RentInstancesBuffer(cell.Total);
                        cell.Instances.SetData(built.Data, 0, 0, cell.Total);
                        UploadCellArguments(job.Tile, cell);
                        cell.PendingOctantData = built.OctantData;
                        cell.OctantStride = built.OctantStride;
                        cell.OctantReadyMask = 0;
                    }
                    else
                    {
                        ReturnWorkerOctantData(built.OctantData);
                    }
                    ReturnWorkerData(built.Data);
                    buildWatch.Stop();
                    cell.Stamp = frame;
                    if (job.Tile.Cells.TryGetValue(job.Key, out Cell oldCell))
                    {
                        for (int dq = drawQueue.Count - 1; dq >= 0; dq--)
                            if (ReferenceEquals(drawQueue[dq].Cell, oldCell))
                                drawQueue.RemoveAt(dq);
                        Release(oldCell);
                    }
                    job.Tile.Cells[job.Key] = cell;
                    loadedCells++;
                    loadedInstances += cell.Total;
                    stats.CellsBuilt++;
                    didMainWork = true;
                    Vector3 origin = job.Tile.Terrain.GetPosition();
                    float range = job.Tile.MaxDistance * DistanceScale;
                    QueueDraw(job.Tile, cell, origin, eye.x - origin.x, eye.y - origin.y, eye.z - origin.z, range * range, job.Tile.Terrain.gameObject.layer);
                    break;
                }
                // Start at most 1 new background cell build if we did not upload one this frame.
                int maxPending = Math.Max(MaxBuildsPerFrame, 2);
                if (!didMainWork && pendingCells.Count < maxPending && candidates.Count > 0)
                {
                    Candidate c = candidates[0];
                    buildWatch.Start();
                    PendingCellBuild job = StartAsyncCellBuild(c.Tile, c.Cx, c.Cz, c.NeedNear);
                    buildWatch.Stop();
                    pendingCells.Add(job);
                    pendingKeys.Add(PendingCellId(c.Tile, job.Key));
                    didMainWork = true;
                }
                if (!didMainWork && drawQueue.Count > 0)
                {
                    Vector3 fwd = camera.transform.forward;
                    UploadPendingOctant(GrassPlacement.HorizontalOctant(fwd.x, fwd.z));
                }
                stats.CellsWaiting = candidates.Count + pendingCells.Count;
            }
            else
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (stats.CellsBuilt >= MaxBuildsPerFrame || (stats.CellsBuilt > 0 && buildWatch.Elapsed.TotalMilliseconds >= BuildBudgetMilliseconds))
                    {
                        stats.CellsWaiting = candidates.Count - i;
                        break;
                    }
                    Candidate c = candidates[i];
                    buildWatch.Start();
                    Cell cell = Build(c.Tile, c.Cx, c.Cz);
                    buildWatch.Stop();
                    cell.Stamp = frame;
                    c.Tile.Cells[c.Cz * c.Tile.CellsX + c.Cx] = cell;
                    loadedCells++;
                    loadedInstances += cell.Total;
                    stats.CellsBuilt++;
                    Vector3 origin = c.Tile.Terrain.GetPosition();
                    float range = c.Tile.MaxDistance * DistanceScale;
                    QueueDraw(c.Tile, cell, origin, eye.x - origin.x, eye.y - origin.y, eye.z - origin.z, range * range, c.Tile.Terrain.gameObject.layer);
                }
            }

            // Draw sub-cell groups strictly front-to-back so closer blades write depth first in every direction.
            if (drawQueue.Count > 0)
            {
                if (drawQueue.Count > 1) SortDrawQueue(drawQueue);
                SubmitDrawQueue(camera, frame, ref stats);
            }

            stats.CellsLoaded = loadedCells;
            stats.InstancesLoaded = loadedInstances;
            stats.LiveGpuBytes = liveInstanceBytes + liveOctantBytes + liveArgsBytes;
            stats.PooledGpuBytes = pooledInstanceBytes + pooledArgsBytes;
            stats.LiveOctantBytes = liveOctantBytes;
            stats.PeakGpuBytes = peakGpuBytes;
            stats.PeakOctantBytes = peakOctantBytes;
            stats.BuildMilliseconds = buildWatch.Elapsed.TotalMilliseconds;
            stats.CpuMilliseconds = watch.Elapsed.TotalMilliseconds;
            LastFrame = stats;
        }

        private void QueueDraw(Tile tile, Cell cell, Vector3 origin, float lx, float ly, float lz, float rangeSq, int layer)
        {
            if (cell.Total == 0 || cell.Instances == null || cell.Arguments == null || cell.Groups == null || cell.Blocks == null) return;
            float cellDistSq = TreeLod.DistanceToBoxSq(lx, ly, lz, cell.MinX, cell.MinY, cell.MinZ, cell.MaxX, cell.MaxY, cell.MaxZ);
            if (cellDistSq > rangeSq) return;
            if (!frustum.IntersectsAABB(cell.MinX + origin.x, cell.MinY + origin.y, cell.MinZ + origin.z,
                                        cell.MaxX + origin.x, cell.MaxY + origin.y, cell.MaxZ + origin.z))
                return;

            float distScale = DistanceScale;
            float density = Mathf.Clamp01(Density);
            if (!cell.BlocksReady || cell.CachedOrigin.x != origin.x || cell.CachedOrigin.y != origin.y || cell.CachedOrigin.z != origin.z
                || cell.CachedDistScale != distScale || cell.CachedDensity != density || cell.CachedShrink != Shrink)
                UpdateCellBlocks(tile, cell, origin, distScale, density);

            Prototype[] tileProtos = tile.Prototypes;
            DrawGroup[] groups = cell.Groups;
            int[] prefixes = cell.KeyPrefixes;
            for (int g = 0; g < groups.Length; g++)
            {
                DrawGroup dg = groups[g];
                Prototype p = tileProtos[dg.Layer];
                if (p == null || !p.Valid) continue;
                float pRange = p.Distance * distScale;
                float rootDistSq = TreeLod.DistanceToBoxSq(lx, ly, lz, dg.RootMinX, dg.RootMinY, dg.RootMinZ, dg.RootMaxX, dg.RootMaxY, dg.RootMaxZ);
                if (rootDistSq >= pRange * pRange) continue;
                if (!frustum.IntersectsAABB(dg.MinX + origin.x, dg.MinY + origin.y, dg.MinZ + origin.z,
                                            dg.MaxX + origin.x, dg.MaxY + origin.y, dg.MaxZ + origin.z))
                    continue;
                float dMin = Mathf.Sqrt(rootDistSq);
                int maxBucket = GrassPlacement.MaxKeyBucket(dMin, pRange, p.FalloffStart, KeyBuckets);
                if (maxBucket < 0) continue;
                int visibleCount = prefixes[dg.PrefixOffset + maxBucket];
                if (visibleCount <= 0) continue;
                float cx = (dg.RootMinX + dg.RootMaxX) * 0.5f - lx;
                float cz = (dg.RootMinZ + dg.RootMaxZ) * 0.5f - lz;
                drawQueue.Add(new DrawableGroup
                {
                    Tile = tile,
                    Cell = cell,
                    Proto = p,
                    GroupIndex = g,
                    Count = visibleCount,
                    ArgsOffset = dg.ArgsOffset,
                    Bucket = maxBucket,
                    OctantStart = dg.OctantStart,
                    Range = pRange,
                    Distance = dMin,
                    CenterDistSq = cx * cx + cz * cz,
                    OccludeHeight = p.Top,
                    Layer = layer,
                    ProtoLayer = dg.Layer,
                });
            }
        }

        private void UpdateCellBlocks(Tile tile, Cell cell, Vector3 origin, float distScale, float density)
        {
            Prototype[] tileProtos = tile.Prototypes;
            DrawGroup[] groups = cell.Groups;
            MaterialPropertyBlock[] blocks = cell.Blocks;
            Bounds[] bounds = cell.CachedBounds;
            bool originChanged = !cell.BlocksReady || cell.CachedOrigin.x != origin.x || cell.CachedOrigin.y != origin.y || cell.CachedOrigin.z != origin.z;
            bool rangeChanged = !cell.BlocksReady || cell.CachedDistScale != distScale || cell.CachedDensity != density || cell.CachedShrink != Shrink;
            float shrink = Shrink;
            float conformShrink = Mathf.Max(shrink, 8f);
            MaterialPropertyBlock[] octBlocks = cell.OctantBlocks;
            int groupCount = groups.Length;
            for (int g = 0; g < groupCount; g++)
            {
                MaterialPropertyBlock b = blocks[g];
                if (b == null) continue;
                DrawGroup dg = groups[g];
                if (originChanged)
                {
                    b.SetVector(OriginId, origin);
                    bounds[g] = new Bounds(dg.BoundsCenter + origin, dg.BoundsSize);
                }
                Vector4 rangeVec = default;
                bool hasRange = false;
                if (rangeChanged)
                {
                    Prototype p = tileProtos[dg.Layer];
                    if (p != null && p.Valid)
                    {
                        rangeVec = new Vector4(p.Distance * distScale, p.FalloffStart, p.Conform ? conformShrink : shrink, density);
                        b.SetVector(RangeId, rangeVec);
                        hasRange = true;
                    }
                }
                if (octBlocks != null && dg.OctantStart >= 0)
                {
                    for (int o = 0; o < GrassPlacement.SortOctants; o++)
                    {
                        MaterialPropertyBlock ob = octBlocks[o * groupCount + g];
                        if (ob == null) continue;
                        if (originChanged) ob.SetVector(OriginId, origin);
                        if (hasRange) ob.SetVector(RangeId, rangeVec);
                    }
                }
            }
            cell.CachedOrigin = origin;
            cell.CachedDistScale = distScale;
            cell.CachedDensity = density;
            cell.CachedShrink = shrink;
            cell.BlocksReady = true;
        }

        private static void SortCandidates(List<Candidate> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                Candidate key = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].DistanceSq > key.DistanceSq)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        private static void SortDrawQueue(List<DrawableGroup> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                DrawableGroup key = list[i];
                int j = i - 1;
                while (j >= 0 && CompareDrawOrder(list[j], key) > 0)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = key;
            }
        }

        private static int CompareDrawOrder(DrawableGroup a, DrawableGroup b)
        {
            if (a.Distance != b.Distance) return a.Distance < b.Distance ? -1 : 1;
            // When the camera sits inside a sub-cell (Distance == 0), draw the closest center first
            // and taller cover (broomsedge, meadow) ahead of short carpet so closer tall blades write depth first.
            if (a.Distance == 0f && a.CenterDistSq != b.CenterDistSq)
            {
                float diff = a.CenterDistSq - b.CenterDistSq;
                if (diff > 4f || diff < -4f) return diff < 0f ? -1 : 1;
            }
            if (a.OccludeHeight != b.OccludeHeight) return a.OccludeHeight > b.OccludeHeight ? -1 : 1;
            return a.ProtoLayer.CompareTo(b.ProtoLayer);
        }

        private void UploadPendingOctant(int preferredOct)
        {
            Cell bestCell = null;
            Tile bestTile = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < drawQueue.Count; i++)
            {
                DrawableGroup dg = drawQueue[i];
                if (dg.Bucket != KeyBuckets - 1 || dg.OctantStart < 0) continue;
                Cell c = dg.Cell;
                if (c.PendingOctantData == null || c.OctantStride <= 0 || c.OctantReadyMask == 0xFF) continue;
                if (dg.Distance < bestDist)
                {
                    bestDist = dg.Distance;
                    bestCell = c;
                    bestTile = dg.Tile;
                }
            }
            if (bestCell == null) return;

            int oct = (bestCell.OctantReadyMask & (1 << preferredOct)) == 0 ? preferredOct : -1;
            if (oct < 0)
            {
                for (int o = 0; o < GrassPlacement.SortOctants; o++)
                {
                    if ((bestCell.OctantReadyMask & (1 << o)) == 0) { oct = o; break; }
                }
            }
            if (oct < 0) return;

            buildWatch.Start();
            int stride = bestCell.OctantStride;
            if (bestCell.OctantInstances == null)
            {
                int neededCap = Mathf.NextPowerOfTwo(Math.Max(stride * GrassPlacement.SortOctants, 64));
                long neededBytes = (long)neededCap * GpuGrassStride;
                if (liveOctantBytes + neededBytes > MaxOctantGpuBytes)
                {
                    // Over octant GPU budget: release pending worker array and fall back to base order.
                    ReturnWorkerOctantData(bestCell.PendingOctantData);
                    bestCell.PendingOctantData = null;
                    bestCell.OctantStride = 0;
                    bestCell.OctantReadyMask = 0;
                    buildWatch.Stop();
                    return;
                }
                bestCell.OctantInstances = RentInstancesBuffer(stride * GrassPlacement.SortOctants, true);
            }
            int octBase = oct * stride;
            bestCell.OctantInstances.SetData(bestCell.PendingOctantData, octBase, octBase, stride);

            DrawGroup[] groups = bestCell.Groups;
            int groupCount = groups.Length;
            if (bestCell.OctantBlocks == null)
                bestCell.OctantBlocks = new MaterialPropertyBlock[GrassPlacement.SortOctants * groupCount];
            Prototype[] tileProtos = bestTile.Prototypes;
            float distScale = bestCell.CachedDistScale;
            float density = bestCell.CachedDensity;
            float shrink = bestCell.CachedShrink;
            float conformShrink = Mathf.Max(shrink, 8f);
            Vector3 origin = bestCell.CachedOrigin;
            int rowBase = oct * groupCount;
            for (int g = 0; g < groupCount; g++)
            {
                DrawGroup dg = groups[g];
                if (dg.OctantStart < 0) continue;
                Prototype p = tileProtos[dg.Layer];
                if (p == null || !p.Valid) continue;
                MaterialPropertyBlock ob = blockPool.Count > 0 ? blockPool.Pop() : new MaterialPropertyBlock();
                ob.SetBuffer(InstancesId, bestCell.OctantInstances);
                ob.SetFloat(OffsetId, octBase + dg.OctantStart);
                ob.SetVector(OriginId, origin);
                ob.SetVector(RangeId, new Vector4(p.Distance * distScale, p.FalloffStart, p.Conform ? conformShrink : shrink, density));
                bestCell.OctantBlocks[rowBase + g] = ob;
            }
            bestCell.OctantReadyMask |= (byte)(1 << oct);
            if (bestCell.OctantReadyMask == 0xFF)
            {
                ReturnWorkerOctantData(bestCell.PendingOctantData);
                bestCell.PendingOctantData = null;
            }
            buildWatch.Stop();
        }

        private void SubmitDrawQueue(Camera camera, int frame, ref Statistics stats)
        {
            int count = drawQueue.Count;
            Vector3 camFwd = camera.transform.forward;
            int camOct = GrassPlacement.HorizontalOctant(camFwd.x, camFwd.z);
            int camOctBit = 1 << camOct;

            for (int i = 0; i < count; i++)
            {
                DrawableGroup dg = drawQueue[i];
                Prototype p = dg.Proto;
                // Unloading a terrain bundle can destroy assets held by a queued group.
                if (p.Mesh == null || p.Material == null) continue;
                Cell cell = dg.Cell;
                if (cell.DrawStamp != frame)
                {
                    cell.DrawStamp = frame;
                    stats.CellsDrawn++;
                }
                int argsByteOffset = (dg.ArgsOffset + dg.Bucket * ArgumentsPerDraw) * sizeof(uint);
                int g = dg.GroupIndex;
                MaterialPropertyBlock mpb = (dg.Bucket == KeyBuckets - 1 && dg.OctantStart >= 0 && (cell.OctantReadyMask & camOctBit) != 0)
                    ? cell.OctantBlocks[camOct * cell.Groups.Length + g]
                    : cell.Blocks[g];
                Graphics.DrawMeshInstancedIndirect(p.Mesh, 0, p.Material, cell.CachedBounds[g], cell.Arguments, argsByteOffset, mpb,
                                                   ShadowCastingMode.Off, true, dg.Layer, camera, LightProbeUsage.Off);
                stats.DrawCalls++;
                stats.InstancesDrawn += dg.Count;
            }
        }

        private Tile Register(Terrain terrain, DetailPrototype[] details)
        {
            TerrainData data = terrain.terrainData;
            var tile = new Tile
            {
                Terrain = terrain, Transform = terrain.transform,
                Data = data, Size = data.size,
                Prototypes = new Prototype[Mathf.Min(details.Length, MaxPrototypes)],
                Resolution = data.detailResolution,
            };
            int terrainQueue = terrain.materialTemplate != null ? terrain.materialTemplate.renderQueue : (int)RenderQueue.Geometry - 100;
            for (int i = 0; i < tile.Prototypes.Length; i++)
            {
                Prototype p = details[i].usePrototypeMesh ? GetPrototype(details[i].prototype, terrainQueue) : null;
                tile.Prototypes[i] = p;
                if (p == null || !p.Valid) continue;
                tile.MaxDistance = Mathf.Max(tile.MaxDistance, p.Distance);
                tile.Top = Mathf.Max(tile.Top, p.Top * p.MaxHeight);
            }
            tile.DetailMeters = tile.Size.x / tile.Resolution;
            tile.DetailPerCell = Mathf.Max(1, Mathf.RoundToInt(CellSize / tile.DetailMeters));
            tile.CellMeters = tile.DetailPerCell * tile.DetailMeters;
            tile.CellsX = Mathf.CeilToInt(tile.Resolution / (float)tile.DetailPerCell);
            tile.CellsZ = tile.CellsX;
            tile.Salt = Salt(data.name);
            Bounds bounds = data.bounds;
            tile.MinY = bounds.min.y - 1f;
            tile.MaxY = bounds.max.y + 1f;
            return tile;
        }

        private Prototype GetPrototype(GameObject prefab, int terrainQueue)
        {
            if (prefab == null) return null;
            int preTerrainQueue = Mathf.Clamp(terrainQueue - 10, (int)RenderQueue.Background + 500, (int)RenderQueue.AlphaTest);
            if (prototypes.TryGetValue(prefab, out Prototype p))
            {
                if (p.Valid && p.PreTerrain && p.OwnsMaterial && preTerrainQueue < p.Material.renderQueue)
                    p.Material.renderQueue = preTerrainQueue;
                return p;
            }
            p = new Prototype();
            GrassPrototype marker = prefab.GetComponent<GrassPrototype>();
            MeshFilter filter = prefab.GetComponent<MeshFilter>();
            MeshRenderer renderer = prefab.GetComponent<MeshRenderer>();
            if (marker != null && filter != null && filter.sharedMesh != null && renderer != null && renderer.sharedMaterial != null
                && marker.maxDensity > 0 && marker.distance > 0 && (marker.texture != null || renderer.sharedMaterial.mainTexture != null))
            {
                p.Valid = true;
                p.Mesh = filter.sharedMesh;
                p.Material = renderer.sharedMaterial;
                bool preTerrain = p.Material.HasProperty("_CardCount") && p.Material.GetFloat("_CardCount") > 0.5f;
                if (marker.texture != null || preTerrain)
                {
                    // Clone the prefab's material so we never mutate shared assets: this carries
                    // GrassPrototype.texture (avoiding Unity's detail-database texture read) and
                    // places opt-in grass just before the terrain queue for early-Z terrain rejection.
                    p.Material = new Material(renderer.sharedMaterial) { name = $"{renderer.sharedMaterial.name} (Mapify grass)", hideFlags = HideFlags.DontSave };
                    if (marker.texture != null) p.Material.mainTexture = marker.texture;
                    p.OwnsMaterial = true;
                }
                if (preTerrain)
                {
                    p.PreTerrain = true;
                    p.Material.renderQueue = preTerrainQueue;
                }
                p.Conform = p.Material.HasProperty("_Conform") && p.Material.GetFloat("_Conform") > 0;
                p.MaxDensity = marker.maxDensity;
                p.Distance = marker.distance;
                p.FalloffStart = Mathf.Clamp01(marker.falloffStart);
                p.MinHeight = Mathf.Max(0.01f, marker.minHeight);
                p.MaxHeight = Mathf.Max(p.MinHeight, marker.maxHeight);
                p.MinWidth = Mathf.Max(0.01f, marker.minWidth);
                p.MaxWidth = Mathf.Max(p.MinWidth, marker.maxWidth);
                p.DensityHeight = Mathf.Clamp01(marker.densityHeight);
                p.Sink = Mathf.Max(0f, marker.sink);
                p.Radius = Mathf.Max(0f, marker.radius);
                Bounds mb = p.Mesh.bounds;
                p.Top = Mathf.Max(0.01f, mb.max.y);
                float meshRadXZ = ComputeMeshRadiusXZ(p.Mesh, mb);
                float maxSeasonH = 1f;
                if (p.Material.HasProperty("_SeasonSpring"))
                    maxSeasonH = Mathf.Max(maxSeasonH, p.Material.GetColor("_SeasonSpring").a);
                if (p.Material.HasProperty("_SeasonAutumn"))
                    maxSeasonH = Mathf.Max(maxSeasonH, p.Material.GetColor("_SeasonAutumn").a);
                float maxSeasonW = Mathf.Max(1f, maxSeasonH);
                bool hasCardAtlas = p.Material.HasProperty("_CardAtlas") && p.Material.GetFloat("_CardAtlas") > 0.5f;
                float windBend = p.Material.HasProperty("_WindBend") ? p.Material.GetFloat("_WindBend") : 1f;
                float windFlutter = p.Material.HasProperty("_WindFlutter") ? p.Material.GetFloat("_WindFlutter") : 1f;
                p.TopScaled = p.Top * maxSeasonH;
                GrassPlacement.BoundsPadding(
                    meshRadXZ, mb.min.y, p.Top,
                    p.MaxHeight, p.MaxWidth,
                    maxSeasonH, maxSeasonW,
                    hasCardAtlas, p.Conform,
                    windBend, windFlutter, 1f,
                    out p.HorizReach, out p.VertMinPad, out p.VertMaxPad);
                p.IndexCount = p.Mesh.GetIndexCount(0);
                p.IndexStart = p.Mesh.GetIndexStart(0);
                p.BaseVertex = p.Mesh.GetBaseVertex(0);
                if (p.Material.shader == null || p.Material.shader.name != ShaderName)
                    Debug.LogWarning($"Mapify grass: prototype '{prefab.name}' material does not use {ShaderName}; it will not be placed correctly");
            }
            else
            {
                Debug.LogWarning($"Mapify grass: prototype '{prefab?.name}' needs a GrassPrototype with a positive density, distance and a texture, a mesh and a material");
            }
            prototypes[prefab] = p;
            return p;
        }

        private static float ComputeMeshRadiusXZ(Mesh mesh, Bounds bounds)
        {
            if (mesh != null && mesh.isReadable)
            {
                Vector3[] verts = mesh.vertices;
                float maxSq = 0f;
                for (int i = 0; i < verts.Length; i++)
                {
                    float sq = verts[i].x * verts[i].x + verts[i].z * verts[i].z;
                    if (sq > maxSq) maxSq = sq;
                }
                return Mathf.Sqrt(maxSq);
            }
            float mx = Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x));
            float mz = Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z));
            return Mathf.Sqrt(mx * mx + mz * mz);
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

        private void UpdatePeakMemory()
        {
            long total = liveInstanceBytes + liveOctantBytes + liveArgsBytes + pooledInstanceBytes + pooledArgsBytes;
            if (total > peakGpuBytes) peakGpuBytes = total;
            if (liveOctantBytes > peakOctantBytes) peakOctantBytes = liveOctantBytes;
        }

        private ComputeBuffer RentInstancesBuffer(int count, bool forOctant = false)
        {
            int capacity = Mathf.NextPowerOfTwo(Math.Max(count, 64));
            ComputeBuffer buf;
            if (instanceBufferPool.TryGetValue(capacity, out Stack<ComputeBuffer> stack) && stack.Count > 0)
            {
                pooledInstanceCount--;
                buf = stack.Pop();
                pooledInstanceBytes -= (long)buf.count * GpuGrassStride;
            }
            else
            {
                buf = new ComputeBuffer(capacity, GpuGrassStride);
            }
            long bytes = (long)buf.count * GpuGrassStride;
            if (forOctant) liveOctantBytes += bytes;
            else liveInstanceBytes += bytes;
            UpdatePeakMemory();
            return buf;
        }

        private void ReturnInstancesBuffer(ComputeBuffer buffer, bool fromOctant = false)
        {
            if (buffer == null) return;
            long bytes = (long)buffer.count * GpuGrassStride;
            if (fromOctant) liveOctantBytes -= bytes;
            else liveInstanceBytes -= bytes;
            if (pooledInstanceCount < MaxPooledTotal && pooledInstanceBytes + pooledArgsBytes + bytes <= MaxPooledGpuBytes)
            {
                if (!instanceBufferPool.TryGetValue(buffer.count, out Stack<ComputeBuffer> stack))
                    instanceBufferPool[buffer.count] = stack = new Stack<ComputeBuffer>();
                if (stack.Count < MaxPooledPerBucket)
                {
                    stack.Push(buffer);
                    pooledInstanceCount++;
                    pooledInstanceBytes += bytes;
                    UpdatePeakMemory();
                    return;
                }
            }
            buffer.Release();
        }

        private ComputeBuffer RentArgsBuffer(int uintCount)
        {
            int capacity = Mathf.NextPowerOfTwo(Math.Max(uintCount, 256));
            ComputeBuffer buf;
            if (argsBufferPool.TryGetValue(capacity, out Stack<ComputeBuffer> stack) && stack.Count > 0)
            {
                pooledArgsCount--;
                buf = stack.Pop();
                pooledArgsBytes -= (long)buf.count * sizeof(uint);
            }
            else
            {
                buf = new ComputeBuffer(capacity, sizeof(uint), ComputeBufferType.IndirectArguments);
            }
            liveArgsBytes += (long)buf.count * sizeof(uint);
            UpdatePeakMemory();
            return buf;
        }

        private void ReturnArgsBuffer(ComputeBuffer buffer)
        {
            if (buffer == null) return;
            long bytes = (long)buffer.count * sizeof(uint);
            liveArgsBytes -= bytes;
            if (pooledArgsCount < MaxPooledTotal && pooledInstanceBytes + pooledArgsBytes + bytes <= MaxPooledGpuBytes)
            {
                if (!argsBufferPool.TryGetValue(buffer.count, out Stack<ComputeBuffer> stack))
                    argsBufferPool[buffer.count] = stack = new Stack<ComputeBuffer>();
                if (stack.Count < MaxPooledPerBucket)
                {
                    stack.Push(buffer);
                    pooledArgsCount++;
                    pooledArgsBytes += bytes;
                    UpdatePeakMemory();
                    return;
                }
            }
            buffer.Release();
        }

        /// <summary>
        /// Pre-bakes all key-bucket prefix indirect argument tuples once per cell so
        /// Render never calls ComputeBuffer.SetData on the main thread.
        /// </summary>
        private void UploadCellArguments(Tile tile, Cell cell)
        {
            DrawGroup[] groups = cell.Groups;
            int[] prefixes = cell.KeyPrefixes;
            if (groups == null || groups.Length == 0) return;

            int totalUints = 0;
            for (int g = 0; g < groups.Length; g++)
            {
                groups[g].ArgsOffset = totalUints;
                totalUints += KeyBuckets * ArgumentsPerDraw;
            }
            if (totalUints == 0) return;
            if (argsUploadScratch.Length < totalUints)
                argsUploadScratch = new uint[Mathf.NextPowerOfTwo(totalUints)];

            for (int g = 0; g < groups.Length; g++)
            {
                DrawGroup dg = groups[g];
                Prototype p = tile.Prototypes[dg.Layer];
                if (p == null || !p.Valid) continue;
                int cursor = dg.ArgsOffset;
                for (int b = 0; b < KeyBuckets; b++)
                {
                    argsUploadScratch[cursor] = p.IndexCount;
                    argsUploadScratch[cursor + 1] = (uint)prefixes[dg.PrefixOffset + b];
                    argsUploadScratch[cursor + 2] = p.IndexStart;
                    argsUploadScratch[cursor + 3] = p.BaseVertex;
                    argsUploadScratch[cursor + 4] = 0;
                    cursor += ArgumentsPerDraw;
                }
            }
            cell.Arguments = RentArgsBuffer(totalUints);
            cell.Arguments.SetData(argsUploadScratch, 0, 0, totalUints);
            var blocks = new MaterialPropertyBlock[groups.Length];
            for (int g = 0; g < groups.Length; g++)
            {
                Prototype p = tile.Prototypes[groups[g].Layer];
                if (p == null || !p.Valid) continue;
                MaterialPropertyBlock b = blockPool.Count > 0 ? blockPool.Pop() : new MaterialPropertyBlock();
                b.SetBuffer(InstancesId, cell.Instances);
                b.SetFloat(OffsetId, groups[g].Start);
                blocks[g] = b;
            }
            cell.Blocks = blocks;
            cell.CachedBounds = new Bounds[groups.Length];
            cell.BlocksReady = false;
        }

        private static void PackGroups(
            List<GpuGrass>[] layerBuckets, float[] layerTop,
            float[] layerHorizReach, float[] layerVertMinPad, float[] layerVertMaxPad,
            float x0, float z0, float x1, float z1,
            GpuGrass[] dst, out DrawGroup[] groups, out int[] keyPrefixes,
            out float cellMinX, out float cellMinY, out float cellMinZ,
            out float cellMaxX, out float cellMaxY, out float cellMaxZ)
        {
            int layers = Math.Min(layerBuckets.Length, layerTop.Length);
            float invSpanX = 1f / Mathf.Max(x1 - x0, 1e-4f);
            float invSpanZ = 1f / Mathf.Max(z1 - z0, 1e-4f);
            cellMinX = cellMinY = cellMinZ = float.MaxValue;
            cellMaxX = cellMaxY = cellMaxZ = float.MinValue;

            var groupList = new List<DrawGroup>(layers * 4);
            var prefixList = new List<int>(layers * 4 * KeyBuckets);
            var subCounts = new int[SubCount * KeyBuckets];
            var subWrite = new int[SubCount * KeyBuckets];
            var sMinX = new float[SubCount];
            var sMinY = new float[SubCount];
            var sMinZ = new float[SubCount];
            var sMaxX = new float[SubCount];
            var sMaxY = new float[SubCount];
            var sMaxZ = new float[SubCount];
            var sTopY = new float[SubCount];
            var binCounts = new int[KeyBuckets];
            var binWrite = new int[KeyBuckets];

            int start = 0;
            for (int l = 0; l < layers; l++)
            {
                List<GpuGrass> bucket = layerBuckets[l];
                int cnt = bucket != null ? bucket.Count : 0;
                if (cnt == 0) continue;
                float pTop = layerTop[l];
                float reach = layerHorizReach[l];
                float vMinPad = layerVertMinPad[l];
                float vMaxPad = layerVertMaxPad[l];

                if (cnt <= SubSplit2Threshold)
                {
                    Array.Clear(binCounts, 0, KeyBuckets);
                    float rMinX = float.MaxValue, rMinY = float.MaxValue, rMinZ = float.MaxValue;
                    float rMaxX = float.MinValue, rMaxY = float.MinValue, rMaxZ = float.MinValue, topY = float.MinValue;
                    for (int i = 0; i < cnt; i++)
                    {
                        GpuGrass g = bucket[i];
                        int b = (int)(g.Key * KeyBuckets);
                        if (b < 0) b = 0; else if (b >= KeyBuckets) b = KeyBuckets - 1;
                        binCounts[b]++;
                        Vector3 pos = g.Position;
                        if (pos.x < rMinX) rMinX = pos.x; if (pos.x > rMaxX) rMaxX = pos.x;
                        if (pos.y < rMinY) rMinY = pos.y; if (pos.y > rMaxY) rMaxY = pos.y;
                        if (pos.z < rMinZ) rMinZ = pos.z; if (pos.z > rMaxZ) rMaxZ = pos.z;
                        float ty = pos.y + pTop * g.Height;
                        if (ty > topY) topY = ty;
                    }
                    int prefixOff = prefixList.Count;
                    int acc = 0;
                    for (int b = 0; b < KeyBuckets; b++)
                    {
                        binWrite[b] = start + acc;
                        acc += binCounts[b];
                        prefixList.Add(acc);
                    }
                    for (int i = 0; i < cnt; i++)
                    {
                        GpuGrass g = bucket[i];
                        int b = (int)(g.Key * KeyBuckets);
                        if (b < 0) b = 0; else if (b >= KeyBuckets) b = KeyBuckets - 1;
                        dst[binWrite[b]++] = g;
                    }
                    float bMinX = rMinX - reach, bMinY = rMinY - vMinPad, bMinZ = rMinZ - reach;
                    float bMaxX = rMaxX + reach, bMaxY = topY + vMaxPad, bMaxZ = rMaxZ + reach;
                    if (bMinX < cellMinX) cellMinX = bMinX; if (bMaxX > cellMaxX) cellMaxX = bMaxX;
                    if (bMinY < cellMinY) cellMinY = bMinY; if (bMaxY > cellMaxY) cellMaxY = bMaxY;
                    if (bMinZ < cellMinZ) cellMinZ = bMinZ; if (bMaxZ > cellMaxZ) cellMaxZ = bMaxZ;
                    groupList.Add(new DrawGroup
                    {
                        Layer = l, Start = start, Count = cnt, PrefixOffset = prefixOff, OctantStart = -1,
                        RootMinX = rMinX, RootMinY = rMinY, RootMinZ = rMinZ,
                        RootMaxX = rMaxX, RootMaxY = rMaxY, RootMaxZ = rMaxZ,
                        MinX = bMinX, MinY = bMinY, MinZ = bMinZ,
                        MaxX = bMaxX, MaxY = bMaxY, MaxZ = bMaxZ,
                        BoundsCenter = new Vector3((bMinX + bMaxX) * 0.5f, (bMinY + bMaxY) * 0.5f, (bMinZ + bMaxZ) * 0.5f),
                        BoundsSize = new Vector3(bMaxX - bMinX, bMaxY - bMinY, bMaxZ - bMinZ),
                    });
                }
                else
                {
                    int subGrid = cnt > SubSplit3Threshold ? SubGrid : 2;
                    int subCount = subGrid * subGrid;
                    float invSubX = subGrid * invSpanX;
                    float invSubZ = subGrid * invSpanZ;
                    Array.Clear(subCounts, 0, subCount * KeyBuckets);
                    for (int s = 0; s < subCount; s++)
                    {
                        sMinX[s] = sMinY[s] = sMinZ[s] = float.MaxValue;
                        sMaxX[s] = sMaxY[s] = sMaxZ[s] = sTopY[s] = float.MinValue;
                    }
                    for (int i = 0; i < cnt; i++)
                    {
                        GpuGrass g = bucket[i];
                        Vector3 pos = g.Position;
                        int sx = (int)((pos.x - x0) * invSubX);
                        if (sx < 0) sx = 0; else if (sx >= subGrid) sx = subGrid - 1;
                        int sz = (int)((pos.z - z0) * invSubZ);
                        if (sz < 0) sz = 0; else if (sz >= subGrid) sz = subGrid - 1;
                        int s = sz * subGrid + sx;
                        int b = (int)(g.Key * KeyBuckets);
                        if (b < 0) b = 0; else if (b >= KeyBuckets) b = KeyBuckets - 1;
                        subCounts[s * KeyBuckets + b]++;
                        if (pos.x < sMinX[s]) sMinX[s] = pos.x; if (pos.x > sMaxX[s]) sMaxX[s] = pos.x;
                        if (pos.y < sMinY[s]) sMinY[s] = pos.y; if (pos.y > sMaxY[s]) sMaxY[s] = pos.y;
                        if (pos.z < sMinZ[s]) sMinZ[s] = pos.z; if (pos.z > sMaxZ[s]) sMaxZ[s] = pos.z;
                        float ty = pos.y + pTop * g.Height;
                        if (ty > sTopY[s]) sTopY[s] = ty;
                    }
                    int cursor = start;
                    for (int s = 0; s < subCount; s++)
                    {
                        int baseIdx = s * KeyBuckets;
                        int subTotal = 0;
                        for (int b = 0; b < KeyBuckets; b++) subTotal += subCounts[baseIdx + b];
                        if (subTotal == 0) continue;
                        int subStart = cursor;
                        int prefixOff = prefixList.Count;
                        int acc = 0;
                        for (int b = 0; b < KeyBuckets; b++)
                        {
                            subWrite[baseIdx + b] = subStart + acc;
                            acc += subCounts[baseIdx + b];
                            prefixList.Add(acc);
                        }
                        cursor += subTotal;
                        float bMinX = sMinX[s] - reach, bMinY = sMinY[s] - vMinPad, bMinZ = sMinZ[s] - reach;
                        float bMaxX = sMaxX[s] + reach, bMaxY = sTopY[s] + vMaxPad, bMaxZ = sMaxZ[s] + reach;
                        if (bMinX < cellMinX) cellMinX = bMinX; if (bMaxX > cellMaxX) cellMaxX = bMaxX;
                        if (bMinY < cellMinY) cellMinY = bMinY; if (bMaxY > cellMaxY) cellMaxY = bMaxY;
                        if (bMinZ < cellMinZ) cellMinZ = bMinZ; if (bMaxZ > cellMaxZ) cellMaxZ = bMaxZ;
                        groupList.Add(new DrawGroup
                        {
                            Layer = l, Start = subStart, Count = subTotal, PrefixOffset = prefixOff, OctantStart = -1,
                            RootMinX = sMinX[s], RootMinY = sMinY[s], RootMinZ = sMinZ[s],
                            RootMaxX = sMaxX[s], RootMaxY = sMaxY[s], RootMaxZ = sMaxZ[s],
                            MinX = bMinX, MinY = bMinY, MinZ = bMinZ,
                            MaxX = bMaxX, MaxY = bMaxY, MaxZ = bMaxZ,
                            BoundsCenter = new Vector3((bMinX + bMaxX) * 0.5f, (bMinY + bMaxY) * 0.5f, (bMinZ + bMaxZ) * 0.5f),
                            BoundsSize = new Vector3(bMaxX - bMinX, bMaxY - bMinY, bMaxZ - bMinZ),
                        });
                    }
                    for (int i = 0; i < cnt; i++)
                    {
                        GpuGrass g = bucket[i];
                        Vector3 pos = g.Position;
                        int sx = (int)((pos.x - x0) * invSubX);
                        if (sx < 0) sx = 0; else if (sx >= subGrid) sx = subGrid - 1;
                        int sz = (int)((pos.z - z0) * invSubZ);
                        if (sz < 0) sz = 0; else if (sz >= subGrid) sz = subGrid - 1;
                        int s = sz * subGrid + sx;
                        int b = (int)(g.Key * KeyBuckets);
                        if (b < 0) b = 0; else if (b >= KeyBuckets) b = KeyBuckets - 1;
                        dst[subWrite[s * KeyBuckets + b]++] = g;
                    }
                }
                start += cnt;
            }
            groups = groupList.ToArray();
            keyPrefixes = prefixList.ToArray();
        }

        private Cell Build(Tile tile, int cx, int cz)
        {
            TerrainData data = tile.Data;
            int layers = tile.Prototypes.Length;
            if (buckets.Length < layers)
            {
                Array.Resize(ref buckets, layers);
                for (int i = 0; i < layers; i++)
                    if (buckets[i] == null) buckets[i] = new List<GpuGrass>(2048);
            }
            for (int i = 0; i < buckets.Length; i++) buckets[i]?.Clear();

            int dx0 = cx * tile.DetailPerCell, dz0 = cz * tile.DetailPerCell;
            int w = Mathf.Min(tile.DetailPerCell, tile.Resolution - dx0), h = Mathf.Min(tile.DetailPerCell, tile.Resolution - dz0);
            float m = tile.DetailMeters, area = m * m;
            float x0 = dx0 * m, z0 = dz0 * m;
            float x1 = x0 + w * m, z1 = z0 + h * m;

            // Heightmap samples covering the cell, for bilinear heights and slopes.
            int hres = data.heightmapResolution;
            float spacingX = tile.Size.x / (hres - 1), spacingZ = tile.Size.z / (hres - 1);
            int hx0 = Mathf.Clamp(Mathf.FloorToInt(x0 / spacingX), 0, hres - 2);
            int hz0 = Mathf.Clamp(Mathf.FloorToInt(z0 / spacingZ), 0, hres - 2);
            int hx1 = Mathf.Clamp(Mathf.CeilToInt(x1 / spacingX), hx0 + 1, hres - 1);
            int hz1 = Mathf.Clamp(Mathf.CeilToInt(z1 / spacingZ), hz0 + 1, hres - 1);
            float[,] heights = data.GetHeights(hx0, hz0, hx1 - hx0 + 1, hz1 - hz0 + 1);
            int hRows = heights.GetLength(0), hCols = heights.GetLength(1);
            float invSpacingX = 1f / spacingX, invSpacingZ = 1f / spacingZ;
            float sizeY = tile.Size.y;
            float minY = float.MaxValue, maxY = float.MinValue;
            int total = 0;

            for (int l = 0; l < layers; l++)
            {
                Prototype p = tile.Prototypes[l];
                if (p == null || !p.Valid) continue;
                int[,] values = data.GetDetailLayer(dx0, dz0, w, h, l);
                List<GpuGrass> bucket = buckets[l];
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int value = values[z, x];
                        if (value <= 0) continue;
                        int gx = dx0 + x, gz = dz0 + z;
                        uint seed = GrassPlacement.Hash(gx, gz, l, 0, tile.Salt);
                        int n = GrassPlacement.Count(value, p.MaxDensity, area, 1f, GrassPlacement.Unit(seed));
                        float level = Mathf.Min(value, GrassPlacement.MaxValue) / (float)GrassPlacement.MaxValue;
                        float densityHeight = 1f - p.DensityHeight * 0.5f * (1f - level);
                        for (int k = 0; k < n; k++)
                        {
                            uint r = GrassPlacement.Hash(gx, gz, l, k + 1, tile.Salt);
                            float ux = GrassPlacement.Unit(r);
                            r = GrassPlacement.Next(r);
                            float uz = GrassPlacement.Unit(r);
                            if (p.Conform && n >= 4) GrassPlacement.Spread(seed, k, ref ux, ref uz);
                            r = GrassPlacement.Next(r);
                            float rotation = GrassPlacement.Unit(r) * 2f * Mathf.PI;
                            r = GrassPlacement.Next(r);
                            float height = Mathf.Lerp(p.MinHeight, p.MaxHeight, GrassPlacement.Unit(r)) * densityHeight;
                            r = GrassPlacement.Next(r);
                            float width = height * Mathf.Lerp(p.MinWidth, p.MaxWidth, GrassPlacement.Unit(r));
                            r = GrassPlacement.Next(r);
                            float variation = GrassPlacement.Unit(r) * 2f - 1f;
                            r = GrassPlacement.Next(r);
                            float key = GrassPlacement.Unit(r);

                            float px = (gx + ux) * m, pz = (gz + uz) * m;
                            float y = Ground(heights, hRows, hCols, px * invSpacingX - hx0, pz * invSpacingZ - hz0, sizeY, invSpacingX, invSpacingZ, out float dx, out float dz);
                            y -= RootDepth(p.Conform, p.Sink, p.Radius * width, dx, dz, ref variation);
                            if (y < minY) minY = y;
                            float topY = y + p.Top * height;
                            if (topY > maxY) maxY = topY;
                            bucket.Add(new GpuGrass
                            {
                                Position = new Vector3(px, y, pz), Rotation = rotation, Height = height, Width = width,
                                Variation = variation, Key = key,
                            });
                        }
                    }
                total += bucket.Count;
            }

            var cell = new Cell
            {
                Total = total,
                CellX0 = x0, CellZ0 = z0, CellX1 = x1, CellZ1 = z1,
                IncludesNear = true,
            };
            if (total == 0)
            {
                cell.MinX = x0; cell.MinY = tile.MinY; cell.MinZ = z0;
                cell.MaxX = x1; cell.MaxY = tile.MaxY; cell.MaxZ = z1;
                return cell;
            }
            if (uploadScratch.Length < total)
                uploadScratch = new GpuGrass[Mathf.NextPowerOfTwo(total)];
            var layerTops = new float[layers];
            var layerHoriz = new float[layers];
            var layerVMin = new float[layers];
            var layerVMax = new float[layers];
            for (int l = 0; l < layers; l++)
            {
                Prototype p = tile.Prototypes[l];
                if (p == null || !p.Valid) continue;
                layerTops[l] = p.TopScaled;
                layerHoriz[l] = p.HorizReach;
                layerVMin[l] = p.VertMinPad;
                layerVMax[l] = p.VertMaxPad;
            }
            PackGroups(buckets, layerTops, layerHoriz, layerVMin, layerVMax, x0, z0, x1, z1, uploadScratch,
                out cell.Groups, out cell.KeyPrefixes,
                out cell.MinX, out cell.MinY, out cell.MinZ, out cell.MaxX, out cell.MaxY, out cell.MaxZ);
            cell.Instances = RentInstancesBuffer(total);
            cell.Instances.SetData(uploadScratch, 0, 0, total);
            UploadCellArguments(tile, cell);
            return cell;
        }

        private PendingCellBuild StartAsyncCellBuild(Tile tile, int cx, int cz, bool includeNear)
        {
            TerrainData data = tile.Data;
            int layers = tile.Prototypes.Length;
            int dx0 = cx * tile.DetailPerCell, dz0 = cz * tile.DetailPerCell;
            int w = Mathf.Min(tile.DetailPerCell, tile.Resolution - dx0), h = Mathf.Min(tile.DetailPerCell, tile.Resolution - dz0);
            float m = tile.DetailMeters;
            float x0 = dx0 * m, z0 = dz0 * m;
            float x1 = x0 + w * m, z1 = z0 + h * m;

            int hres = data.heightmapResolution;
            float spacingX = tile.Size.x / (hres - 1), spacingZ = tile.Size.z / (hres - 1);
            int hx0 = Mathf.Clamp(Mathf.FloorToInt(x0 / spacingX), 0, hres - 2);
            int hz0 = Mathf.Clamp(Mathf.FloorToInt(z0 / spacingZ), 0, hres - 2);
            int hx1 = Mathf.Clamp(Mathf.CeilToInt(x1 / spacingX), hx0 + 1, hres - 1);
            int hz1 = Mathf.Clamp(Mathf.CeilToInt(z1 / spacingZ), hz0 + 1, hres - 1);
            float[,] heights = data.GetHeights(hx0, hz0, hx1 - hx0 + 1, hz1 - hz0 + 1);

            var snaps = new PrototypeSnapshot[layers];
            var detailSlices = new int[layers][,];
            for (int l = 0; l < layers; l++)
            {
                Prototype p = tile.Prototypes[l];
                if (p == null || !p.Valid) continue;
                snaps[l] = new PrototypeSnapshot
                {
                    Valid = true, Conform = p.Conform, MaxDensity = p.MaxDensity,
                    MinHeight = p.MinHeight, MaxHeight = p.MaxHeight,
                    MinWidth = p.MinWidth, MaxWidth = p.MaxWidth,
                    DensityHeight = p.DensityHeight, Sink = p.Sink, Radius = p.Radius, Top = p.Top,
                    TopScaled = p.TopScaled, HorizReach = p.HorizReach, VertMinPad = p.VertMinPad, VertMaxPad = p.VertMaxPad,
                };
                if (!includeNear && p.Distance < 65f) continue;
                detailSlices[l] = data.GetDetailLayer(dx0, dz0, w, h, l);
            }

            float sizeY = tile.Size.y, tileMinY = tile.MinY, tileMaxY = tile.MaxY, tileTop = tile.Top;
            int tileSalt = tile.Salt;
            int key = cz * tile.CellsX + cx;
            return new PendingCellBuild
            {
                Tile = tile,
                Data = data,
                Cx = cx, Cz = cz, Key = key,
                IncludesNear = includeNear,
                Task = Task.Run(() => BuildCellOffThread(snaps, detailSlices, heights, dx0, dz0, w, h, m, x0, z0, x1, z1,
                    hx0, hz0, spacingX, spacingZ, sizeY, tileMinY, tileMaxY, tileTop, tileSalt, includeNear)),
            };
        }

        private static BuiltCellResult BuildCellOffThread(
            PrototypeSnapshot[] snaps, int[][,] detailSlices, float[,] heights,
            int dx0, int dz0, int w, int h, float m, float x0, float z0, float x1, float z1,
            int hx0, int hz0, float spacingX, float spacingZ, float sizeY,
            float tileMinY, float tileMaxY, float tileTop, int tileSalt, bool includeNear)
        {
            int layers = snaps.Length;
            float area = m * m;
            int hRows = heights.GetLength(0), hCols = heights.GetLength(1);
            float invSpacingX = 1f / spacingX, invSpacingZ = 1f / spacingZ;
            float minY = float.MaxValue, maxY = float.MinValue;
            List<GpuGrass>[] localBuckets = RentWorkerBuckets(layers);
            int total = 0;

            for (int l = 0; l < layers; l++)
            {
                int[,] values = detailSlices[l];
                if (values == null || !snaps[l].Valid) continue;
                PrototypeSnapshot p = snaps[l];
                List<GpuGrass> bucket = localBuckets[l];
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int value = values[z, x];
                        if (value <= 0) continue;
                        int gx = dx0 + x, gz = dz0 + z;
                        uint seed = GrassPlacement.Hash(gx, gz, l, 0, tileSalt);
                        int n = GrassPlacement.Count(value, p.MaxDensity, area, 1f, GrassPlacement.Unit(seed));
                        float level = Mathf.Min(value, GrassPlacement.MaxValue) / (float)GrassPlacement.MaxValue;
                        float densityHeight = 1f - p.DensityHeight * 0.5f * (1f - level);
                        for (int k = 0; k < n; k++)
                        {
                            uint r = GrassPlacement.Hash(gx, gz, l, k + 1, tileSalt);
                            float ux = GrassPlacement.Unit(r);
                            r = GrassPlacement.Next(r);
                            float uz = GrassPlacement.Unit(r);
                            if (p.Conform && n >= 4) GrassPlacement.Spread(seed, k, ref ux, ref uz);
                            r = GrassPlacement.Next(r);
                            float rotation = GrassPlacement.Unit(r) * 2f * Mathf.PI;
                            r = GrassPlacement.Next(r);
                            float height = Mathf.Lerp(p.MinHeight, p.MaxHeight, GrassPlacement.Unit(r)) * densityHeight;
                            r = GrassPlacement.Next(r);
                            float width = height * Mathf.Lerp(p.MinWidth, p.MaxWidth, GrassPlacement.Unit(r));
                            r = GrassPlacement.Next(r);
                            float variation = GrassPlacement.Unit(r) * 2f - 1f;
                            r = GrassPlacement.Next(r);
                            float key = GrassPlacement.Unit(r);

                            float px = (gx + ux) * m, pz = (gz + uz) * m;
                            float y = Ground(heights, hRows, hCols, px * invSpacingX - hx0, pz * invSpacingZ - hz0, sizeY, invSpacingX, invSpacingZ, out float dx, out float dz);
                            y -= RootDepth(p.Conform, p.Sink, p.Radius * width, dx, dz, ref variation);
                            if (y < minY) minY = y;
                            float topY = y + p.Top * height;
                            if (topY > maxY) maxY = topY;
                            bucket.Add(new GpuGrass
                            {
                                Position = new Vector3(px, y, pz), Rotation = rotation, Height = height, Width = width,
                                Variation = variation, Key = key,
                            });
                        }
                    }
                total += bucket.Count;
            }

            var cell = new Cell
            {
                Total = total,
                CellX0 = x0, CellZ0 = z0, CellX1 = x1, CellZ1 = z1,
                IncludesNear = includeNear,
            };
            if (total == 0)
            {
                ReturnWorkerBuckets(localBuckets);
                cell.MinX = x0; cell.MinY = tileMinY; cell.MinZ = z0;
                cell.MaxX = x1; cell.MaxY = tileMaxY; cell.MaxZ = z1;
                return new BuiltCellResult { Cell = cell };
            }

            GpuGrass[] data = RentWorkerData(total);
            var layerTops = new float[layers];
            var layerHoriz = new float[layers];
            var layerVMin = new float[layers];
            var layerVMax = new float[layers];
            for (int l = 0; l < layers; l++)
            {
                if (!snaps[l].Valid) continue;
                layerTops[l] = snaps[l].TopScaled;
                layerHoriz[l] = snaps[l].HorizReach;
                layerVMin[l] = snaps[l].VertMinPad;
                layerVMax[l] = snaps[l].VertMaxPad;
            }
            PackGroups(localBuckets, layerTops, layerHoriz, layerVMin, layerVMax, x0, z0, x1, z1, data,
                out cell.Groups, out cell.KeyPrefixes,
                out cell.MinX, out cell.MinY, out cell.MinZ, out cell.MaxX, out cell.MaxY, out cell.MaxZ);
            ReturnWorkerBuckets(localBuckets);
            GpuGrass[] octantData = null;
            int octantStride = 0;
            if (includeNear)
                octantData = BuildOctantOrders(data, cell.Groups, out octantStride);
            return new BuiltCellResult { Cell = cell, Data = data, OctantData = octantData, OctantStride = octantStride };
        }

        /// <summary>
        /// Pre-sorts dense near-cell DrawGroups front-to-back along 8 compass octants on the worker thread.
        /// Only octants 0..3 are sorted; octants 4..7 are their exact reversals.
        /// </summary>
        private static GpuGrass[] BuildOctantOrders(GpuGrass[] baseData, DrawGroup[] groups, out int octantStride)
        {
            octantStride = 0;
            int maxGroup = 0;
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Count >= OctantSortMinCount)
                {
                    groups[g].OctantStart = octantStride;
                    octantStride += groups[g].Count;
                    if (groups[g].Count > maxGroup) maxGroup = groups[g].Count;
                }
                else
                {
                    groups[g].OctantStart = -1;
                }
            }
            if (octantStride == 0) return null;

            GpuGrass[] dst = RentWorkerOctantData(octantStride * GrassPlacement.SortOctants);
            var keys = new float[maxGroup];
            var idx = new int[maxGroup];

            for (int g = 0; g < groups.Length; g++)
            {
                int octStart = groups[g].OctantStart;
                if (octStart < 0) continue;
                int srcStart = groups[g].Start;
                int count = groups[g].Count;
                for (int o = 0; o < 4; o++)
                {
                    GrassPlacement.OctantDirection(o, out float dx, out float dz);
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 pos = baseData[srcStart + i].Position;
                        keys[i] = pos.x * dx + pos.z * dz;
                        idx[i] = i;
                    }
                    Array.Sort(keys, idx, 0, count);
                    int fwdOff = o * octantStride + octStart;
                    int revOff = (o + 4) * octantStride + octStart;
                    for (int i = 0; i < count; i++)
                    {
                        GpuGrass item = baseData[srcStart + idx[i]];
                        dst[fwdOff + i] = item;
                        dst[revOff + (count - 1 - i)] = item;
                    }
                }
            }
            return dst;
        }

        // Shared by synchronous previews and worker placement. Only opt-in
        // materials decode the gradient and shear the mesh to meet the ground.
        private static float RootDepth(bool conform, float sink, float radius, float dx, float dz, ref float variation)
        {
            if (!conform) return GrassPlacement.Sink(Mathf.Sqrt(dx * dx + dz * dz), radius, sink, 0.5f);
            variation = GrassPlacement.PackSlope(variation, dx, dz);
            return sink;
        }

        /// <summary>Bilinear terrain height (terrain-local meters) at heightmap block coordinates, and its local gradient.</summary>
        private static float Ground(float[,] heights, int rows, int cols, float u, float v, float sizeY, float invSpacingX, float invSpacingZ, out float dx, out float dz)
        {
            u = u < 0f ? 0f : u > cols - 1.0001f ? cols - 1.0001f : u;
            v = v < 0f ? 0f : v > rows - 1.0001f ? rows - 1.0001f : v;
            int c = (int)u, r = (int)v;
            float fu = u - c, fv = v - r;
            float h00 = heights[r, c], h10 = heights[r, c + 1], h01 = heights[r + 1, c], h11 = heights[r + 1, c + 1];
            dx = ((h10 - h00) * (1f - fv) + (h11 - h01) * fv) * sizeY * invSpacingX;
            dz = ((h01 - h00) * (1f - fu) + (h11 - h10) * fu) * sizeY * invSpacingZ;
            return ((h00 * (1f - fu) + h10 * fu) * (1f - fv) + (h01 * (1f - fu) + h11 * fu) * fv) * sizeY;
        }

        private void ReleaseOctants(Cell cell)
        {
            if (cell.OctantBlocks != null)
            {
                for (int i = 0; i < cell.OctantBlocks.Length; i++)
                {
                    MaterialPropertyBlock b = cell.OctantBlocks[i];
                    if (b == null) continue;
                    b.Clear();
                    if (blockPool.Count < MaxPooledBlocks) blockPool.Push(b);
                }
                cell.OctantBlocks = null;
            }
            if (cell.PendingOctantData != null)
            {
                ReturnWorkerOctantData(cell.PendingOctantData);
                cell.PendingOctantData = null;
            }
            cell.OctantReadyMask = 0;
            cell.OctantStride = 0;
            if (cell.OctantInstances != null)
            {
                ReturnInstancesBuffer(cell.OctantInstances, true);
                cell.OctantInstances = null;
            }
        }

        private void Release(Cell cell)
        {
            if (cell.Blocks != null)
            {
                for (int i = 0; i < cell.Blocks.Length; i++)
                {
                    MaterialPropertyBlock b = cell.Blocks[i];
                    if (b == null) continue;
                    b.Clear();
                    if (blockPool.Count < MaxPooledBlocks) blockPool.Push(b);
                }
                cell.Blocks = null;
                cell.CachedBounds = null;
            }
            ReleaseOctants(cell);
            if (cell.Instances != null)
            {
                ReturnInstancesBuffer(cell.Instances);
                cell.Instances = null;
            }
            if (cell.Arguments != null)
            {
                ReturnArgsBuffer(cell.Arguments);
                cell.Arguments = null;
            }
            loadedCells--;
            loadedInstances -= cell.Total;
        }

        private static void DetachPending(PendingCellBuild job)
        {
            if (job == null || job.Task == null) return;
            job.Task.ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    // Observe the exception so detached tasks never trigger UnobservedTaskException.
                    AggregateException ignored = t.Exception;
                    return;
                }
                if (t.Status == TaskStatus.RanToCompletion && t.Result != null)
                {
                    ReturnWorkerData(t.Result.Data);
                    ReturnWorkerOctantData(t.Result.OctantData);
                }
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private void Release(Tile tile)
        {
            foreach (Cell cell in tile.Cells.Values) Release(cell);
            tile.Cells.Clear();
            for (int i = pendingCells.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(pendingCells[i].Tile, tile))
                {
                    PendingCellBuild job = pendingCells[i];
                    pendingKeys.Remove(PendingCellId(tile, job.Key));
                    pendingCells.RemoveAt(i);
                    DetachPending(job);
                }
            }
        }

        private void DrainPools()
        {
            foreach (Stack<ComputeBuffer> stack in instanceBufferPool.Values)
                while (stack.Count > 0) stack.Pop().Release();
            instanceBufferPool.Clear();
            pooledInstanceCount = 0;
            pooledInstanceBytes = 0;
            foreach (Stack<ComputeBuffer> stack in argsBufferPool.Values)
                while (stack.Count > 0) stack.Pop().Release();
            argsBufferPool.Clear();
            pooledArgsCount = 0;
            pooledArgsBytes = 0;
            blockPool.Clear();
        }

        public void Dispose()
        {
            foreach (Tile tile in tiles.Values) Release(tile);
            tiles.Clear();
            tileList.Clear();
            for (int i = 0; i < pendingCells.Count; i++) DetachPending(pendingCells[i]);
            pendingCells.Clear();
            pendingKeys.Clear();
            DrainPools();
            foreach (KeyValuePair<Terrain, float> pair in switchedOff)
                if (pair.Key != null)
                    pair.Key.detailObjectDistance = pair.Value;
            switchedOff.Clear();
            rejected.Clear();
            drawQueue.Clear();
            candidates.Clear();
            foreach (Prototype p in prototypes.Values)
            {
                if (p.OwnsMaterial && p.Material != null)
                    DestroyAsset(p.Material);
            }
            prototypes.Clear();
        }

        private static void DestroyAsset(UnityEngine.Object obj)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
