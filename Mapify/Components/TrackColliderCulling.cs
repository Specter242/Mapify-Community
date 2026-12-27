using System.Collections.Generic;
using DV.Utils;
using UnityEngine;

namespace Mapify.Components
{
    /// <summary>
    /// Distance-culls procedural <see cref="RailTrack"/> "COLLIDERS" children far from the
    /// player and any moving or derailed train cars. On large custom maps (60+ km of track),
    /// RailTrack generates ~19,000 BoxColliders under OriginShiftParent that are only needed
    /// for nearby walking/raycasts/derailments, yet PhysX re-syncs every active collider on
    /// every floating-origin shift (~9.5 ms spike in Physics.SyncTransforms).
    /// </summary>
    internal sealed class TrackColliderCulling : MonoBehaviour
    {
        private const float PollSeconds = 0.5f;
        private const float EnableDistance = 600f;
        private const float DisableDistance = 800f;
        private const float CarEnableDistance = 250f;
        private const float TeleportJumpSq = 400f * 400f;
        private const int MaxDisablesPerTick = 32;
        private const int MaxEnablesPerTick = 32;

        private struct Entry
        {
            public GameObject Go;
            public float Cx, Cz;   // TrackRootParent-local XZ center (invariant across origin shifts)
            public float Radius;   // horizontal bounding radius
            public bool Active;
        }

        private Entry[] entries;
        private readonly List<Vector2> carPoints = new List<Vector2>(32);
        private float nextPoll;
        private bool built;
        private bool hasLastEye;
        private Vector2 lastEyeLocal;

        private void OnEnable()
        {
            WorldStreamingInit.LoadingFinished += OnWorldLoaded;
            if (WorldStreamingInit.IsLoaded)
                BuildIndex();
        }

        private void OnDisable()
        {
            WorldStreamingInit.LoadingFinished -= OnWorldLoaded;
        }

        private void OnWorldLoaded()
        {
            WorldStreamingInit.LoadingFinished -= OnWorldLoaded;
            BuildIndex();
            UpdateCulling(immediateAll: true);
        }

        private void BuildIndex()
        {
            if (built) return;
            built = true;

            Transform root = transform;
            RailTrack[] tracks = root.GetComponentsInChildren<RailTrack>(true);
            var list = new List<Entry>(tracks.Length);
            int totalColliders = 0;

            for (int i = 0; i < tracks.Length; i++)
            {
                RailTrack rt = tracks[i];
                if (rt == null) continue;
                Transform col = rt.transform.Find("COLLIDERS");
                if (col == null) continue;

                int childCount = col.childCount;
                if (childCount == 0) continue;
                totalColliders += childCount;

                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
                for (int c = 0; c < childCount; c++)
                {
                    Vector3 p = root.InverseTransformPoint(col.GetChild(c).position);
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.z < minZ) minZ = p.z;
                    if (p.z > maxZ) maxZ = p.z;
                }
                float cx = 0.5f * (minX + maxX);
                float cz = 0.5f * (minZ + maxZ);
                float dx = maxX - cx;
                float dz = maxZ - cz;
                // Add a 20 m pad for individual collider box half-lengths.
                float radius = Mathf.Sqrt(dx * dx + dz * dz) + 20f;

                list.Add(new Entry
                {
                    Go = col.gameObject,
                    Cx = cx,
                    Cz = cz,
                    Radius = radius,
                    Active = col.gameObject.activeSelf,
                });
            }

            entries = list.ToArray();
            Mapify.LogInfo($"TrackColliderCulling: indexed {entries.Length} track collider groups ({totalColliders} colliders)");
        }

        private void LateUpdate()
        {
            if (!built)
            {
                if (!WorldStreamingInit.IsLoaded) return;
                BuildIndex();
                UpdateCulling(immediateAll: true);
                return;
            }
            if (entries == null || entries.Length == 0) return;
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + PollSeconds;
            UpdateCulling(immediateAll: false);
        }

        private void UpdateCulling(bool immediateAll)
        {
            if (entries == null || entries.Length == 0) return;

            Transform eyeTransform = PlayerManager.ActiveCamera != null
                ? PlayerManager.ActiveCamera.transform
                : PlayerManager.PlayerTransform;
            if (eyeTransform == null) return;

            Vector3 rootPos = transform.position;
            Vector3 eyePos = eyeTransform.position;
            float eyeX = eyePos.x - rootPos.x;
            float eyeZ = eyePos.z - rootPos.z;
            var eyeLocal = new Vector2(eyeX, eyeZ);

            bool teleported = !hasLastEye || (eyeLocal - lastEyeLocal).sqrMagnitude > TeleportJumpSq;
            hasLastEye = true;
            lastEyeLocal = eyeLocal;

            // Keep colliders active beneath any moving or derailed train car anywhere on the map.
            carPoints.Clear();
            CarSpawner spawner = SingletonBehaviour<CarSpawner>.Instance;
            if (spawner != null && spawner.AllCars != null)
            {
                List<TrainCar> cars = spawner.AllCars;
                for (int i = 0; i < cars.Count; i++)
                {
                    TrainCar car = cars[i];
                    if (car == null) continue;
                    if (!car.derailed && car.isStationary) continue;
                    Vector3 cp = car.transform.position;
                    carPoints.Add(new Vector2(cp.x - rootPos.x, cp.z - rootPos.z));
                }
            }

            int enablesLeft = (immediateAll || teleported) ? int.MaxValue : MaxEnablesPerTick;
            int disablesLeft = immediateAll ? int.MaxValue : MaxDisablesPerTick;
            int carCount = carPoints.Count;

            for (int i = 0; i < entries.Length; i++)
            {
                GameObject go = entries[i].Go;
                if (go == null) continue;

                float dx = eyeX - entries[i].Cx;
                float dz = eyeZ - entries[i].Cz;
                float distSq = dx * dx + dz * dz;
                float r = entries[i].Radius;

                bool wantActive;
                if (entries[i].Active)
                {
                    float thr = DisableDistance + r;
                    wantActive = distSq <= thr * thr;
                }
                else
                {
                    float thr = EnableDistance + r;
                    wantActive = distSq <= thr * thr;
                }

                if (!wantActive && carCount > 0)
                {
                    float carThr = CarEnableDistance + r;
                    float carThrSq = carThr * carThr;
                    for (int c = 0; c < carCount; c++)
                    {
                        float cdx = carPoints[c].x - entries[i].Cx;
                        float cdz = carPoints[c].y - entries[i].Cz;
                        if (cdx * cdx + cdz * cdz <= carThrSq)
                        {
                            wantActive = true;
                            break;
                        }
                    }
                }

                if (wantActive == entries[i].Active) continue;
                if (wantActive)
                {
                    if (enablesLeft <= 0) continue;
                    enablesLeft--;
                    go.SetActive(true);
                    entries[i].Active = true;
                }
                else
                {
                    if (disablesLeft <= 0) continue;
                    disablesLeft--;
                    go.SetActive(false);
                    entries[i].Active = false;
                }
            }
        }
    }
}
