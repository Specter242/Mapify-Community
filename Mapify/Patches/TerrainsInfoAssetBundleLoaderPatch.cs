// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using DV.TerrainSystem;
using HarmonyLib;
using Mapify.Map;
using UnityEngine;

namespace Mapify.Patches
{
    /// <summary>
    ///     Prevents TerrainsInfoFromAssetBundle's constructor from trying to load vanilla's info AssetBundle.
    /// </summary>
    /// <seealso cref="TerrainsInfoAssetBundleLoader_Constructor_Patch" />
    [HarmonyPatch(typeof(TerrainsInfoAssetBundleLoader), MethodType.Constructor, typeof(string), typeof(Func<IEnumerator, Coroutine>))]
    public static class TerrainsInfoAssetBundleLoader_Constructor_Transpiler
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

            for (int i = 0; i < codes.Count; i++)
                if (codes[i].opcode == OpCodes.Stfld && codes[i].operand.ToString().Contains("assBunInfo"))
                {
                    // Don't set assBunInfo in the constructor since the AssetBundle it tries to load doesn't exist.
                    codes.RemoveRange(i - 12, 13);
                    break;
                }

            return codes.AsEnumerable();
        }
    }

    /// <summary>
    ///     Sets our own TerrainsInfoFromAssetBundle.
    ///     We must create a new one since we transpiled out the original set in the constructor.
    /// </summary>
    /// <seealso cref="TerrainsInfoAssetBundleLoader_Constructor_Transpiler" />
    [HarmonyPatch(typeof(TerrainsInfoAssetBundleLoader), MethodType.Constructor, typeof(string), typeof(Func<IEnumerator, Coroutine>))]
    public static class TerrainsInfoAssetBundleLoader_Constructor_Patch
    {
        private static void Postfix(TerrainsInfoAssetBundleLoader __instance, string worldName)
        {
            TerrainsInfoFromAssetBundle bundle;
            if (Maps.IsDefaultMap)
            {
                // The line we removed in the transpiler
                bundle = (TerrainsInfoFromAssetBundle)AssetBundle.LoadFromFile(Path.Combine(Application.streamingAssetsPath, worldName, "info")).LoadAllAssets()[0];
            }
            else
            {
                // Set our own terrain info
                bundle = ScriptableObject.CreateInstance<TerrainsInfoFromAssetBundle>();
                bundle.terrainSizeInWorld = Maps.LoadedMap.terrainSize;
                bundle.numberOfTerrains = Maps.LoadedMap.terrainCount;
            }

            __instance.assBunInfo = bundle;
        }
    }

    /// <summary>
    ///     Redirects requests to load new terrain to our map installation location.
    /// </summary>
    [HarmonyPatch(typeof(TerrainsInfoAssetBundleLoader), nameof(TerrainsInfoAssetBundleLoader.GetAssetBundleFilePath))]
    public static class TerrainsInfoAssetBundleLoader_GetAssetBundleFilePath_Patch
    {
        private static bool Prefix(TerrainsInfoAssetBundleLoader __instance, Vector2Int coord, ref string __result)
        {
            if (Maps.IsDefaultMap)
                return true;
            __result = Maps.GetMapAsset($"terraindata_{coord.y * __instance.TerrainsPerAxis + coord.x}");
            return false;
        }
    }

    /// <summary>
    ///     Bounded LRU cache for recently unloaded custom-map terrain bundles. Keeping up to
    ///     24 unloaded TerrainData bundles resident avoids 13+ ms main-thread
    ///     TerrainData::AwakeFromLoad hitches and allows TreeRenderer to reuse its cached GPU
    ///     buffers when revisiting tiles.
    /// </summary>
    internal static class TerrainBundleCache
    {
        internal const int MaxCachedBundles = 24;
        private static readonly Dictionary<TerrainInfoLoadWrapper, TerrainData> KnownData = new Dictionary<TerrainInfoLoadWrapper, TerrainData>();
        private static readonly Dictionary<TerrainInfoLoadWrapper, int> Stashed = new Dictionary<TerrainInfoLoadWrapper, int>();
        private static int stamp;

        internal static void RecordLoaded(TerrainInfoLoadWrapper wrapper, TerrainData data)
        {
            if (wrapper == null || data == null || Maps.IsDefaultMap || Maps.LoadedMap == null)
                return;
            KnownData[wrapper] = data;
            Stashed.Remove(wrapper);
        }

        internal static bool TryStash(TerrainInfoLoadWrapper wrapper)
        {
            if (wrapper == null || Maps.IsDefaultMap || Maps.LoadedMap == null)
                return false;
            if (wrapper.loadCoro != null || wrapper.request == null || wrapper.request.assetBundle == null)
                return false;
            if (!KnownData.TryGetValue(wrapper, out TerrainData td) || td == null)
                return false;

            Stashed[wrapper] = ++stamp;
            EvictIfNeeded();
            return true;
        }

        internal static bool TryDeliverCached(TerrainInfoLoadWrapper wrapper)
        {
            if (wrapper == null || Maps.IsDefaultMap || Maps.LoadedMap == null)
                return false;
            if (!Stashed.Remove(wrapper))
                return false;
            if (wrapper.request == null || wrapper.request.assetBundle == null ||
                !KnownData.TryGetValue(wrapper, out TerrainData td) || td == null)
            {
                KnownData.Remove(wrapper);
                return false;
            }

            wrapper.IsCancelled = false;
            if (wrapper.loadCoro == null)
                wrapper.loadCoro = wrapper._StartCoroutine(DeliverNextFrame(wrapper, td));
            return true;
        }

        private static IEnumerator DeliverNextFrame(TerrainInfoLoadWrapper wrapper, TerrainData td)
        {
            // GridCell.Load subscribes to LoadingFinished after loader.Load returns, so
            // wait one frame before delivering the cached TerrainInfo.
            yield return null;
            wrapper.loadCoro = null;
            if (wrapper.IsCancelled)
            {
                wrapper.IsCancelled = false;
                if (wrapper.request != null && wrapper.request.assetBundle != null && td != null)
                {
                    Stashed[wrapper] = ++stamp;
                    EvictIfNeeded();
                }
                else
                {
                    KnownData.Remove(wrapper);
                }
                yield break;
            }
            wrapper.IsCancelled = false;
            wrapper.LoadingFinished?.Invoke(new TerrainInfo { terrainData = td });
        }

        private static void EvictIfNeeded()
        {
            while (Stashed.Count > MaxCachedBundles)
            {
                TerrainInfoLoadWrapper oldest = null;
                int oldestStamp = int.MaxValue;
                foreach (KeyValuePair<TerrainInfoLoadWrapper, int> pair in Stashed)
                {
                    if (pair.Value < oldestStamp)
                    {
                        oldestStamp = pair.Value;
                        oldest = pair.Key;
                    }
                }
                if (oldest == null)
                    break;
                Stashed.Remove(oldest);
                KnownData.Remove(oldest);
                if (oldest.request != null)
                {
                    if (oldest.request.assetBundle != null)
                        oldest.request.assetBundle.Unload(true);
                    oldest.request = null;
                    oldest.loadCoro = null;
                    oldest.IsCancelled = false;
                }
            }
        }

        internal static void Clear()
        {
            foreach (TerrainInfoLoadWrapper wrapper in Stashed.Keys)
            {
                if (wrapper?.request != null)
                {
                    if (wrapper.request.assetBundle != null)
                        wrapper.request.assetBundle.Unload(true);
                    wrapper.request = null;
                    wrapper.loadCoro = null;
                    wrapper.IsCancelled = false;
                }
            }
            Stashed.Clear();
            KnownData.Clear();
            stamp = 0;
        }
    }

    [HarmonyPatch(typeof(TerrainGrid.GridCell), nameof(TerrainGrid.GridCell.OnLoadingFinished))]
    public static class TerrainGrid_GridCell_OnLoadingFinished_Patch
    {
        private static void Postfix(TerrainGrid.GridCell __instance, TerrainInfo info)
        {
            TerrainBundleCache.RecordLoaded(__instance.wrapper, info.terrainData);
        }
    }

    [HarmonyPatch(typeof(TerrainInfoLoadWrapper), nameof(TerrainInfoLoadWrapper.Load))]
    public static class TerrainInfoLoadWrapper_Load_Patch
    {
        private static bool Prefix(TerrainInfoLoadWrapper __instance)
        {
            return !TerrainBundleCache.TryDeliverCached(__instance);
        }
    }

    [HarmonyPatch(typeof(TerrainInfoLoadWrapper), nameof(TerrainInfoLoadWrapper.Unload))]
    public static class TerrainInfoLoadWrapper_Unload_Patch
    {
        private static bool Prefix(TerrainInfoLoadWrapper __instance)
        {
            return !TerrainBundleCache.TryStash(__instance);
        }
    }
}
