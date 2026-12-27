// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Mapify.Editor;
using Mapify.Editor.Utils;
using UnityEngine;

namespace Mapify.SceneInitializers.Vanilla.Streaming
{
    public class StreamerCopier : AssetCopier
    {
        private static readonly VanillaAsset[] RequiredAssets =
        {
            VanillaAsset.TurntablePit,
            VanillaAsset.TurntableControlShed,
            VanillaAsset.WoodLogFence10,
            VanillaAsset.HayBale,
            VanillaAsset.StoreMesh,
            VanillaAsset.BallastLodMaterial,
        };

        // Vanilla Far__* tiles known to hold every template in RequiredAssets.
        // MapLifeCycle probes these first so harvesting stops after 4 scenes instead of scanning
        // hundreds of empty tiles; every remaining Far__* tile stays in the list as a fallback.
        internal static readonly HashSet<string> PreferredHarvestScenes = new HashSet<string>
        {
            "Far__x1_z1",   // BallastLodMaterial
            "Far__x1_z5",   // StoreMesh
            "Far__x1_z13",  // TurntablePit, TurntableControlShed
            "Far__x5_z6",   // HayBale, WoodLogFence10
        };

        internal static bool AllAssetsHarvested()
        {
            for (int i = 0; i < RequiredAssets.Length; i++)
                if (!HasTemplate(RequiredAssets[i]))
                    return false;
            return true;
        }

        private static GameObject SceneryRoot(MeshFilter filter)
        {
            // Donor roots are inactive during harvest. Include them when finding the LOD group.
            for (Transform node = filter.transform; node != null; node = node.parent)
                if (node.GetComponent<LODGroup>() != null)
                    return node.gameObject;
            return filter.gameObject;
        }

        protected override IEnumerator<(VanillaAsset, GameObject)> ToSave(GameObject gameObject)
        {
            foreach (MeshFilter filter in gameObject.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null) continue;
                switch (mesh.name)
                {
                    case "TurntablePit": {
                        Transform parent = Object.Instantiate(filter.transform.parent.gameObject).transform;
                        parent.gameObject.SetActive(false);
                        Object.Destroy(parent.FindChildByName("TurntableControlHouse").gameObject);
                        Object.Destroy(parent.FindChildByName("TurntableControlHouse_LOD1").gameObject);
                        Object.Destroy(parent.FindChildByName("TurntableControlHouse_ShadowCaster").gameObject);
                        foreach (Transform t in parent)
                            t.localPosition = Vector3.zero;
                        yield return (VanillaAsset.TurntablePit, parent.gameObject);
                        break;
                    }
                    case "TurntableControlHouse":
                    {
                        var shedVisual = filter.transform.parent.gameObject;
                        var shedCopy = Object.Instantiate(shedVisual);
                        shedCopy.SetActive(false);
                        Object.Destroy(shedCopy.FindChildByName("TurntablePit"));
                        Object.Destroy(shedCopy.FindChildByName("TurntablePit_LOD1"));
                        Object.Destroy(shedCopy.FindChildByName("TurntablePit_ShadowCaster"));

                        var shedCollider = shedVisual.transform.parent.GetComponentsInChildren<MeshCollider>()
                            .First(collider => collider.sharedMesh == mesh);
                        Object.Instantiate(shedCollider.gameObject, shedCopy.transform, false);

                        foreach (Transform t in shedCopy.transform)
                            t.localPosition = Vector3.zero;

                        yield return (VanillaAsset.TurntableControlShed, shedCopy);
                        break;
                    }
                    case "WoodLogFence_x10_LOD0":
                        yield return (VanillaAsset.WoodLogFence10, SceneryRoot(filter));
                        break;
                    case "HayBale_LOD0":
                        yield return (VanillaAsset.HayBale, SceneryRoot(filter));
                        break;
                    case "ItemShop":
                        yield return (VanillaAsset.StoreMesh, filter.transform.parent.gameObject);
                        break;
                }
            }

            foreach (Renderer renderer in gameObject.GetComponentsInChildren<Renderer>(true))
            {
                Material material = renderer.sharedMaterial;
                if (material == null) continue;
                switch (material.name)
                {
                    case "BallastLOD":
                        yield return (VanillaAsset.BallastLodMaterial, renderer.gameObject);
                        break;
                }
            }
        }
    }
}
