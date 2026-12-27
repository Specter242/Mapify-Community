#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Mapify.Editor.Utils;
using UnityEngine;

namespace Mapify.Editor.Validators
{
    /// <summary>
    /// Checks terrain detail prototypes that Mapify's GrassRenderer draws: mesh details
    /// (usePrototypeMesh) whose prefab has a mesh, a material using Mapify/Grass, and a
    /// GrassPrototype with a positive density and draw distance. On a terrain with any
    /// such prototype Mapify turns Unity's detail rendering off, so other detail
    /// prototypes there are not drawn.
    /// </summary>
    public class GrassPrototypeValidator : Validator
    {
        protected override IEnumerator<Result> Validate(Scenes scenes)
        {
            var checkedPrefabs = new HashSet<GameObject>();
            foreach (Terrain terrain in scenes.terrainScene.GetAllComponents<Terrain>())
            {
                TerrainData data = terrain.terrainData;
                if (data == null) continue;
                DetailPrototype[] prototypes = data.detailPrototypes;
                bool anyGrass = prototypes.Any(p => p.usePrototypeMesh && p.prototype != null && p.prototype.GetComponent<GrassPrototype>() != null);
                if (!anyGrass) continue;
                if (prototypes.Length > GrassRenderer.MaxPrototypes)
                    yield return Result.Error($"{data.name}: Mapify draws at most {GrassRenderer.MaxPrototypes} grass prototypes per terrain", terrain);
                foreach (DetailPrototype prototype in prototypes)
                {
                    GameObject prefab = prototype.usePrototypeMesh ? prototype.prototype : null;
                    if (prefab == null || prefab.GetComponent<GrassPrototype>() == null)
                    {
                        yield return Result.Warning($"{data.name}: detail prototype '{prefab?.name ?? prototype.prototypeTexture?.name}' has no GrassPrototype; it is not drawn on this terrain", terrain);
                        continue;
                    }
                    if (!checkedPrefabs.Add(prefab)) continue;
                    foreach (Result result in CheckPrefab(prefab))
                        yield return result;
                }
            }
        }

        private static IEnumerable<Result> CheckPrefab(GameObject prefab)
        {
            GrassPrototype grass = prefab.GetComponent<GrassPrototype>();
            if (!(grass.maxDensity > 0) || !(grass.distance > 0))
                yield return Result.Error($"Grass '{prefab.name}': the GrassPrototype needs a positive maxDensity and distance", prefab);
            if (!(grass.minHeight > 0) || grass.maxHeight < grass.minHeight || !(grass.minWidth > 0) || grass.maxWidth < grass.minWidth)
                yield return Result.Error($"Grass '{prefab.name}': the GrassPrototype's height and width ranges must be positive and ordered", prefab);
            MeshFilter filter = prefab.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                yield return Result.Error($"Grass '{prefab.name}': needs a MeshFilter with a mesh", prefab);
            Material material = prefab.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (material == null || material.shader == null || material.shader.name != GrassRenderer.ShaderName)
                yield return Result.Error($"Grass '{prefab.name}': the MeshRenderer's material must use the {GrassRenderer.ShaderName} shader", prefab);
            else if (material.mainTexture != null)
                yield return Result.Warning($"Grass '{prefab.name}': put the texture in GrassPrototype.texture and leave the material's main texture empty; " +
                                            "Unity's detail database tries to read it whenever a terrain tile loads, and the bundled texture is not readable " +
                                            "(\"Could not read texture data\" for each prototype on each tile)", prefab);
            if (grass.texture == null && (material == null || material.mainTexture == null))
                yield return Result.Error($"Grass '{prefab.name}': GrassPrototype.texture is empty and the material has no texture to draw", prefab);
        }
    }
}
#endif
