using System;
using System.Collections.Generic;
using Mapify.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Mapify.Editor
{
    /// <summary>One route of a procedural turnout, relative to the turnout's origin (the joint).</summary>
    public sealed class TurnoutRouteInput
    {
        public readonly List<Vector3> Positions = new List<Vector3>();
        public readonly List<Vector3> Forwards = new List<Vector3>();
        public readonly List<Vector3> Ups = new List<Vector3>();
    }

    /// <summary>What <see cref="TurnoutBuilder.Build"/> made, and where generated track takes over.</summary>
    public sealed class TurnoutResult
    {
        public bool Valid;
        public string Problem;
        public GameObject Root;
        public TurnoutVisual Visual;
        public int LeftRoute;
        public float FrogPoint, FrogAngle, FrogNumber, Throat;
        public bool Truncated;
        /// <summary>Per input route: the station where generated rails resume.</summary>
        public readonly int[] RailEndStation = new int[2];
        public readonly float[] RailEnd = new float[2];
        /// <summary>Per input route: arc length up to which the turnout's ties replace generated sleepers.</summary>
        public readonly float[] TieEnd = new float[2];
        public int Vertices;
    }

    /// <summary>
    /// Builds the meshes of a procedural turnout (<see cref="TurnoutPlanner"/>):
    /// static rails, two switch points that turn about the frog throat
    /// (<see cref="TurnoutVisual"/>), timbers and rail fastenings. Rails are swept
    /// with the given rail profile and UVs like Derail Valley's generated rails
    /// (along: meters, across: fraction of the profile). Timbers and fastenings
    /// use the stock tie atlas layout (SleeperNew), measured from the stock
    /// junction's sleeper and anchor meshes. LOD levels follow the stock junction.
    /// </summary>
    public static class TurnoutBuilder
    {
        // Stock junction LODGroup: size 24.35 m; fastenings until 0.85, ties until 0.215, rails until 0.083.
        public const float LodSize = 24.35f;
        private static readonly float[] LodHeights = { 0.85f, 0.215f, 0.083f };

        // SleeperNew atlas: tie tops (with rail seat shadows at u 0.23-0.28 and 0.72-0.77), the
        // two long sides below and above each top band, and end grain at u 0-0.0771.
        private static readonly Vector2[] TieTopBands = { new Vector2(0.0557f, 0.1729f), new Vector2(0.2979f, 0.4150f), new Vector2(0.5552f, 0.6724f), new Vector2(0.8120f, 0.9300f) };
        private static readonly Vector2[] TieSideBandsBelow = { new Vector2(0.0f, 0.0557f), new Vector2(0.2275f, 0.2979f), new Vector2(0.4850f, 0.5552f), new Vector2(0.7422f, 0.8120f) };
        private static readonly Vector2[] TieSideBandsAbove = { new Vector2(0.1729f, 0.2275f), new Vector2(0.4150f, 0.4850f), new Vector2(0.6724f, 0.7422f), new Vector2(0.9300f, 1.0f) };
        private const float TieCleanU0 = 0.30f, TieCleanU1 = 0.70f; // between the rail seat shadows
        private const float TieUPerMeter = 0.8438f / 2.464f;      // stock 2.464 m tie spans u 0.0771-0.9209
        private const float TieEndU = 0.0771f;
        private static readonly Rect AnchorUv = new Rect(0.001f, 0.1738f, 0.0752f, 0.0616f);

        // Stock rail fastening block, relative to the rail center line and rail top (measured from the stock anchors mesh).
        private const float AnchorOuter = 0.181f, AnchorInner = -0.0276f, AnchorTopOuter = 0.088f;
        private const float AnchorHalfLength = 0.093f, AnchorTopHalfLength = 0.074f, AnchorHeight = 0.058f;

        /// <summary>
        /// CPU-only planned turnout layout and swept mesh buffers produced by
        /// <see cref="Prepare"/> on any thread and turned into Unity objects on the main
        /// thread by <see cref="Instantiate"/>.
        /// </summary>
        public sealed class PreparedTurnout
        {
            internal TurnoutLayout Layout;
            internal MeshData StaticRails;
            internal MeshData[] MovingRails;
            internal MeshData Ties;
            internal MeshData Anchors;
            public string Problem;
            public bool Valid => Layout != null && Layout.Valid;
        }

        /// <summary>
        /// Pure C# planning and mesh generation for one turnout (safe to call from worker threads).
        /// </summary>
        public static PreparedTurnout Prepare(TurnoutRouteInput a, TurnoutRouteInput b, Vector3? stand,
            Vector2[] railProfile, float railEdgeOffset)
        {
            var prepared = new PreparedTurnout();
            var spec = new TurnoutSpec { HeadHalfWidth = railEdgeOffset };
            TurnoutLayout layout;
            try
            {
                layout = TurnoutPlanner.Plan(Route(a), Route(b), spec, stand.HasValue ? V(stand.Value) : (Vec3?)null);
            }
            catch (ArgumentException e)
            {
                prepared.Problem = e.Message;
                return prepared;
            }
            if (!layout.Valid)
            {
                prepared.Problem = layout.Problem;
                return prepared;
            }

            prepared.Layout = layout;
            float headEdge = HeadHalfWidth(railProfile);

            var rails = new MeshData();
            foreach (RailPiece piece in layout.StaticRails) Sweep(rails, piece, railProfile, headEdge, Vector3.zero);
            prepared.StaticRails = rails;

            var movingMeshes = new MeshData[layout.MovingRails.Length];
            for (int i = 0; i < layout.MovingRails.Length; i++)
            {
                MovingRail moving = layout.MovingRails[i];
                var mesh = new MeshData();
                Sweep(mesh, moving.Rail, railProfile, headEdge, V(moving.Pivot));
                movingMeshes[i] = mesh;
            }
            prepared.MovingRails = movingMeshes;

            var ties = new MeshData();
            foreach (TurnoutTie tie in layout.Ties) AddTie(ties, tie, spec);
            prepared.Ties = ties;

            var anchors = new MeshData();
            foreach (RailAnchor anchor in layout.Anchors) AddAnchor(anchors, anchor, spec);
            prepared.Anchors = anchors;

            return prepared;
        }

        /// <summary>
        /// Creates the Unity GameObjects and meshes from a <see cref="PreparedTurnout"/> on the main thread.
        /// </summary>
        public static TurnoutResult Instantiate(string name, PreparedTurnout prepared,
            Material railMaterial, Material tieMaterial, Transform parent, Vector3 worldOrigin)
        {
            var result = new TurnoutResult();
            if (prepared == null || !prepared.Valid)
            {
                result.Problem = prepared?.Problem ?? "invalid turnout";
                return result;
            }

            TurnoutLayout layout = prepared.Layout;
            result.Valid = true;
            result.LeftRoute = layout.LeftRoute;
            result.FrogPoint = (float)layout.FrogPoint;
            result.FrogAngle = (float)layout.FrogAngleDegrees;
            result.FrogNumber = (float)layout.FrogNumber;
            result.Throat = (float)layout.Throat;
            result.Truncated = layout.Truncated;
            for (int i = 0; i < 2; i++)
            {
                result.RailEndStation[i] = layout.RailEndStation[i];
                result.RailEnd[i] = (float)layout.RailEnd[i];
                result.TieEnd[i] = (float)layout.TieEnd[i];
            }

            var root = new GameObject(name);
            try
            {
                InstantiateMeshes(root, prepared, railMaterial, tieMaterial, parent, worldOrigin, result);
            }
            catch
            {
                // Leave no half-built turnout behind: the caller keeps the plain rails.
                Object.DestroyImmediate(root);
                result.Valid = false;
                result.Root = null;
                throw;
            }
            return result;
        }

        /// <summary>
        /// Plans and builds a turnout. Positions are relative to <paramref name="worldOrigin"/>,
        /// where the root object is placed, unrotated, under <paramref name="parent"/>.
        /// <paramref name="railProfile"/> has x to the right and y up, rail top at y 0,
        /// ordered like Derail Valley's rail shape (left foot, over the head, right foot).
        /// </summary>
        public static TurnoutResult Build(string name, TurnoutRouteInput a, TurnoutRouteInput b, Vector3? stand,
            Vector2[] railProfile, float railEdgeOffset, Material railMaterial, Material tieMaterial,
            Transform parent, Vector3 worldOrigin)
        {
            PreparedTurnout prepared = Prepare(a, b, stand, railProfile, railEdgeOffset);
            return Instantiate(name, prepared, railMaterial, tieMaterial, parent, worldOrigin);
        }

        private static void InstantiateMeshes(GameObject root, PreparedTurnout prepared,
            Material railMaterial, Material tieMaterial, Transform parent, Vector3 worldOrigin, TurnoutResult result)
        {
            TurnoutLayout layout = prepared.Layout;
            root.transform.SetParent(parent, false);
            root.transform.position = worldOrigin;
            root.transform.rotation = Quaternion.identity;
            result.Root = root;

            var renderers = new List<Renderer>[3] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };

            // Static rails in one mesh.
            Renderer railRenderer = AddMesh(root, "rails", prepared.StaticRails, railMaterial, ShadowCastingMode.On, ref result.Vertices);
            if (railRenderer) for (int l = 0; l < 3; l++) renderers[l].Add(railRenderer);

            // Switch points, each turning about its pivot.
            var visual = root.AddComponent<TurnoutVisual>();
            var points = new List<TurnoutVisual.SwitchPoint>();
            for (int i = 0; i < layout.MovingRails.Length; i++)
            {
                MovingRail moving = layout.MovingRails[i];
                var pivot = new GameObject("switch point " + (i + 1));
                pivot.transform.SetParent(root.transform, false);
                pivot.transform.localPosition = V(moving.Pivot);
                Renderer r = AddMesh(pivot, "rail", prepared.MovingRails[i], railMaterial, ShadowCastingMode.On, ref result.Vertices);
                if (r) for (int l = 0; l < 3; l++) renderers[l].Add(r);
                points.Add(new TurnoutVisual.SwitchPoint
                {
                    transform = pivot.transform,
                    axis = V(moving.Axis),
                    openAngle = (float)moving.OpenAngle,
                    closedForRoute = moving.ClosedForRoute,
                });
            }
            visual.points = points.ToArray();

            // Timbers and fastenings.
            Renderer tieRenderer = AddMesh(root, "ties", prepared.Ties, tieMaterial, ShadowCastingMode.On, ref result.Vertices);
            if (tieRenderer) for (int l = 0; l < 2; l++) renderers[l].Add(tieRenderer);
            Renderer anchorRenderer = AddMesh(root, "fastenings", prepared.Anchors, tieMaterial, ShadowCastingMode.Off, ref result.Vertices);
            if (anchorRenderer) renderers[0].Add(anchorRenderer);

            var lodGroup = root.AddComponent<LODGroup>();
            var lods = new LOD[3];
            for (int l = 0; l < 3; l++) lods[l] = new LOD(LodHeights[l], renderers[l].ToArray());
            lodGroup.SetLODs(lods);
            lodGroup.size = LodSize;
            lodGroup.localReferencePoint = V(layout.MovingRails[0].Pivot) * 0.5f;

            result.Visual = visual;
        }

        private static TurnoutRoute Route(TurnoutRouteInput input)
        {
            var p = new List<Vec3>(input.Positions.Count);
            var u = new List<Vec3>(input.Positions.Count);
            List<Vec3> f = input.Forwards.Count == input.Positions.Count ? new List<Vec3>(input.Positions.Count) : null;
            for (int i = 0; i < input.Positions.Count; i++)
            {
                p.Add(V(input.Positions[i]));
                u.Add(i < input.Ups.Count ? V(input.Ups[i]) : Vec3.Up);
                f?.Add(V(input.Forwards[i]));
            }
            return new TurnoutRoute(p, u, f);
        }

        private static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Vector3 V(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        /// <summary>Half width of the rail head (the widest point within 5 cm of the top).</summary>
        private static float HeadHalfWidth(Vector2[] profile)
        {
            float half = 0f;
            foreach (Vector2 p in profile)
                if (p.y > -0.05f)
                    half = Mathf.Max(half, Mathf.Abs(p.x));
            return half > 0f ? half : 0.035f;
        }

        internal sealed class MeshData
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();
        }

        private static Renderer AddMesh(GameObject owner, string name, MeshData data, Material material, ShadowCastingMode shadows, ref int vertexCount)
        {
            if (data.Vertices.Count == 0) return null;
            var go = new GameObject(name);
            go.transform.SetParent(owner.transform, false);
            var mesh = new Mesh { name = owner.name + " " + name };
            if (data.Vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(data.Vertices);
            mesh.SetUVs(0, data.Uvs);
            mesh.SetTriangles(data.Triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            // In game nothing reads the mesh again: keep only the GPU copy.
            if (Application.isPlaying) mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows;
            vertexCount += data.Vertices.Count;
            return renderer;
        }

        /// <summary>
        /// Sweeps <paramref name="profile"/> through the stations of <paramref name="piece"/>,
        /// narrowing it toward the running edge by each station's scale. Triangles,
        /// end caps and UVs follow Derail Valley's MeshSweeperJob.
        /// </summary>
        private static void Sweep(MeshData mesh, RailPiece piece, Vector2[] profile, float headEdge, Vector3 origin)
        {
            int n = piece.Stations.Count, m = profile.Length;
            if (n < 2 || m < 2) return;
            var uAcross = new float[m];
            float total = 0f;
            for (int j = 1; j < m; j++)
            {
                total += Vector2.Distance(profile[j - 1], profile[j]);
                uAcross[j] = total;
            }
            for (int j = 1; j < m; j++) uAcross[j] = total > 0 ? uAcross[j] / total : 0f;

            var positions = new Vector3[n];
            for (int i = 0; i < n; i++) positions[i] = V(piece.Stations[i].Position) - origin;
            float edge = piece.GaugeSide * headEdge;
            int baseIndex = mesh.Vertices.Count;
            float along = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) along += Vector3.Distance(positions[i - 1], positions[i]);
                Vector3 forward = (positions[Math.Min(i + 1, n - 1)] - positions[Math.Max(i - 1, 0)]).normalized;
                Vector3 up = V(piece.Stations[i].Up);
                Vector3 right = Vector3.Cross(up, forward).normalized;
                up = Vector3.Cross(forward, right).normalized;
                float scale = (float)piece.Stations[i].Scale;
                for (int j = 0; j < m; j++)
                {
                    float x = edge + (profile[j].x - edge) * scale;
                    mesh.Vertices.Add(positions[i] + right * x + up * profile[j].y);
                    mesh.Uvs.Add(new Vector2(uAcross[j], along));
                    if (i > 0 && j > 0)
                    {
                        int cur = baseIndex + i * m + j, prev = cur - m;
                        mesh.Triangles.Add(prev - 1);
                        mesh.Triangles.Add(cur - 1);
                        mesh.Triangles.Add(prev);
                        mesh.Triangles.Add(prev);
                        mesh.Triangles.Add(cur - 1);
                        mesh.Triangles.Add(cur);
                    }
                }
            }
            Cap(mesh, baseIndex, m, true);
            Cap(mesh, baseIndex + (n - 1) * m, m, false);
        }

        private static void Cap(MeshData mesh, int ring, int m, bool reversed)
        {
            for (int i = 0; i < m / 2; i++)
            {
                int a = ring + i, a1 = a + 1, b = ring + m - i - 1, b1 = b - 1;
                bool last = i == m / 2 - 1;
                if (reversed)
                {
                    mesh.Triangles.Add(a);
                    mesh.Triangles.Add(a1);
                    mesh.Triangles.Add(b);
                    if (!last)
                    {
                        mesh.Triangles.Add(b);
                        mesh.Triangles.Add(a1);
                        mesh.Triangles.Add(b1);
                    }
                }
                else
                {
                    mesh.Triangles.Add(a);
                    mesh.Triangles.Add(b);
                    mesh.Triangles.Add(a1);
                    if (!last)
                    {
                        mesh.Triangles.Add(a1);
                        mesh.Triangles.Add(b);
                        mesh.Triangles.Add(b1);
                    }
                }
            }
        }

        /// <summary>
        /// A timber: a box from <see cref="TurnoutTie.Start"/> to <see cref="TurnoutTie.End"/>.
        /// Its top and sides map the clean wood between the atlas' rail seat
        /// shadows at the stock scale, mirrored every 1.17 m so the grain stays continuous.
        /// </summary>
        internal static void AddTie(MeshData mesh, TurnoutTie tie, TurnoutSpec spec)
        {
            Vector3 c = V(tie.Center), f = V(tie.Forward), u = V(tie.Up), r = V(tie.Right);
            float w = (float)spec.TieWidth / 2, depth = (float)spec.TieDepth;
            int variant = ((tie.Variant % 4) + 4) % 4;
            Vector2 top = TieTopBands[variant], below = TieSideBandsBelow[variant], above = TieSideBandsAbove[variant];
            float start = (float)tie.Start, end = (float)tie.End;
            float chunk = (TieCleanU1 - TieCleanU0) / TieUPerMeter;
            int pieces = Mathf.Max(1, Mathf.CeilToInt((end - start) / chunk - 1e-3f));
            float pieceLength = (end - start) / pieces;
            for (int k = 0; k < pieces; k++)
            {
                float x0 = start + k * pieceLength, x1 = x0 + pieceLength;
                float u0 = TieCleanU0, u1 = TieCleanU0 + pieceLength * TieUPerMeter;
                if (k % 2 == 1)
                {
                    float t = u0;
                    u0 = u1;
                    u1 = t;
                }
                Vector3 p0 = c + r * x0, p1 = c + r * x1;
                // Top (+up), front (-forward), back (+forward).
                Quad(mesh, p0 - f * w, p0 + f * w, p1 + f * w, p1 - f * w, new Vector2(u0, top.x), new Vector2(u0, top.y), new Vector2(u1, top.y), new Vector2(u1, top.x));
                Quad(mesh, p0 - f * w - u * depth, p0 - f * w, p1 - f * w, p1 - f * w - u * depth,
                    new Vector2(u0, below.x), new Vector2(u0, below.y), new Vector2(u1, below.y), new Vector2(u1, below.x));
                Quad(mesh, p1 + f * w - u * depth, p1 + f * w, p0 + f * w, p0 + f * w - u * depth,
                    new Vector2(u1, above.y), new Vector2(u1, above.x), new Vector2(u0, above.x), new Vector2(u0, above.y));
            }
            // End grain.
            Vector3 s = c + r * start, e = c + r * end;
            Quad(mesh, s + f * w - u * depth, s + f * w, s - f * w, s - f * w - u * depth,
                new Vector2(0, top.x), new Vector2(TieEndU, top.x), new Vector2(TieEndU, top.y), new Vector2(0, top.y));
            Quad(mesh, e - f * w - u * depth, e - f * w, e + f * w, e + f * w - u * depth,
                new Vector2(0, top.x), new Vector2(TieEndU, top.x), new Vector2(TieEndU, top.y), new Vector2(0, top.y));
        }

        /// <summary>A fastening block on the tie top beside a rail, sloping away from it.</summary>
        private static void AddAnchor(MeshData mesh, RailAnchor anchor, TurnoutSpec spec)
        {
            Vector3 f = V(anchor.Forward), u = V(anchor.Up), r = V(anchor.Right) * anchor.Side;
            Vector3 baseCenter = V(anchor.Position) - u * (float)spec.TieTop;
            Vector3 topCenter = baseCenter + u * AnchorHeight;
            Vector3 b0 = baseCenter + r * AnchorInner, b1 = baseCenter + r * AnchorOuter;
            Vector3 t0 = topCenter + r * AnchorInner, t1 = topCenter + r * AnchorTopOuter;
            float bl = AnchorHalfLength, tl = AnchorTopHalfLength;
            Vector2 uv00 = AnchorUv.min, uv11 = AnchorUv.max, uv01 = new Vector2(uv00.x, uv11.y), uv10 = new Vector2(uv11.x, uv00.y);
            bool flip = anchor.Side < 0;
            // Top, outer slope, inner face, front and back.
            Quad(mesh, t0 - f * tl, t0 + f * tl, t1 + f * tl, t1 - f * tl, uv00, uv01, uv11, uv10, flip);
            Quad(mesh, t1 - f * tl, t1 + f * tl, b1 + f * bl, b1 - f * bl, uv00, uv01, uv11, uv10, flip);
            Quad(mesh, b0 - f * bl, b0 + f * bl, t0 + f * tl, t0 - f * tl, uv00, uv01, uv11, uv10, flip);
            Quad(mesh, b0 - f * bl, t0 - f * tl, t1 - f * tl, b1 - f * bl, uv00, uv01, uv11, uv10, flip);
            Quad(mesh, b1 + f * bl, t1 + f * tl, t0 + f * tl, b0 + f * bl, uv00, uv01, uv11, uv10, flip);
        }

        /// <summary>A quad a-b-c-d, clockwise seen from its front (Unity's winding).</summary>
        private static void Quad(MeshData mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, bool flip = false)
        {
            int i = mesh.Vertices.Count;
            mesh.Vertices.Add(a);
            mesh.Vertices.Add(b);
            mesh.Vertices.Add(c);
            mesh.Vertices.Add(d);
            mesh.Uvs.Add(ua);
            mesh.Uvs.Add(ub);
            mesh.Uvs.Add(uc);
            mesh.Uvs.Add(ud);
            if (!flip)
            {
                mesh.Triangles.Add(i);
                mesh.Triangles.Add(i + 1);
                mesh.Triangles.Add(i + 2);
                mesh.Triangles.Add(i);
                mesh.Triangles.Add(i + 2);
                mesh.Triangles.Add(i + 3);
            }
            else
            {
                mesh.Triangles.Add(i);
                mesh.Triangles.Add(i + 2);
                mesh.Triangles.Add(i + 1);
                mesh.Triangles.Add(i);
                mesh.Triangles.Add(i + 3);
                mesh.Triangles.Add(i + 2);
            }
        }
    }
}
