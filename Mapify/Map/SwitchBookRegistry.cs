using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DV.Items;
using DV.Utils;
using Mapify.Core;
using Newtonsoft.Json;
using UnityEngine;

namespace Mapify.Map
{
    /// <summary>
    /// Loads a custom map's optional <c>switch-books.json</c>, binds its authored switch positions
    /// 1-to-1 against the map's runtime <see cref="Junction"/>s, populates <see cref="Junction.junctionData"/>
    /// on every junction, and builds the <see cref="JunctionGeneratedDataRuntime"/> pages served to
    /// the Route Map, Station Booklet, Comms Tablet, and other switch-book consumers.
    /// </summary>
    internal static class SwitchBookRegistry
    {
        public const string FileName = "switch-books.json";

        private static SwitchBookData data;
        private static bool bound;
        private static Junction[] boundOrdered;
        private static JunctionGeneratedDataRuntime.JunctionPageData[] worldPages;
        private static JunctionGeneratedDataRuntime.JunctionPageData[] stationPages;
        private static Dictionary<Vector2Int, SwitchBookPageLink>[] stationPageLinks;
        private static bool subscribedWorldLoad;

        public static bool HasBooks => data != null;
        public static SwitchBookData Data => data;
        public static bool HasAnyStationLinks =>
            stationPageLinks != null && stationPageLinks.Any(d => d != null && d.Count > 0);

        public static void LoadForMap(string mapDir)
        {
            Clear();
            if (string.IsNullOrEmpty(mapDir))
                return;

            string path = FindBookFile(mapDir);
            if (path == null)
            {
                Mapify.LogDebug($"Switch books: no '{FileName}' found in '{mapDir}'");
                return;
            }

            try
            {
                string json = File.ReadAllText(path);
                SwitchBookJson parsed = JsonConvert.DeserializeObject<SwitchBookJson>(json);
                SwitchBookData model = ToModel(parsed);
                List<string> errors = SwitchBookValidation.Validate(model);
                if (errors.Count > 0)
                {
                    Mapify.LogError($"Switch books: '{path}' failed validation ({errors.Count} error(s)): {string.Join("; ", errors.Take(8))}");
                    return;
                }

                data = model;
                SubscribeWorldLoad();
                int stationPageCount = data.Booklet.Stations.Sum(s => s.Pages.Count);
                Mapify.LogInfo($"Switch books: loaded '{path}' ({data.Switches.Count} switches, {data.Booklet.Stations.Count} stations, {stationPageCount} station pages, route grid {data.RouteMap.Grid}x{data.RouteMap.Grid})");
            }
            catch (Exception error)
            {
                Mapify.LogException($"Switch books: failed to load '{path}'", error);
                Clear();
            }
        }

        public static void Clear()
        {
            UnsubscribeWorldLoad();
            data = null;
            bound = false;
            boundOrdered = null;
            worldPages = null;
            stationPages = null;
            stationPageLinks = null;
        }

