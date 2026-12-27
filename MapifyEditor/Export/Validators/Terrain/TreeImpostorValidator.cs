#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Mapify.Editor.Utils;
using UnityEngine;

namespace Mapify.Editor.Validators
{
    /// <summary>
    /// Checks terrain tree prototypes that Mapify's TreeRenderer draws: an LODGroup
    /// with three or more levels whose first two have mesh renderers with
    /// instancing-enabled materials, and an impostor material using Mapify/TreeImpostor.
    /// Terrains mixing TreeImpostor and plain prototypes lose the plain ones.
    /// </summary>
    public class TreeImpostorValidator : Validator
    {
        protected override IEnumerator<Result> Validate(Scenes scenes)
        {
            var checkedPrefabs = new HashSet<GameObject>();
            foreach (Terrain terrain in scenes.terrainScene.GetAllComponents<Terrain>())
            {
                TerrainData data = terrain.terrainData;
                if (data == null) continue;
                TreePrototype[] prototypes = data.treePrototypes;
                bool anyImpostor = prototypes.Any(p => p.prefab != null && p.prefab.GetComponent<TreeImpostor>() != null);
                if (!anyImpostor) continue;
                if (prototypes.Length > TreeRenderer.MaxPrototypes)
                    yield return Result.Error($"{data.name}: Mapify draws at most {TreeRenderer.MaxPrototypes} tree prototypes per terrain", terrain);
                foreach (TreePrototype prototype in prototypes)
                {
                    GameObject prefab = prototype.prefab;
                    if (prefab == null || prefab.GetComponent<TreeImpostor>() == null)
                    {
                        yield return Result.Warning($"{data.name}: tree prototype '{prefab?.name}' has no TreeImpostor; Mapify will not draw it on this terrain", terrain);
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
            TreeImpostor impostor = prefab.GetComponent<TreeImpostor>();
            if (impostor.material == null || impostor.material.shader == null || impostor.material.shader.name != TreeRenderer.ImpostorShaderName)
                yield return Result.Error($"Tree '{prefab.name}': the TreeImpostor material must use the {TreeRenderer.ImpostorShaderName} shader", prefab);
            if (!(impostor.width > 0) || !(impostor.height > 0))
                yield return Result.Error($"Tree '{prefab.name}': the impostor needs a positive width and height", prefab);
            LOD[] lods = prefab.GetComponent<LODGroup>().GetLODs();
            if (lods.Length < 3)
            {
                yield return Result.Error($"Tree '{prefab.name}': the LODGroup needs at least three levels (two meshes and the impostor range)", prefab);
                yield break;
            }
            for (int level = 0; level < 2; level++)
            {
                Renderer renderer = lods[level].renderers?.FirstOrDefault(r => r != null);
                MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null)
                {
                    yield return Result.Error($"Tree '{prefab.name}': LOD {level} needs a MeshRenderer with a mesh", prefab);
                    continue;
                }
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null && !material.enableInstancing)
                        yield return Result.Error($"Tree '{prefab.name}': material '{material.name}' needs GPU instancing enabled", prefab);
            }
        }
    }
}
#endif
