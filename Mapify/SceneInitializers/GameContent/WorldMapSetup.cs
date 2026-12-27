// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using DV.Teleporters;
using I2.Loc;
using Mapify.Core;
using Mapify.Editor;
using Mapify.Editor.Utils;
using Mapify.Map;
using Mapify.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mapify.SceneInitializers.GameContent
{
    [SceneSetupPriority(int.MaxValue)]
    public class WorldMapSetup : SceneSetup
    {
        private static bool modifiedMaterial;
        private static Texture defaultTexture;
        public static bool ShowStationNamesOnMap;
        private static Material mapMaterial;

        public override void Run()
        {
            Transform originShiftParent = WorldMover.OriginShiftParent;
            Station[] stations = Object.FindObjectsOfType<Station>();
            var mapPapers = new List<Transform>();
            var mapOverviews = new List<Transform>();
            var stack = new Stack<Transform>();
            stack.Push(originShiftParent);
            while (stack.Count > 0)
            {
                Transform cur = stack.Pop();
                string n = cur.name;
                if (n == "MapPaperOffice") mapPapers.Add(cur);
                else if (n == "MapLocationOverview") mapOverviews.Add(cur);
                for (int i = cur.childCount - 1; i >= 0; i--)
                    stack.Push(cur.GetChild(i));
            }
            for (int i = 0; i < mapPapers.Count; i++)
                UpdateMapWithStations(mapPapers[i], null, stations);
            for (int i = 0; i < mapOverviews.Count; i++)
                UpdateMapOverview(mapOverviews[i], stations);
        }

        public static void Cleanup()
        {
            modifiedMaterial = false;
            if (defaultTexture != null)
            {
                // restore base map texture on exiting a custom map
                mapMaterial.mainTexture = defaultTexture;
            }
        }

        private static void UpdateMapOverview(Transform transform, Station[] stations)
        {
            GameObject listItemPrefab = transform.gameObject.FindChildByName("MapLocationOverviewListItem");
            if (listItemPrefab == null)
            {
                Mapify.LogError($"Failed to find 'MapLocationOverviewListItem' under '{transform.name}'!");
                return;
            }

            Transform container = listItemPrefab.transform.parent;

            foreach (Transform child in container.GetChildren())
            {
                if (child == listItemPrefab.transform || !child.name.StartsWith(listItemPrefab.name))
                    continue;
                Object.Destroy(child.gameObject);
            }

            foreach (Station station in stations)
            {
                GameObject name = Object.Instantiate(listItemPrefab, container);
                name.FindChildByName("Color").GetComponent<Image>().color = station.color;
                name.FindChildByName("IndustryCode").GetComponent<TMP_Text>().text = station.stationID;
                name.FindChildByName("OriginalName").GetComponent<TMP_Text>().text = station.stationName;
                GameObject localizedNameObject = name.FindChildByName("LocalizedName");
                localizedNameObject.GetComponent<TMP_Text>().text = station.GetLocalizedStationName();

                foreach (Localize i2Localize in localizedNameObject.GetComponents<Localize>())
                    Object.DestroyImmediate(i2Localize);
                Object.DestroyImmediate(localizedNameObject.GetComponent<DV.Localization.Localize>());
            }

            Object.Destroy(listItemPrefab.gameObject);
        }

        /// <param name="mapTransform">The paper: the handheld map's MapPaper or an office's MapPaperOffice.</param>
        /// <param name="markers">The handheld map's marker controller, whose station dots the names join.</param>
        public static void UpdateMap(Transform mapTransform, MapMarkersController markers = null)
        {
            UpdateMapWithStations(mapTransform, markers, null);
        }

        private static void UpdateMapWithStations(Transform mapTransform, MapMarkersController markers, Station[] stations)
        {
            if (!modifiedMaterial)
            {
                Transform mapObject = mapTransform.FindChildByName("Map_LOD0");
                if (mapObject == null)
                {
                    Mapify.LogError($"Failed to find 'Map_LOD0' under '{mapTransform.name}'!");
                    return;
                }

                mapMaterial = mapObject.GetComponent<Renderer>().sharedMaterial;
                if (defaultTexture == null)
                    defaultTexture = mapMaterial.mainTexture;

                mapMaterial.mainTexture = DrawTracksOnMap();
                modifiedMaterial = true;
            }

            ShowNamesOnMap(mapTransform, markers, stations ?? Object.FindObjectsOfType<Station>());
        }

        private static void ShowNamesOnMap(Transform mapTransform, MapMarkersController markers, Station[] stations)
        {
            const string namesString = "Names";
            Transform namesTransform = mapTransform.FindChildByName(namesString);
            if (namesTransform == null)
            {
                Mapify.LogError($"Failed to find '{namesString}' under '{mapTransform.name}'!");
                return;
            }

            Transform[] children = namesTransform.GetChildren();
            if (children.Length == 0)
            {
                Mapify.LogError($"Map '{namesString}' under '{mapTransform.name}' has no children!");
                return;
            }

            GameObject namePrefab = children[0].gameObject;

            if (children.Length > 1)
            {
                for (int i = 1; i < children.Length; i++)
                {
                    if (children[i].name == "Legend") continue;
                    Object.Destroy(children[i].gameObject);
                }
            }

            // The markers' frame: the handheld map's controller, whose children the station dots are, or
            // for an office wall map (no controller, the same paper mesh) the paper itself.
            Transform markerFrame = markers != null ? markers.transform : mapTransform;
            Vector2 halfExtent = markers != null
                ? markers.mapBounds
                : new Vector2(WorldMapLabelLayout.VanillaMapHalfExtent, WorldMapLabelLayout.VanillaMapHalfExtent);
            float markerHeight = markers != null ? markers.staticMarkerYOffset : 0f;
            List<LocalPose> framePath = LocalPath(markerFrame, namesTransform);
            if (framePath == null)
            {
                Mapify.LogError($"Map '{namesString}' under '{mapTransform.name}' is not inside '{markerFrame.name}'; station names left out");
                Object.Destroy(namePrefab);
                return;
            }

            // The game's dots follow MapMarkersController.GetNormalizedPosition, which Mapify maps over the
            // map's window when it has one (MapMarkersController_GetNormalizedPosition_Patch).
            MapWindow window = MapWindows.Shown(LevelInfo.WorldSize.x);
            Vector3 worldOffset = LevelInfo.WorldOffset;
            float namePlaneZ = namePrefab.transform.localPosition.z;
            foreach (Station station in stations)
            {
                // The game draws the station's dot at its fast-travel marker anchor (StationSetup puts it
                // at the teleport location). Absolute, not Unity, coordinates: the floating origin has
                // moved by however far the player was from the origin when this map woke.
                StationFastTravelDestination destination = station.GetComponentInChildren<StationFastTravelDestination>(true);
                Transform anchor = destination != null && destination.mapMarkerAnchor != null ? destination.mapMarkerAnchor : station.YardCenter;
                Vector3 absolute = anchor.position - WorldMover.currentMove;
                MapPoint marker = WorldMapLabelLayout.MarkerPosition(window, absolute.x, absolute.z,
                    worldOffset.x, worldOffset.z, halfExtent.x, halfExtent.y);
                var (x, y, _) = LocalPoseChain.FromAncestor(framePath, marker.X, markerHeight, marker.Z);

                GameObject name = Object.Instantiate(namePrefab, namesTransform);
                TMP_Text tmp = name.GetComponent<TMP_Text>();
                tmp.text = ShowStationNamesOnMap ? station.GetLocalizedStationName() : station.stationID;
                Rect box = tmp.rectTransform.rect;
                NamePlacement placement = WorldMapLabelLayout.NameBeside(marker.X, halfExtent.x, box.xMin, box.xMax, box.center.y);
                tmp.horizontalAlignment = placement.Side == NameSide.Right ? HorizontalAlignmentOptions.Left : HorizontalAlignmentOptions.Right;
                tmp.rectTransform.localPosition = new Vector3(x + placement.OffsetX, y + placement.OffsetY, namePlaneZ);
            }

            Object.Destroy(namePrefab);
        }

        /// <summary>The local poses from below <paramref name="ancestor"/> down to <paramref name="descendant"/>.</summary>
        private static List<LocalPose> LocalPath(Transform ancestor, Transform descendant)
        {
            var path = new List<LocalPose>();
            for (Transform t = descendant; t != ancestor; t = t.parent)
            {
                if (t == null) return null;
                Vector3 p = t.localPosition;
                Quaternion q = t.localRotation;
                Vector3 s = t.localScale;
                path.Add(new LocalPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w, s.x, s.y, s.z));
            }
            path.Reverse();
            return path;
        }

        private static Texture2D DrawTracksOnMap()
        {
            int[] textureSize = Maps.LoadedMap.mapTextureSize;
            Texture2D texture = new Texture2D(textureSize[0], textureSize[1]);
            texture.LoadImage(Maps.LoadedMap.mapTextureSerialized);

            TextureDrawer drawer = new TextureDrawer(texture);

            // The image covers the map's window (the whole world without one); pixels off the texture are skipped.
            MapWindow window = MapWindows.Shown(Maps.LoadedMap.worldSize);
            Vector2 ToTexture(Vector2 point)
            {
                (float x, float y) = window.ToTexture(point.x, point.y, textureSize[0], textureSize[1]);
                return new Vector2(x, y);
            }

            IEnumerable<Vector2[]> points = RailTrackRegistry.Instance.AllTracks.Select(rt => rt.GetCurvePositions(rt.curve.resolution).ToArray());
            (Vector2, Vector2)[] pairs = points.SelectMany(trackPoints =>
                Enumerable.Range(1, trackPoints.Length - 1)
                    .Select(i => (ToTexture(trackPoints[i - 1]), ToTexture(trackPoints[i])))
            ).ToArray();

            // The borders must be drawn first, otherwise you'll see it dividing each segment of the rail
            if (Maps.LoadedMap.trackBackgroundWidth > 0)
                foreach ((Vector2 startPoint, Vector2 endPoint) in pairs)
                    drawer.DrawLineOnTexture(
                        startPoint + Maps.LoadedMap.trackBackgroundOffset,
                        endPoint + Maps.LoadedMap.trackBackgroundOffset,
                        Maps.LoadedMap.trackWidth + Maps.LoadedMap.trackBackgroundWidth,
                        Maps.LoadedMap.trackBackgroundColor
                    );

            foreach ((Vector2 startPoint, Vector2 endPoint) in pairs)
                drawer.DrawLineOnTexture(startPoint, endPoint, Maps.LoadedMap.trackWidth, Maps.LoadedMap.trackColor);

            drawer.Apply();

            return drawer.texture;
        }
    }
}
