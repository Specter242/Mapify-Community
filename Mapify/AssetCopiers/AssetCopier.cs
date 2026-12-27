// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using DV.Utils;
using HarmonyLib;
using Mapify.Core;
using Mapify.Editor;
using Mapify.Utils;
using Mapify.Patches;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mapify
{
    public abstract class AssetCopier
    {
        private static readonly TemplateRegistry<VanillaAsset, GameObject> prefabs = new TemplateRegistry<VanillaAsset, GameObject>();
        private static readonly Dictionary<VanillaAsset, GameObject> colliderFreePrefabs = new Dictionary<VanillaAsset, GameObject>();

        public static IEnumerable<VanillaAsset> InstantiatableAssets => prefabs.Keys;

        public static GameObject Instantiate(VanillaAsset asset, bool active = true, bool originShift = true)
        {
            if (Mapify.Settings != null && Mapify.Settings.VerboseLogging)
                Mapify.LogDebug("Instantiating asset: " + asset);

            var gameObject = GameObject.Instantiate(prefabs[asset], originShift ? WorldMover.OriginShiftParent : null);
            gameObject.SetActive(active);
            return gameObject;
        }

        internal static GameObject InstantiateWithoutColliders(VanillaAsset asset, bool active = true, bool originShift = true)
        {
            if (!colliderFreePrefabs.TryGetValue(asset, out GameObject template) || template == null)
            {
                template = CopySharedAsset(prefabs[asset]);
                foreach (Collider col in template.GetComponentsInChildren<Collider>(true))
                    Object.DestroyImmediate(col);
                colliderFreePrefabs[asset] = template;
            }
            var gameObject = GameObject.Instantiate(template, originShift ? WorldMover.OriginShiftParent : null);
            gameObject.SetActive(active);
            return gameObject;
        }

        internal static bool HasTemplate(VanillaAsset asset) => prefabs.Contains(asset) && prefabs[asset] != null;

        internal static GameObject RegisterSharedTemplate(VanillaAsset asset, GameObject source, Transform session)
        {
            return prefabs.Register(asset, source, true, prefab => CopySharedAsset(prefab, session));
        }

        public static void Cleanup()
        {
            // These inactive templates never ran their initialization callbacks.
            // Destroy synchronously while their lifecycle gates are closed.
            // Templates belonging to no scene are never destroyed: a shared asset
            // destroyed here stays unresolvable while its serialized file is loaded.
            bool alreadySuppressed = MonoBehaviourDisablerPatch.IsActive;
            if (!alreadySuppressed) MonoBehaviourDisablerPatch.DisableAll();
            try
            {
                foreach (GameObject stripped in colliderFreePrefabs.Values)
                {
                    if (stripped != null)
                        Object.DestroyImmediate(stripped);
                }
                colliderFreePrefabs.Clear();
                foreach (Exception error in prefabs.Clear(go => go != null && go.scene.IsValid(), Object.DestroyImmediate))
                    Mapify.LogException("Failed to destroy a vanilla template", error);
            }
            finally
            {
                if (!alreadySuppressed) MonoBehaviourDisablerPatch.EnableAll();
            }
        }

        /// <summary>
        ///     Copies a shared asset under an inactive holder, so no lifecycle callback runs on the
        ///     copy and the asset itself keeps its state for later scene loads.
        /// </summary>
        private static GameObject CopySharedAsset(GameObject asset, Transform session = null)
        {
            var holder = new GameObject("[Mapify template holder]");
            holder.SetActive(false);
            if (session != null) holder.transform.SetParent(session, false);
            try
            {
                GameObject copy = Object.Instantiate(asset, holder.transform, false);
                copy.name = asset.name;
                copy.SetActive(false);
                copy.transform.SetParent(null, false);
                return copy;
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }

        protected abstract IEnumerator<(VanillaAsset, GameObject)> ToSave(GameObject gameObject);

        public AsyncOperation CopyAssets(Scene scene)
        {
            if (!MonoBehaviourDisablerPatch.IsActive)
                throw new InvalidOperationException("Vanilla templates must be harvested with lifecycle gates closed");
            if (!scene.isLoaded)
                throw new InvalidOperationException($"Tried to copy vanilla assets from {scene.name} but it isn't loaded!");

            Mapify.LogDebugExtreme($"Copying default assets from vanilla scene {scene.name}");

            GameObject[] rootObjects = scene.GetRootGameObjects();
            foreach (GameObject rootObject in rootObjects)
            {
                rootObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(rootObject, SceneManager.GetActiveScene());

                IEnumerator<(VanillaAsset, GameObject)> enumerator = ToSave(rootObject);
                while (enumerator.MoveNext())
                {
                    (VanillaAsset vanillaAsset, GameObject gameObject) = enumerator.Current;
                    if (gameObject == null)
                    {
                        Mapify.LogError($"Failed to find game object for {vanillaAsset}! This MUST be fixed!");
                        continue;
                    }

                    // A scene object can reference a prefab asset outside the scene
                    // (e.g. the turntable sound). Register a copy of such an asset.
                    GameObject template = prefabs.Register(vanillaAsset, gameObject, !gameObject.scene.IsValid(), asset => CopySharedAsset(asset));
                    if (template == null) continue;
                    if (this is global::Mapify.SceneInitializers.Vanilla.Streaming.StreamerCopier)
                        Mapify.LogDebug($"Vanilla harvest: found {vanillaAsset} in {scene.name}");
                    foreach (__SingletonBehaviourBase behaviour in template.GetComponentsInChildren<__SingletonBehaviourBase>(true))
                        SingletonRegistration.Release(behaviour);
                    template.SetActive(false);
                    template.transform.SetParent(null);
                    template.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    TemplateSanitizer.Strip(template);
                }

                if (!prefabs.IsTemplate(rootObject))
                    Object.Destroy(rootObject);
            }

            Mapify.LogDebugExtreme($"Unloading vanilla scene {scene.name}");
            return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