        public static bool EnsureBound()
        {
            if (data == null)
                return false;

            RailTrackRegistryBase registry = SingletonBehaviour<RailTrackRegistryBase>.Instance;
            Junction[] ordered = registry != null ? registry.OrderedJunctions : null;
            if (ordered == null || ordered.Length == 0)
                return false;

            if (bound && ReferenceEquals(boundOrdered, ordered))
                return true;

            Vector3 move = WorldMover.currentMove;
            var positions = new (double X, double Y, double Z)[ordered.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                Junction j = ordered[i];
                if (j == null)
                {
                    positions[i] = (double.NaN, double.NaN, double.NaN);
                    continue;
                }
                Vector3 world = j.transform.position - move;
                positions[i] = (world.x, world.y, world.z);
            }

            SwitchBookMatchResult match = SwitchBookMatcher.Match(data.Switches, positions);
            for (int i = 0; i < ordered.Length; i++)
            {
                Junction j = ordered[i];
                if (j == null) continue;
                Vector3 world = j.transform.position - move;
                Junction.JunctionData jd = j.junctionData;
                jd.junctionIdLong = match.IdByIndex[i];
                jd.junctionIndex = i;
                jd.position = world;
                jd.isValid = true;
                jd.excludeFromJunctionMap = false;
                if (jd.linkedJunctions == null)
                    jd.linkedJunctions = new List<int>();
                j.junctionData = jd;
            }

            worldPages = new[]
            {
                new JunctionGeneratedDataRuntime.JunctionPageData
                {
                    pageNumber = 0,
                    categoryId = "ROUTE",
                    junctionDataCoords = BuildCoords(data.RouteMap.Cells, match, ordered, "routeMap"),
                }
            };

            var builtStations = new List<JunctionGeneratedDataRuntime.JunctionPageData>
            {
                new JunctionGeneratedDataRuntime.JunctionPageData
                {
                    pageNumber = 0,
                    categoryId = "COVER",
                    junctionDataCoords = new List<JunctionGeneratedDataRuntime.DataCoord>(),
                },
                new JunctionGeneratedDataRuntime.JunctionPageData
                {
                    pageNumber = 1,
                    categoryId = "LEGEND",
                    junctionDataCoords = new List<JunctionGeneratedDataRuntime.DataCoord>(),
                },
            };

            foreach (SwitchBookStation station in data.Booklet.Stations)
            {
                foreach (SwitchBookPage page in station.Pages)
                {
                    int pageNum = builtStations.Count;
                    builtStations.Add(new JunctionGeneratedDataRuntime.JunctionPageData
                    {
                        pageNumber = pageNum,
                        categoryId = station.Code,
                        junctionDataCoords = BuildCoords(page.Cells, match, ordered, $"[{station.Code}-{page.YardId}]"),
                    });
                }
            }

            stationPages = builtStations.ToArray();
            stationPageLinks = BuildStationPageLinks(data.Booklet, stationPages.Length);
            boundOrdered = ordered;
            bound = true;

            Mapify.LogInfo(
                $"Switch books: bound {match.IndexById.Count}/{data.Switches.Count} authored switches to {ordered.Length} runtime junctions " +
                $"(max dist {match.MaxMatchedDistance:F2} m, unmatched authored {match.UnmatchedAuthoredIds.Count}, fallback runtime {match.UnmatchedRuntimeCount})");
            if (match.UnmatchedAuthoredIds.Count > 0)
                Mapify.LogWarning($"Switch books: unmatched authored switches: {string.Join(", ", match.UnmatchedAuthoredIds.Take(12))}");
            return true;
        }

        public static JunctionGeneratedDataRuntime.JunctionPageData[] GetPageData(JunctionMap.JunctionMapType type)
        {
            if (!EnsureBound())
                return null;

            switch (type)
            {
                case JunctionMap.JunctionMapType.World:
                    return CopyPages(worldPages);
                case JunctionMap.JunctionMapType.Station:
                    return CopyPages(stationPages);
                case JunctionMap.JunctionMapType.All:
                {
                    var all = new JunctionGeneratedDataRuntime.JunctionPageData[worldPages.Length + stationPages.Length];
                    for (int i = 0; i < worldPages.Length; i++)
                        all[i] = worldPages[i].CreateCopy();
                    for (int i = 0; i < stationPages.Length; i++)
                        all[worldPages.Length + i] = stationPages[i].CreateCopy();
                    return all;
                }
                default:
                    return null;
            }
        }

        public static Vector2Int GetGridSize(JunctionMap.JunctionMapType type)
        {
            if (data == null)
                return Vector2Int.zero;
            switch (type)
            {
                case JunctionMap.JunctionMapType.World:
                    return new Vector2Int(data.RouteMap.Grid, data.RouteMap.Grid);
                case JunctionMap.JunctionMapType.Station:
                    return new Vector2Int(SwitchBookValidation.StationGridWidth, SwitchBookValidation.StationGridHeight);
                default:
                    return Vector2Int.zero;
            }
        }

