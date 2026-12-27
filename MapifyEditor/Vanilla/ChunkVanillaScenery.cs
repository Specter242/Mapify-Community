using System;
using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>A batch of stock scenery placements in one streaming chunk.</summary>
    [DisallowMultipleComponent]
    public sealed class ChunkVanillaScenery : MonoBehaviour
    {
        [Serializable]
        public struct Placement
        {
            public VanillaAsset asset;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
            public bool keepColliders;
        }

        public Placement[] placements = Array.Empty<Placement>();

        [Tooltip("Hide renderers on this object in game once every replacement is available.")]
        public bool hideStandInRenderers = true;

        public static bool IsNativeScenery(VanillaAsset asset)
        {
            switch (asset)
            {
                case VanillaAsset.CliffPiece02:
                case VanillaAsset.CliffOverpaint01:
                case VanillaAsset.CliffOverpaint02:
                case VanillaAsset.Rock02:
                case VanillaAsset.Rock03:
                case VanillaAsset.DeadLog01:
                case VanillaAsset.Stump01:
                case VanillaAsset.MapleBush01:
                case VanillaAsset.WoodLogFence10:
                case VanillaAsset.HayBale:
                    return true;
                default:
                    return false;
            }
        }
    }
}
