// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using Mapify.Editor;
using Mapify.Components;
using Mapify.Editor.Utils;
using Mapify.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.Railway
{
    [SceneSetupPriority(int.MinValue)]
    public class TrackSetup : SceneSetup
    {
        private const string IN_JUNCTION_NAME = "in_junction";
        private static readonly string[] stalkObjectsToDelete = {"ballast", "anchors", "sleepers", "rails_static", "rails_moving"};

        /// <summary>
        /// Distance of the stand from the switch point tips along the track, as on
        /// the stock junction: its base stands on the long tie 1.875 m from the
        /// tips and its rod meets the points 1.63 m from them.
        /// </summary>
        private const float STOCK_STAND_OFFSET = 1.875f;

        private static readonly List<CustomSwitchTurnouts.Request> turnoutRequests = new List<CustomSwitchTurnouts.Request>();

        public override void Run()
        {
            var allTracks = Object.FindObjectsOfType<Track>();
            var nonSwitchTracks = allTracks.Where(t => !t.IsSwitch).ToArray();

            Mapify.LogDebug("Creating RailTracks");
            CreateRailTracks(nonSwitchTracks, false);

            Mapify.LogDebug("Creating Junctions");
            CreateJunctions();

            nonSwitchTracks.SetActive(true);

            Mapify.LogDebug("Connecting tracks");
            ConnectTracks(allTracks);

            var allRailTracks = Object.FindObjectsOfType<RailTrack>();
            AlignAllTrackEnds(allRailTracks);
            TestConnections(allRailTracks);

            // After the tracks are connected and aligned, so turnouts follow the final curves.
            Mapify.LogDebug("Building custom switch turnouts");
            CustomSwitchTurnouts.Build(turnoutRequests);
            turnoutRequests.Clear();

            Transform trackRoot = RailTrackRegistry.Instance != null ? RailTrackRegistry.Instance.TrackRootParent : null;
            if (trackRoot != null && trackRoot.GetComponent<TrackColliderCulling>() == null)
                trackRoot.gameObject.AddComponent<TrackColliderCulling>();
        }

        // copied from B99.3 RailManager class
        private static void AlignAllTrackEnds(RailTrack[] allRailTracks)
        {
            foreach (var railTrack in allRailTracks)
            {
                if (!railTrack.dontChange)
                    railTrack.TryAlignHandles();
            }
            Debug.Log("Aligned all track ends");
        }

        // copied from B99.3 RailManager class
        private static void TestConnections(RailTrack[] allRailTracks)
        {
            var flag = false;
            foreach (var track1 in allRailTracks)
            {
                if (track1.inJunction && !track1.inJunction.HasBranch(new Junction.Branch(track1, true)))
                {
                    Debug.LogError($"Junction '{track1.inJunction.name}' doesn't have track '{track1.name}' assigned", track1.inJunction);
                    flag = true;
                }
                if (track1.outJunction && !track1.outJunction.HasBranch(new Junction.Branch(track1, false)))
                {
                    Debug.LogError($"Junction '{track1.outJunction.name}' doesn't have track '{track1.name}' assigned", track1.outJunction);
                    flag = true;
                }
                if (track1.inIsConnected && !track1.inJunction)
                {
                    var track2 = track1.inBranch.track;
                    var branch = track1.inBranch.first ? track2.inBranch : track2.outBranch;
                    if (!(branch.track == track1) || !branch.first)
                    {
                        Debug.LogError($"Track '{track2.name}'s IN is not connected to track {track1.name}. Manually set or reconnect branches", track2);
                        flag = true;
                    }
                }
                if (track1.outIsConnected && !track1.outJunction)
                {
                    var track3 = track1.outBranch.track;
                    var branch = track1.outBranch.first ? track3.inBranch : track3.outBranch;
                    if (!(branch.track == track1) || branch.first)
                    {
                        Debug.LogError($"Track '{track3.name}'s OUT is not connected to track {track1.name}. Manually set or reconnect branches", track3);
                        flag = true;
                    }
                }
            }
            if (!flag)
                Debug.Log("Checked all connections, no errors were found");
            else
                Debug.LogError("Problems found when checking connections, see errors above");
        }

        private static RailTrack[] CreateRailTracks(IEnumerable<Track> tracks, bool setActive)
        {
            return tracks.Select(track => CreateRailTrack(track, setActive)).ToArray();
        }

        private static RailTrack CreateRailTrack(Track track, bool setActive)
        {
            track.gameObject.SetActive(setActive);
            if (!track.IsSwitch && !track.IsTurntable)
            {
                track.name = track.LogicName;
            }

            var railTrack = track.gameObject.AddComponent<RailTrack>();
            railTrack.generateColliders = !track.IsTurntable;
            railTrack.dontChange = false;
            railTrack.age = (int)track.age;
            railTrack.curve.resolution = RailTrack.DEFAULT_BEZIER_RESOLUTION;
            railTrack.ApplyRailType();

            return railTrack;
        }

        private static void CreateJunctions()
        {
            CreateCustomSwitches();
            CreateVanillaSwitches();
        }

        private static void CreateCustomSwitches()
        {
            turnoutRequests.Clear();
            TurnoutTrackClips.Clear();
            var railTracksCache = RailTrackRegistry.Instance.TrackRootParent.GetComponentsInChildren<RailTrack>(true).ToList(); // this breaks when includeInactive is false
            foreach (var customSwitch in Object.FindObjectsOfType<CustomSwitch>())
            {
                CreateCustomSwitch(customSwitch, railTracksCache);
            }
        }

        private static void CreateCustomSwitch(CustomSwitch customSwitch, List<RailTrack> railTracksCache)
        {
            // we use SwitchRight because with SwitchLeft the animation would be mirrored
            var vanillaAsset = customSwitch.standSide == CustomSwitch.StandSide.LEFT ? VanillaAsset.SwitchRightOuterSign : VanillaAsset.SwitchRight;

            var prefabClone = AssetCopier.Instantiate(vanillaAsset, false);
            prefabClone.transform.SetParent(RailTrackRegistry.Instance.TrackRootParent, true);
            prefabClone.transform.position = customSwitch.transform.position;

            // junction
            var inJunction = prefabClone.GetComponentInChildren<Junction>();
            inJunction.transform.position = customSwitch.GetJointPoint().transform.position;
            inJunction.selectedBranch = customSwitch.defaultBranch;

            // A procedural turnout replaces the branches' plain rails (two branches only).
            bool turnout = customSwitch.proceduralTurnout && customSwitch.GetTracks().Length == 2;
            var request = turnout ? new CustomSwitchTurnouts.Request
            {
                Switch = customSwitch,
                Clone = prefabClone,
                Junction = inJunction,
                RailMaterial = StalkMaterial(prefabClone, "rails_static"),
                TieMaterial = StalkMaterial(prefabClone, "sleepers"),
            } : null;

            Transform standBase = SetupStalk(prefabClone, customSwitch.GetJointPoint(), turnout ? STOCK_STAND_OFFSET : 0f);
            DestroyPrefabTracks(prefabClone);
            CreateSwitchTracks(customSwitch, prefabClone, inJunction, railTracksCache);
            if (customSwitch.standStyle != SwitchStandStyle.Vanilla)
            {
                // An American stand beside the points, in the crib between the head-block ties.
                BezierPoint joint = customSwitch.GetJointPoint();
                Transform stand = SwitchStands.Replace(prefabClone, inJunction, customSwitch.standStyle, joint.position,
                    joint.globalHandle2 - joint.position, customSwitch.standSide == CustomSwitch.StandSide.RIGHT, false, customSwitch.name);
                if (stand) standBase = stand;
            }
            prefabClone.SetActive(true);

            if (request != null)
            {
                if (request.RailMaterial && request.TieMaterial)
                {
                    request.Stand = standBase;
                    turnoutRequests.Add(request);
                }
                else
                {
                    Mapify.LogWarning($"Custom switch '{customSwitch.name}': the vanilla switch has no rail or sleeper material; no turnout drawn");
                }
            }

            foreach (var track in customSwitch.GetTracks())
            {
                track.gameObject.SetActive(true);
            }
        }

        private static void DestroyPrefabTracks(GameObject prefabClone)
        {
            // must be destroyed immediately to prevent:
            // "Junction 'in_junction' doesn't have track '[track diverging]' assigned"
            // from RailManager.TestConnections
            Object.DestroyImmediate(prefabClone.FindChildByName(Switch.THROUGH_TRACK_NAME));
            Object.DestroyImmediate(prefabClone.FindChildByName(Switch.DIVERGING_TRACK_NAME));
        }

        private static void CreateSwitchTracks(CustomSwitch customSwitch, GameObject prefabClone, Junction switchJunction, List<RailTrack> railTracksCache)
        {
            var railTracksInSwitch = CreateRailTracks(
                customSwitch.GetTracks(), false
            );

            railTracksCache.AddRange(railTracksInSwitch);

            if (!railTracksInSwitch.Any())
            {
                Mapify.LogError($"{nameof(CreateCustomSwitches)}: {nameof(railTracksInSwitch)} is empty");
                return;
            }

            switchJunction.outBranches = new List<Junction.Branch>();

            foreach (var trackInSwitch in railTracksInSwitch)
            {
                trackInSwitch.transform.SetParent(prefabClone.transform, true);

                trackInSwitch.inBranch = new Junction.Branch();
                trackInSwitch.inBranch.track = null;
                trackInSwitch.inJunction = switchJunction;

                switchJunction.outBranches.Add(new Junction.Branch(trackInSwitch, true));
            }

            // track before the switch
            switchJunction.inBranch = switchJunction.FindClosestBranch(railTracksInSwitch[0].curve[0].transform.position, railTracksCache);

            // connect the track before the switch to the switch
            if (switchJunction.inBranch.first)
            {
                switchJunction.inBranch.track.inJunction = switchJunction;
            }
            else
            {
                switchJunction.inBranch.track.outJunction = switchJunction;
            }

            if (switchJunction.inBranch == null)
            {
                Mapify.LogError($"{nameof(CreateSwitchTracks)}: inBranch is null");
            }
        }

        private static Material StalkMaterial(GameObject prefabClone, string childName)
        {
            GameObject child = prefabClone.FindChildByName(childName);
            return child ? child.GetComponent<MeshRenderer>()?.sharedMaterial : null;
        }

        /// <summary>
        /// Keeps the vanilla stand and moves it to the joint, <paramref name="forwardOffset"/>
        /// along the track. Returns the stand's base.
        /// </summary>
        private static Transform SetupStalk(GameObject prefabClone, BezierPoint joinPoint, float forwardOffset)
        {
            // visual objects
            var graphical = prefabClone.FindChildByName("Graphical").transform;

            foreach (var child in graphical.GetChildren())
            {
                if (!stalkObjectsToDelete.Contains(child.name)) continue;
                Object.Destroy(child.gameObject);
            }

            var graphicalY = graphical.localPosition.y;

            var switch_base = graphical.FindChildByName("switch_base");
            if (!switch_base)
            {
                Mapify.LogError("Could not find switch_base");
                return null;
            }

            // interactable objects
            var switchTrigger = prefabClone.FindChildByName("SwitchTrigger").transform;
            if (!switchTrigger)
            {
                Mapify.LogError("Could not find SwitchTrigger");
                return null;
            }

            // position
            var transformHelper = new GameObject("transformHelper").transform;
            transformHelper.SetParent(prefabClone.transform, false);

            transformHelper.position = switch_base.position;
            graphical.SetParent(transformHelper, true);
            switchTrigger.SetParent(transformHelper, true);
            transformHelper.position = joinPoint.position;

            transformHelper.localPosition += new Vector3(0, graphicalY, 0);

            // rotation
            var trackDirection = (joinPoint.globalHandle2 - joinPoint.position).normalized;
            var rotationDelta = Quaternion.FromToRotation(transformHelper.forward, trackDirection);
            transformHelper.Rotate(0, rotationDelta.eulerAngles.y, 0); // the stalk will sometimes flip upside down if we apply all axis

            // next to the track
            switchTrigger.localPosition -= new Vector3(graphical.localPosition.x, 0, 0);
            graphical.localPosition -= new Vector3(graphical.localPosition.x, 0, 0);

            // along the track, where a procedural turnout's points meet the stand's rod
            if (forwardOffset != 0f)
            {
                var along = new Vector3(trackDirection.x, 0, trackDirection.z).normalized;
                transformHelper.position += along * forwardOffset;
            }

            // get rid of the helper object
            graphical.SetParent(prefabClone.transform, true);
            switchTrigger.SetParent(prefabClone.transform, true);
            GameObject.Destroy(transformHelper.gameObject);
            return switch_base.transform;
        }

        private static void CreateVanillaSwitches()
        {
            foreach (Switch switch_ in Object.FindObjectsOfType<Switch>())
            {
                Transform swTransform = switch_.transform;
                VanillaAsset vanillaAsset = switch_.GetComponent<VanillaObject>().asset;
                GameObject prefabClone = AssetCopier.Instantiate(vanillaAsset, false);
                Transform prefabCloneTransform = prefabClone.transform;
                Transform junctionTransform = prefabCloneTransform.Find(IN_JUNCTION_NAME);
                Vector3 offset = prefabCloneTransform.position - junctionTransform.position;
                foreach (Transform child in prefabCloneTransform)
                    child.transform.position += offset;
                prefabCloneTransform.SetPositionAndRotation(swTransform.position, swTransform.rotation);

                var authored = switch_.GetComponent<AuthoredStockSwitchSpeed>();
                if (authored != null)
                    foreach (var route in prefabClone.GetComponentsInChildren<RailTrack>(true))
                    {
                        // Editor and native switch routes share the two canonical
                        // track names. A missing leg override retains the old cap.
                        var leg = route.name == Switch.THROUGH_TRACK_NAME ? switch_.ThroughTrack
                            : route.name == Switch.DIVERGING_TRACK_NAME ? switch_.DivergingTrack : null;
                        int mph = leg?.GetComponent<AuthoredStockSwitchSpeed>()?.mph ?? authored.mph;
                        var data = route.gameObject.AddComponent<AuthoredTrackSpeed>();
                        data.fromFractions = new[] { 0f };
                        data.toFractions = new[] { 1f };
                        data.forwardMph = new[] { mph };
                        data.reverseMph = new[] { mph };
                    }
                Junction junction = junctionTransform.GetComponent<Junction>();
                junction.selectedBranch = (byte) (switch_.IsLeft
                    ? switch_.defaultState == Switch.StandSide.THROUGH
                        ? 1
                        : 0
                    : switch_.defaultState == Switch.StandSide.THROUGH
                        ? 0
                        : 1
                    );

                foreach (Junction.Branch branch in junction.outBranches)
                    branch.track.generateColliders = true;

                if (switch_.standStyle != SwitchStandStyle.Vanilla)
                {
                    // The stock stand stands on the diverging side, or on the through side for the outer-sign assets.
                    Transform stockBase = prefabClone.FindChildByName("switch_base")?.transform;
                    bool right = stockBase && Vector3.Dot(stockBase.position - junctionTransform.position, prefabCloneTransform.right) > 0f;
                    SwitchStands.Replace(prefabClone, junction, switch_.standStyle, junctionTransform.position, prefabCloneTransform.forward,
                        right, true, switch_.name);
                }

                prefabClone.transform.SetParent(RailTrackRegistry.Instance.TrackRootParent);
                prefabClone.SetActive(true);
            }
        }

        /// <summary>
        ///     Connects every track end the switches left free, after <see cref="CreateJunctions"/>.
        /// </summary>
        /// <remarks>
        ///     A custom switch's legs come here too: <see cref="CreateSwitchTracks"/> moved them under
        ///     the switch's prefab clone, so they are no longer below their <see cref="CustomSwitch"/>.
        ///     Their joint ends are already out branches of the switch's junction and stay as they are
        ///     (<see cref="Mapify.Core.TrackEndConnection"/>); their far ends meet the next track or
        ///     switch like any other end.
        /// </remarks>
        private static void ConnectTracks(IEnumerable<Track> tracks)
        {
            foreach (Track track in tracks)
            {
                // vanilla switches are connected elsewhere
                if(track.IsVanillaSwitch) continue;

                RailTrack railTrack = track.GetComponent<RailTrack>();
                railTrack.ConnectInToClosestJunctionOrBranch();
                railTrack.ConnectOutToClosestJunctionOrBranch();
            }
        }
    }
}
