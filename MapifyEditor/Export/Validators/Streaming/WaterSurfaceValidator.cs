#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Mapify.Editor.Utils;
using UnityEngine;

namespace Mapify.Editor.Validators
{
    public class WaterSurfaceValidator : Validator
    {
        protected override IEnumerator<Result> Validate(Scenes scenes)
        {
            foreach (WaterSurface surface in scenes.terrainScene.GetAllComponents<WaterSurface>())
                yield return Result.Error($"Water surfaces belong in the {scenes.streamingScene.name} or {scenes.gameContentScene.name} scene, not {scenes.terrainScene.name}", surface.gameObject);

            IEnumerable<WaterSurface> surfaces = scenes.streamingScene.GetAllComponents<WaterSurface>()
                .Concat(scenes.gameContentScene.GetAllComponents<WaterSurface>());
            foreach (WaterSurface surface in surfaces)
            {
                MeshFilter filter = surface.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                    yield return Result.Error("A water surface needs a MeshFilter with a mesh", surface.gameObject);
                if (surface.GetComponentInChildren<Collider>() != null)
                    yield return Result.Warning("Water surfaces are visual only; a collider here blocks raycasts such as teleporting", surface.gameObject);
            }
        }
    }
}
#endif
