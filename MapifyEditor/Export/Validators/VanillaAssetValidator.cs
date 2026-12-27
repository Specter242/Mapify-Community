// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
#if UNITY_EDITOR
using System.Collections.Generic;
using Mapify.Editor.Utils;
using UnityEngine;

namespace Mapify.Editor.Validators
{
    public class VanillaAssetValidator : Validator
    {
        protected override IEnumerator<Result> Validate(Scenes scenes)
        {
            var batches = scenes.streamingScene.GetAllComponents<ChunkVanillaScenery>(true);
            if (batches.Length != 0)
            {
                var mapInfo = EditorAssets.FindAsset<MapInfo>();
                if (mapInfo != null)
                    foreach (var batch in batches)
                    {
                        int chunksPerAxis = mapInfo.chunkSize > 0 ? Mathf.CeilToInt(mapInfo.worldSize / mapInfo.chunkSize) : 0;
                        string error = SceneSplitter.SceneryError(batch, chunksPerAxis, mapInfo.chunkSize);
                        if (error != null)
                            yield return Result.Error(error, batch);
                    }
            }

            foreach (var vanillaObject in scenes.streamingScene.GetAllComponents<VanillaObject>())
            {
                if (!vanillaObject.BelongsInGameContent()) continue;

                yield return Result.Error($"The vanilla asset {vanillaObject} needs to be in the {scenes.gameContentScene.name} scene", vanillaObject);
            }
        }
    }
}
#endif