        public static bool TryGetStationLink(int pageIndex, Vector2Int coord, out SwitchBookPageLink link)
        {
            link = null;
            if (stationPageLinks == null || pageIndex < 0 || pageIndex >= stationPageLinks.Length)
                return false;
            Dictionary<Vector2Int, SwitchBookPageLink> map = stationPageLinks[pageIndex];
            return map != null && map.TryGetValue(coord, out link);
        }

        public static IEnumerable<Vector2Int> GetStationLinkCoords(int pageIndex)
        {
            if (stationPageLinks == null || pageIndex < 0 || pageIndex >= stationPageLinks.Length)
                return Enumerable.Empty<Vector2Int>();
            Dictionary<Vector2Int, SwitchBookPageLink> map = stationPageLinks[pageIndex];
            return map != null ? (IEnumerable<Vector2Int>)map.Keys : Enumerable.Empty<Vector2Int>();
        }

        public static bool StationPageHasLinks(int pageIndex)
        {
            return stationPageLinks != null
                && pageIndex >= 0
                && pageIndex < stationPageLinks.Length
                && stationPageLinks[pageIndex] != null
                && stationPageLinks[pageIndex].Count > 0;
        }

        private static Dictionary<Vector2Int, SwitchBookPageLink>[] BuildStationPageLinks(SwitchBookBooklet booklet, int totalPages)
        {
            var result = new Dictionary<Vector2Int, SwitchBookPageLink>[totalPages];
            for (int i = 0; i < totalPages; i++)
                result[i] = new Dictionary<Vector2Int, SwitchBookPageLink>();
            if (booklet?.Stations == null)
                return result;

            var pageByYard = new Dictionary<(string, string), int>();
            int cursor = 2;
            foreach (SwitchBookStation st in booklet.Stations)
            {
                if (st.Pages == null) continue;
                foreach (SwitchBookPage pg in st.Pages)
                {
                    pageByYard[(st.Code ?? "", pg.YardId ?? "")] = cursor;
                    cursor++;
                }
            }

            int pageIdx = 2;
            int totalLinkCells = 0;
            foreach (SwitchBookStation st in booklet.Stations)
            {
                if (st.Pages == null) continue;
                foreach (SwitchBookPage pg in st.Pages)
                {
                    if (pageIdx >= totalPages)
                        break;
                    var map = result[pageIdx];
                    if (pg.Links != null && pg.Links.Count > 0)
                    {
                        foreach (SwitchBookPageLink link in pg.Links)
                        {
                            if (link == null) continue;
                            if (link.TargetPage < 0 || link.TargetPage >= totalPages) continue;
                            if (link.X < 0 || link.X >= SwitchBookValidation.StationGridWidth
                                || link.Y < 0 || link.Y >= SwitchBookValidation.StationGridHeight)
                                continue;
                            var coord = new Vector2Int(link.X, link.Y);
                            if (!map.ContainsKey(coord))
                            {
                                map[coord] = link;
                                totalLinkCells++;
                            }
                        }
                    }
                    else if (pg.Tiles != null && st.Pages.Count > 1)
                    {
                        foreach (SwitchBookTile tile in pg.Tiles)
                        {
                            if (tile.Sprite != "SM-ID" || !string.IsNullOrEmpty(tile.BadgeType) || string.IsNullOrEmpty(tile.Text))
                                continue;
                            if (tile.Text == pg.YardId)
                                continue;
                            if (!pageByYard.TryGetValue((st.Code ?? "", tile.Text), out int targetPage))
                                continue;
                            int gi = Mathf.RoundToInt(tile.X / 50f);
                            int gj = Mathf.RoundToInt(tile.Y / 50f);
                            int cx = 11 - gj;
                            int cy = 15 + gi;
                            if (cx < 0 || cx >= SwitchBookValidation.StationGridWidth
                                || cy < 0 || cy >= SwitchBookValidation.StationGridHeight)
                                continue;
                            var coord = new Vector2Int(cx, cy);
                            if (!map.ContainsKey(coord))
                            {
                                map[coord] = new SwitchBookPageLink
                                {
                                    X = cx,
                                    Y = cy,
                                    TargetPage = targetPage,
                                    TargetStation = st.Code,
                                    TargetYard = tile.Text,
                                    Label = tile.Text,
                                };
                                totalLinkCells++;
                            }
                        }
                    }
                    pageIdx++;
                }
            }
            if (totalLinkCells > 0)
                Mapify.LogInfo($"Switch books: wired {totalLinkCells} clickable sub-page link cells across {totalPages} booklet pages");
            return result;
        }

