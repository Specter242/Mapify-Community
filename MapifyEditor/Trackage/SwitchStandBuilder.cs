using System;
using System.Collections.Generic;
using Mapify.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Mapify.Editor
{
    /// <summary>What <see cref="SwitchStandBuilder.Build"/> made, and where Derail Valley's interaction volumes belong.</summary>
    public sealed class SwitchStandParts
    {
        public GameObject Root;
        public SwitchStandVisual Visual;
        /// <summary>Static transform at the lever's pivot, for the stand's lever button (its parent keeps its rotation).</summary>
        public Transform LeverPivot;
        /// <summary>The near renderers (base, spindle, lever): what a highlight outlines.</summary>
        public Renderer[] Renderers;
        /// <summary>The <c>SwitchTrigger</c> capsule (vertical) in the root's space: center, height and radius.</summary>
        public Vector3 TriggerCenter;
        public float TriggerHeight, TriggerRadius;
        /// <summary>The lever button's box in the root's space: the lever's whole throw.</summary>
        public Vector3 ButtonCenter, ButtonSize;
        public int Triangles;
    }

    /// <summary>
    /// Builds American switch stands (<see cref="SwitchStandModel"/>): a harp
    /// stand or a ground throw beside the switch points, on the head-block ties,
    /// with its head rod. Every stand of a kind shares its meshes, and all stands
    /// share one material with a small palette texture, so the game can draw them
    /// instanced. The stand's frame has x away from the track, y up and z along
    /// the track toward the frog (turned 180° for a stand on the left).
    /// </summary>
    public static class SwitchStandBuilder
    {
        private const int CellPixels = 4;
        /// <summary>Lamp lens glow, times the palette's emission color.</summary>
        private const float LensEmission = 0.9f;

        // LOD0 (everything) down to this screen height, then the spindle (targets and lamp) alone, then nothing.
        private static readonly float[] HighStandLod = { 0.025f, 0.004f };
        private static readonly float[] GroundThrowLod = { 0.017f, 0.005f };

        private sealed class KindMeshes
        {
            public SwitchStandModel Model;
            public Mesh Base, Spindle, Lever, Rod, Tie;
            public int TieTriangles;
            public bool Alive => Base && Spindle && Lever && Rod && Tie;
        }

        private static readonly Dictionary<SwitchStandKind, KindMeshes> meshes = new Dictionary<SwitchStandKind, KindMeshes>();
        private static readonly Dictionary<int, Material> materials = new Dictionary<int, Material>();
        private static Texture2D albedo, mask, emission;

        public static SwitchStandKind Kind(SwitchStandStyle style)
        {
            switch (style)
            {
                case SwitchStandStyle.HighStand: return SwitchStandKind.HighStand;
                case SwitchStandStyle.GroundThrow: return SwitchStandKind.GroundThrow;
                default: throw new ArgumentOutOfRangeException(nameof(style), style, "Derail Valley's own stand is not built here");
            }
        }

        internal static Vector3 V(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        /// <summary>The spindle's distance from the track centerline.</summary>
        public static float Across(SwitchStandStyle style) => (float)Model(Kind(style)).Across;

        /// <summary>The stand's origin: its spindle at rail-top height, 1.5 m along the joint tangent and <see cref="Across"/> beside it.</summary>
        public static Vector3 StandPoint(SwitchStandStyle style, Vector3 joint, Vector3 along, bool standOnRight)
        {
            Vector3 flat = Flat(along);
            Vector3 right = Vector3.Cross(Vector3.up, flat);
            return joint + along.normalized * (float)SwitchStandModel.StandAlong + right * ((standOnRight ? 1f : -1f) * Across(style));
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-12f ? v.normalized : Vector3.forward;
        }

        /// <summary>
        /// The stands' shared material: a copy of <paramref name="template"/> (Derail
        /// Valley's stand material, or any Standard material) with the stand palette
        /// as its albedo, metallic-smoothness and emission maps. One per template.
        /// </summary>
        public static Material CreateMaterial(Material template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            int key = template.GetInstanceID();
            if (materials.TryGetValue(key, out Material cached) && cached) return cached;
            EnsureTextures();
            var material = new Material(template) { name = "Mapify switch stand" };
            material.mainTexture = albedo;
            material.color = Color.white;
            material.SetTexture("_MetallicGlossMap", mask);
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetFloat("_GlossMapScale", 1f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.SetTexture("_OcclusionMap", null);
            material.SetTexture("_BumpMap", null);
            material.DisableKeyword("_NORMALMAP");
            material.SetTexture("_EmissionMap", emission);
            material.SetColor("_EmissionColor", Color.white * LensEmission);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.enableInstancing = true;
            materials[key] = material;
            return material;
        }

        private static void EnsureTextures()
        {
            if (albedo && mask && emission) return;
            int size = StandPalette.Columns * CellPixels;
            albedo = NewTexture("Mapify switch stand albedo", size, false);
            mask = NewTexture("Mapify switch stand metallic", size, true);
            emission = NewTexture("Mapify switch stand emission", size, false);
            for (int c = 0; c < StandPalette.Cells; c++)
            {
                StandPalette.Entry e = StandPalette.Of((StandColor)c);
                int x0 = c % StandPalette.Columns * CellPixels, y0 = c / StandPalette.Columns * CellPixels;
                for (int y = y0; y < y0 + CellPixels; y++)
                for (int x = x0; x < x0 + CellPixels; x++)
                {
                    albedo.SetPixel(x, y, new Color((float)e.R, (float)e.G, (float)e.B, 1f));
                    mask.SetPixel(x, y, new Color((float)e.Metallic, 1f, 0f, (float)e.Smoothness));
                    emission.SetPixel(x, y, new Color((float)e.ER, (float)e.EG, (float)e.EB, 1f));
                }
            }
            albedo.Apply(false, true);
            mask.Apply(false, true);
            emission.Apply(false, true);
        }

        private static Texture2D NewTexture(string name, int size, bool linear)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, linear)
            {
                name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            var clear = new Color[size * size];
            for (int i = 0; i < clear.Length; i++) clear[i] = linear ? new Color(0f, 1f, 0f, 0.3f) : Color.black;
            texture.SetPixels(clear);
            return texture;
        }

        internal static SwitchStandModel Model(SwitchStandKind kind) => Meshes(kind).Model;

        private static KindMeshes Meshes(SwitchStandKind kind)
        {
            if (meshes.TryGetValue(kind, out KindMeshes cached) && cached.Alive) return cached;
            SwitchStandModel model = SwitchStandModel.Create(kind);
            var made = new KindMeshes
            {
                Model = model,
                Base = ToMesh(model.Base, $"{kind} base"),
                Spindle = ToMesh(model.Spindle, $"{kind} spindle"),
                Lever = ToMesh(model.Lever, $"{kind} lever"),
                Rod = ToMesh(model.Rod, $"{kind} rod"),
                Tie = TieMesh(model, kind),
            };
            made.TieTriangles = made.Tie.triangles.Length / 3;
            meshes[kind] = made;
            return made;
        }

        private static Mesh ToMesh(StandMesh source, string name)
        {
            var vertices = new List<Vector3>(source.Positions.Count);
            var normals = new List<Vector3>(source.Positions.Count);
            var uvs = new List<Vector2>(source.Positions.Count);
            for (int i = 0; i < source.Positions.Count; i++)
            {
                vertices.Add(V(source.Positions[i]));
                normals.Add(V(source.Normals[i]));
                StandPalette.CellCenter(source.Colors[i], out double u, out double v);
                uvs.Add(new Vector2((float)u, (float)v));
            }
            var mesh = new Mesh { name = "Mapify switch stand " + name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(source.Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The extension of the stock junction's tie at 1.125 m under the stand,
        /// matching its long tie at 1.875 m (stock junctions only: a procedural
        /// turnout extends both head-block ties itself).
        /// </summary>
        private static Mesh TieMesh(SwitchStandModel model, SwitchStandKind kind)
        {
            var data = new TurnoutBuilder.MeshData();
            // It starts inside the stock tie (which ends 1.21 to 1.26 m out), a little narrower and lower so no faces coincide.
            var tie = new TurnoutTie
            {
                Center = new Vec3(0, SwitchStandModel.TieTop - 0.003, 0), Forward = new Vec3(0, 0, 1), Up = Vec3.Up, Right = new Vec3(1, 0, 0),
                Start = SwitchStandModel.StockTieEnd - model.Across, End = SwitchStandModel.StockHeadBlockTieEnd - model.Across, Variant = 1,
            };
            TurnoutBuilder.AddTie(data, tie, new TurnoutSpec { TieWidth = SwitchStandModel.TieWidth - 0.008, TieDepth = SwitchStandModel.TieDepth - 0.01 });
            var mesh = new Mesh { name = $"Mapify switch stand {kind} head-block tie" };
            mesh.SetVertices(data.Vertices);
            mesh.SetUVs(0, data.Uvs);
            mesh.SetTriangles(data.Triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a stand beside the switch whose points start at <paramref name="joint"/>
        /// and run along <paramref name="along"/> (the joint tangent), on the right
        /// of the track or its left. <paramref name="material"/> comes from
        /// <see cref="CreateMaterial"/>. With <paramref name="tieMaterial"/>, the
        /// stock junction's second head-block tie is extended under the stand.
        /// </summary>
        public static SwitchStandParts Build(SwitchStandStyle style, Vector3 joint, Vector3 along, bool standOnRight,
            Material material, Material tieMaterial, Transform parent, string name = "[switch stand]")
        {
            SwitchStandKind kind = Kind(style);
            KindMeshes km = Meshes(kind);
            SwitchStandModel model = km.Model;
            bool left = !standOnRight;
            float mirror = left ? -1f : 1f;
            Vector3 flat = Flat(along);

            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(StandPoint(style, joint, along, standOnRight), Quaternion.LookRotation(flat * mirror, Vector3.up));
            var parts = new SwitchStandParts { Root = root };

            Renderer baseRenderer = Part(root.transform, "base", km.Base, material, ShadowCastingMode.On, Vector3.zero);
            Renderer spindleRenderer = Part(root.transform, "spindle", km.Spindle, material, ShadowCastingMode.On, Vector3.zero);
            var pivot = new GameObject("lever pivot").transform;
            pivot.SetParent(root.transform, false);
            pivot.localPosition = V(SwitchStandPoses.Mirror(model.LeverPivot, left));
            Renderer leverRenderer = Part(pivot, "lever", km.Lever, material, ShadowCastingMode.On, Vector3.zero);
            var rodRest = new Vector3(0f, 0f, (float)(SwitchStandModel.RodAlong - SwitchStandModel.StandAlong) * mirror);
            Renderer rodRenderer = Part(root.transform, "head rod", km.Rod, material, ShadowCastingMode.Off, rodRest);
            Renderer tieRenderer = null;
            if (tieMaterial)
                tieRenderer = Part(root.transform, "head-block tie", km.Tie, tieMaterial, ShadowCastingMode.On,
                    new Vector3(0f, 0f, (float)(SwitchStandModel.HeadBlockTie0 - SwitchStandModel.StandAlong) * mirror));

            var visual = root.AddComponent<SwitchStandVisual>();
            visual.style = style;
            visual.left = left;
            visual.spindle = spindleRenderer.transform;
            visual.lever = leverRenderer.transform;
            visual.rod = rodRenderer.transform;
            visual.rodRest = rodRest;
            visual.SetState(false, 0f, true);

            float[] heights = kind == SwitchStandKind.HighStand ? HighStandLod : GroundThrowLod;
            var near = new List<Renderer> { baseRenderer, spindleRenderer, leverRenderer, rodRenderer };
            if (tieRenderer) near.Add(tieRenderer);
            var lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[] { new LOD(heights[0], near.ToArray()), new LOD(heights[1], new[] { spindleRenderer }) });
            lodGroup.size = (float)model.LodSize;
            lodGroup.localReferencePoint = new Vector3(0f, (float)(model.Height + SwitchStandModel.TieTop) / 2f, 0f);

            SwitchStandPoses.ButtonBox(model, out Vec3 center, out Vec3 size);
            parts.Visual = visual;
            parts.LeverPivot = pivot;
            parts.Renderers = new[] { baseRenderer, spindleRenderer, leverRenderer };
            parts.TriggerCenter = new Vector3(0f, (float)(model.TriggerBottom + model.TriggerTop) / 2f, 0f);
            parts.TriggerHeight = (float)(model.TriggerTop - model.TriggerBottom);
            parts.TriggerRadius = (float)model.TriggerRadius;
            parts.ButtonCenter = V(SwitchStandPoses.Mirror(center, left));
            parts.ButtonSize = V(size);
            parts.Triangles = model.Triangles + (tieRenderer ? km.TieTriangles : 0);
            return parts;
        }

        private static Renderer Part(Transform parent, string name, Mesh mesh, Material material, ShadowCastingMode shadows, Vector3 localPosition)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows;
            return renderer;
        }
    }
}