        public static List<ChapterSelector.PageBookChapter> BuildChapters()
        {
            var result = new List<ChapterSelector.PageBookChapter>();
            if (data == null)
                return result;
            foreach (SwitchBookChapterRange range in SwitchBookValidation.BuildChapters(data.Booklet, 2))
                result.Add(new ChapterSelector.PageBookChapter(range.StartPage, range.EndPage, range.Selectable));
            return result;
        }

        private static List<JunctionGeneratedDataRuntime.DataCoord> BuildCoords(
            List<SwitchBookCell> cells,
            SwitchBookMatchResult match,
            Junction[] ordered,
            string context)
        {
            var coords = new List<JunctionGeneratedDataRuntime.DataCoord>();
            if (cells == null)
                return coords;
            foreach (SwitchBookCell cell in cells)
            {
                if (!match.IndexById.TryGetValue(cell.SwitchId, out int idx) || idx < 0 || idx >= ordered.Length || ordered[idx] == null)
                {
                    Mapify.LogWarning($"Switch books ({context}): switch '{cell.SwitchId}' is not bound to a runtime junction");
                    continue;
                }
                coords.Add(new JunctionGeneratedDataRuntime.DataCoord
                {
                    data = ordered[idx].junctionData,
                    coord = new Vector2Int(cell.X, cell.Y),
                });
            }
            return coords;
        }

        private static JunctionGeneratedDataRuntime.JunctionPageData[] CopyPages(JunctionGeneratedDataRuntime.JunctionPageData[] pages)
        {
            var copy = new JunctionGeneratedDataRuntime.JunctionPageData[pages.Length];
            for (int i = 0; i < pages.Length; i++)
                copy[i] = pages[i].CreateCopy();
            return copy;
        }

        private static string FindBookFile(string mapDir)
        {
            string direct = Path.Combine(mapDir, FileName);
            if (File.Exists(direct))
                return direct;
            string parent = Path.Combine(mapDir, "..", FileName);
            if (File.Exists(parent))
                return parent;
            return null;
        }

        private static void SubscribeWorldLoad()
        {
            if (subscribedWorldLoad)
                return;
            WorldStreamingInit.LoadingFinished += OnWorldLoaded;
            subscribedWorldLoad = true;
        }

        private static void UnsubscribeWorldLoad()
        {
            if (!subscribedWorldLoad)
                return;
            WorldStreamingInit.LoadingFinished -= OnWorldLoaded;
            subscribedWorldLoad = false;
        }

        private static void OnWorldLoaded()
        {
            if (Maps.IsDefaultMap || !HasBooks)
                return;
            try
            {
                EnsureBound();
            }
            catch (Exception error)
            {
                Mapify.LogException("Switch books: failed to bind junctions after world load", error);
            }
        }

        // ---- JSON DTOs ----

        private static SwitchBookData ToModel(SwitchBookJson json)
        {
            if (json == null) return null;
            return new SwitchBookData
            {
                Version = json.version,
                Switches = (json.switches ?? new List<SwitchJson>()).Select(s => new SwitchBookSwitch
                {
                    Id = s.id,
                    X = s.x,
                    Y = s.y,
                    Z = s.z,
                }).ToList(),
                RouteMap = json.routeMap == null ? null : new SwitchBookRouteMap
                {
                    Grid = json.routeMap.grid > 0 ? json.routeMap.grid : 32,
                    Title = json.routeMap.title,
                    Tiles = ToTiles(json.routeMap.tiles),
                    Cells = ToCells(json.routeMap.cells),
                },
                Booklet = json.booklet == null ? null : new SwitchBookBooklet
                {
                    CoverTitle = json.booklet.coverTitle,
                    Stations = (json.booklet.stations ?? new List<StationJson>()).Select(st => new SwitchBookStation
                    {
                        Code = st.code,
                        Name = st.name,
                        Color = st.color,
                        Pages = (st.pages ?? new List<PageJson>()).Select(p => new SwitchBookPage
                        {
                            YardId = p.yardId,
                            YardType = p.yardType,
                            Tiles = ToTiles(p.tiles),
                            Cells = ToCells(p.cells),
                            Links = ToLinks(p.links),
                        }).ToList(),
                    }).ToList(),
                },
            };
        }

        private static List<SwitchBookTile> ToTiles(List<TileJson> tiles)
        {
            if (tiles == null) return new List<SwitchBookTile>();
            return tiles.Select(t => new SwitchBookTile
            {
                Sprite = t.sprite,
                X = t.x,
                Y = t.y,
                Rot = t.rot,
                ScaleX = t.scaleX ?? 1f,
                ScaleY = t.scaleY ?? 1f,
                Text = t.text,
                Color = t.color,
                BadgeType = t.badgeType,
                BadgeTextColor = t.badgeTextColor,
            }).ToList();
        }

        private static List<SwitchBookCell> ToCells(Dictionary<string, int[]> cells)
        {
            var result = new List<SwitchBookCell>();
            if (cells == null) return result;
            foreach (var kv in cells.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                if (kv.Value == null || kv.Value.Length < 2)
                    continue;
                result.Add(new SwitchBookCell
                {
                    SwitchId = kv.Key,
                    X = kv.Value[0],
                    Y = kv.Value[1],
                });
            }
            return result;
        }

        private static List<SwitchBookPageLink> ToLinks(List<PageLinkJson> links)
        {
            if (links == null) return new List<SwitchBookPageLink>();
            return links.Select(l => new SwitchBookPageLink
            {
                X = l.x,
                Y = l.y,
                TargetPage = l.targetPage,
                TargetStation = l.targetStation,
                TargetYard = l.targetYard,
                Label = l.label,
            }).ToList();
        }

        private sealed class SwitchBookJson
        {
            public int version { get; set; }
            public List<SwitchJson> switches { get; set; }
            public RouteMapJson routeMap { get; set; }
            public BookletJson booklet { get; set; }
        }

        private sealed class SwitchJson
        {
            public string id { get; set; }
            public double x { get; set; }
            public double y { get; set; }
            public double z { get; set; }
        }

        private sealed class RouteMapJson
        {
            public int grid { get; set; }
            public string title { get; set; }
            public List<TileJson> tiles { get; set; }
            public Dictionary<string, int[]> cells { get; set; }
        }

        private sealed class BookletJson
        {
            public string coverTitle { get; set; }
            public List<StationJson> stations { get; set; }
        }

        private sealed class StationJson
        {
            public string code { get; set; }
            public string name { get; set; }
            public string color { get; set; }
            public List<PageJson> pages { get; set; }
        }

        private sealed class PageJson
        {
            public string yardId { get; set; }
            public string yardType { get; set; }
            public List<TileJson> tiles { get; set; }
            public Dictionary<string, int[]> cells { get; set; }
            public List<PageLinkJson> links { get; set; }
        }

        private sealed class PageLinkJson
        {
            public int x { get; set; }
            public int y { get; set; }
            public int targetPage { get; set; }
            public string targetStation { get; set; }
            public string targetYard { get; set; }
            public string label { get; set; }
        }

        private sealed class TileJson
        {
            public string sprite { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float rot { get; set; }
            public float? scaleX { get; set; }
            public float? scaleY { get; set; }
            public string text { get; set; }
            public string color { get; set; }
            public string badgeType { get; set; }
            public string badgeTextColor { get; set; }
        }
    }
}
