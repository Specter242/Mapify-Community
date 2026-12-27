using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Mapify.Core
{
    public sealed class SwitchBookData
    {
        public int Version { get; set; }
        public List<SwitchBookSwitch> Switches { get; set; } = new List<SwitchBookSwitch>();
        public SwitchBookRouteMap RouteMap { get; set; }
        public SwitchBookBooklet Booklet { get; set; }
    }

    public sealed class SwitchBookSwitch
    {
        public string Id { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public sealed class SwitchBookTile
    {
        public string Sprite { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Rot { get; set; }
        public float ScaleX { get; set; } = 1f;
        public float ScaleY { get; set; } = 1f;
        public string Text { get; set; }
        public string Color { get; set; }
        public string BadgeType { get; set; }
        public string BadgeTextColor { get; set; }
    }

    public sealed class SwitchBookCell
    {
        public string SwitchId { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
    }

    public sealed class SwitchBookRouteMap
    {
        public int Grid { get; set; } = 32;
        public string Title { get; set; }
        public List<SwitchBookTile> Tiles { get; set; } = new List<SwitchBookTile>();
        public List<SwitchBookCell> Cells { get; set; } = new List<SwitchBookCell>();
    }

    public sealed class SwitchBookBooklet
    {
        public string CoverTitle { get; set; }
        public List<SwitchBookStation> Stations { get; set; } = new List<SwitchBookStation>();
    }

    public sealed class SwitchBookStation
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public string Color { get; set; }
        public List<SwitchBookPage> Pages { get; set; } = new List<SwitchBookPage>();
    }

    public sealed class SwitchBookPageLink
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int TargetPage { get; set; }
        public string TargetStation { get; set; }
        public string TargetYard { get; set; }
        public string Label { get; set; }
    }

    public sealed class SwitchBookPage
    {
        public string YardId { get; set; }
        public string YardType { get; set; }
        public List<SwitchBookTile> Tiles { get; set; } = new List<SwitchBookTile>();
        public List<SwitchBookCell> Cells { get; set; } = new List<SwitchBookCell>();
        public List<SwitchBookPageLink> Links { get; set; } = new List<SwitchBookPageLink>();
    }

    public readonly struct SwitchBookChapterRange
    {
        public readonly int StartPage;
        public readonly int EndPage;
        public readonly bool Selectable;

        public SwitchBookChapterRange(int startPage, int endPage, bool selectable)
        {
            StartPage = startPage;
            EndPage = endPage;
            Selectable = selectable;
        }
    }

    public static class SwitchBookColor
    {
        public static bool TryParseHex(string hex, out byte r, out byte g, out byte b, out byte a)
        {
            r = g = b = 0;
            a = 255;
            if (string.IsNullOrWhiteSpace(hex))
                return false;
            string s = hex.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal))
                s = s.Substring(1);
            if (s.Length == 6 || s.Length == 8)
            {
                if (!byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) ||
                    !byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) ||
                    !byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                    return false;
                if (s.Length == 8 && !byte.TryParse(s.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
                    return false;
                return true;
            }
            return false;
        }

        /// <summary>
        /// True when white text provides better visual contrast against the sRGB fill color
        /// than black text (linearized WCAG relative luminance threshold).
        /// </summary>
        public static bool UseWhiteText(byte r, byte g, byte b)
        {
            double lum = 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
            return lum <= 0.24;
        }

        private static double Linearize(byte c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
    }

    /// <summary>
    /// Geometry helpers for keeping Route Map title/hint/logo overlays clear of tracks and switches.
    /// </summary>
    public static class SwitchBookLayout
    {
        /// <summary>
        /// Computes a translation <c>(dx, dy)</c> that moves an overlay bounding box
        /// <c>[minX, maxX] × [minY, maxY]</c> (in RouteMap <c>OuterWrapper</c> local coordinates,
        /// spanning <c>[-mapHalf, +mapHalf]</c>) to a clean track-free spot. Returns <c>(0, 0)</c>
        /// if the original placement is already clear of all tiles.
        /// </summary>
        public static (float Dx, float Dy) ChooseRouteOverlayShift(
            float minX, float minY, float maxX, float maxY,
            IReadOnlyList<(float X, float Y)> tileCenters,
            float mapHalf = 800f, float tileHalf = 24f, float padding = 24f)
        {
            if (tileCenters == null || tileCenters.Count == 0 || maxX <= minX || maxY <= minY)
                return (0f, 0f);

            float halfW = (maxX - minX) * 0.5f;
            float halfH = (maxY - minY) * 0.5f;
            float origCx = (minX + maxX) * 0.5f;
            float origCy = (minY + maxY) * 0.5f;

            float Clearance(float cx, float cy)
            {
                float best = float.MaxValue;
                for (int i = 0; i < tileCenters.Count; i++)
                {
                    (float tx, float ty) = tileCenters[i];
                    float ex = Math.Abs(tx - cx) - (halfW + tileHalf);
                    float ey = Math.Abs(ty - cy) - (halfH + tileHalf);
                    float d = (ex > 0f && ey > 0f)
                        ? (float)Math.Sqrt(ex * ex + ey * ey)
                        : Math.Max(ex, ey);
                    if (d < best) best = d;
                }
                return best;
            }

            if (Clearance(origCx, origCy) >= padding)
                return (0f, 0f);

            const float margin = 40f;
            float loX = -mapHalf + margin + halfW;
            float hiX = mapHalf - margin - halfW;
            float loY = -mapHalf + margin + halfH;
            float hiY = mapHalf - margin - halfH;
            if (loX > hiX) loX = hiX = 0f;
            if (loY > hiY) loY = hiY = 0f;

            float bestCx = origCx;
            float bestCy = origCy;
            float bestScore = float.NegativeInfinity;

            void TryCandidate(float cx, float cy, float centerBonus)
            {
                cx = Math.Max(loX, Math.Min(hiX, cx));
                cy = Math.Max(loY, Math.Min(hiY, cy));
                float clr = Clearance(cx, cy);
                // Prefer placements with >= padding clearance and horizontal symmetry (cx near 0).
                float score = clr + (clr >= padding ? centerBonus : 0f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCx = cx;
                    bestCy = cy;
                }
            }

            // Priority symmetrical placements (bottom-center bay is ideal on horseshoe route maps).
            TryCandidate(0f, -490f, 40f);
            TryCandidate(0f, -420f, 35f);
            TryCandidate(0f, 0f, 25f);
            TryCandidate(0f, 490f, 20f);

            // General 40 px grid scan so any custom map layout finds its clearest open bay.
            for (float cy = loY; cy <= hiY + 0.5f; cy += 40f)
            {
                for (float cx = loX; cx <= hiX + 0.5f; cx += 40f)
                {
                    float sym = Math.Max(0f, 15f - Math.Abs(cx) * 0.04f);
                    TryCandidate(cx, cy, sym);
                }
            }

            return (bestCx - origCx, bestCy - origCy);
        }
    }

    public static class SwitchBookValidation
    {
        public const int CurrentVersion = 1;
        public const int StationGridWidth = 23;
        public const int StationGridHeight = 31;
        public const int MaxStationTabs = 24;

        public static List<string> Validate(SwitchBookData data)
        {
            var errors = new List<string>();
            if (data == null)
            {
                errors.Add("switch-books data is null");
                return errors;
            }
            if (data.Version != CurrentVersion)
                errors.Add($"unsupported switch-books version {data.Version} (expected {CurrentVersion})");

            var switchIds = new HashSet<string>(StringComparer.Ordinal);
            if (data.Switches == null)
            {
                errors.Add("switches list is missing");
            }
            else
            {
                for (int i = 0; i < data.Switches.Count; i++)
                {
                    SwitchBookSwitch sw = data.Switches[i];
                    if (sw == null || string.IsNullOrWhiteSpace(sw.Id))
                    {
                        errors.Add($"switches[{i}] has an empty id");
                        continue;
                    }
                    if (!switchIds.Add(sw.Id))
                        errors.Add($"duplicate switch id '{sw.Id}'");
                    if (!IsFinite(sw.X) || !IsFinite(sw.Y) || !IsFinite(sw.Z))
                        errors.Add($"switch '{sw.Id}' has non-finite coordinates");
                }
            }

            if (data.RouteMap == null)
            {
                errors.Add("routeMap is missing");
            }
            else
            {
                if (data.RouteMap.Grid <= 0 || data.RouteMap.Grid > 128)
                    errors.Add($"routeMap.grid {data.RouteMap.Grid} is out of range (1..128)");
                ValidateTiles(data.RouteMap.Tiles, "routeMap", errors);
                ValidateCells(data.RouteMap.Cells, data.RouteMap.Grid, data.RouteMap.Grid, switchIds, "routeMap", errors);
            }

            if (data.Booklet == null || data.Booklet.Stations == null || data.Booklet.Stations.Count == 0)
            {
                errors.Add("booklet must define at least one station");
            }
            else
            {
                if (data.Booklet.Stations.Count > MaxStationTabs)
                    errors.Add($"booklet has {data.Booklet.Stations.Count} stations (max {MaxStationTabs})");

                var stationCodes = new HashSet<string>(StringComparer.Ordinal);
                var pageNames = new HashSet<string>(StringComparer.Ordinal);
                for (int s = 0; s < data.Booklet.Stations.Count; s++)
                {
                    SwitchBookStation station = data.Booklet.Stations[s];
                    if (station == null)
                    {
                        errors.Add($"booklet.stations[{s}] is null");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(station.Code) || !IsWordToken(station.Code))
                        errors.Add($"booklet.stations[{s}] has invalid code '{station.Code}'");
                    else if (!stationCodes.Add(station.Code))
                        errors.Add($"duplicate station code '{station.Code}'");

                    if (string.IsNullOrWhiteSpace(station.Name))
                        errors.Add($"station '{station.Code}' has an empty name");
                    if (!SwitchBookColor.TryParseHex(station.Color, out _, out _, out _, out _))
                        errors.Add($"station '{station.Code}' has invalid hex color '{station.Color}'");

                    if (station.Pages == null || station.Pages.Count == 0)
                    {
                        errors.Add($"station '{station.Code}' has no pages");
                        continue;
                    }

                    for (int p = 0; p < station.Pages.Count; p++)
                    {
                        SwitchBookPage page = station.Pages[p];
                        string ctx = $"station '{station.Code}' page {p}";
                        if (page == null)
                        {
                            errors.Add($"{ctx} is null");
                            continue;
                        }
                        if (string.IsNullOrWhiteSpace(page.YardId) || !IsWordToken(page.YardId))
                            errors.Add($"{ctx} has invalid yardId '{page.YardId}'");
                        else
                        {
                            string pageName = $"[{station.Code}-{page.YardId}]";
                            if (!pageNames.Add(pageName))
                                errors.Add($"duplicate page name '{pageName}'");
                        }
                        ValidateTiles(page.Tiles, ctx, errors);
                        ValidateCells(page.Cells, StationGridWidth, StationGridHeight, switchIds, ctx, errors);
                    }
                }
            }

            return errors;
        }

        public static List<SwitchBookChapterRange> BuildChapters(SwitchBookBooklet booklet, int leadingPages = 2)
        {
            if (booklet == null) throw new ArgumentNullException(nameof(booklet));
            if (leadingPages < 0) throw new ArgumentOutOfRangeException(nameof(leadingPages));

            var chapters = new List<SwitchBookChapterRange>();
            // Give each leading non-selectable page (Cover, Legend) its own range so
            // DV's ChapterSelector binary search has plenty of iterations even on small maps.
            for (int i = 0; i < leadingPages; i++)
                chapters.Add(new SwitchBookChapterRange(i, i, false));

            int page = leadingPages;
            foreach (SwitchBookStation station in booklet.Stations)
            {
                int count = station.Pages != null ? station.Pages.Count : 0;
                if (count <= 0) continue;
                chapters.Add(new SwitchBookChapterRange(page, page + count - 1, true));
                page += count;
            }
            return chapters;
        }

        private static void ValidateTiles(List<SwitchBookTile> tiles, string context, List<string> errors)
        {
            if (tiles == null) return;
            for (int i = 0; i < tiles.Count; i++)
            {
                SwitchBookTile tile = tiles[i];
                if (tile == null || string.IsNullOrWhiteSpace(tile.Sprite))
                {
                    errors.Add($"{context}: tiles[{i}] has no sprite");
                    continue;
                }
                if (!IsFinite(tile.X) || !IsFinite(tile.Y) || !IsFinite(tile.Rot) ||
                    !IsFinite(tile.ScaleX) || !IsFinite(tile.ScaleY))
                    errors.Add($"{context}: tiles[{i}] ('{tile.Sprite}') has non-finite transform");
                if (!string.IsNullOrEmpty(tile.Color) && !SwitchBookColor.TryParseHex(tile.Color, out _, out _, out _, out _))
                    errors.Add($"{context}: tiles[{i}] has invalid color '{tile.Color}'");
            }
        }

        private static void ValidateCells(List<SwitchBookCell> cells, int width, int height, HashSet<string> switchIds, string context, List<string> errors)
        {
            if (cells == null) return;
            var usedCoords = new HashSet<(int, int)>();
            for (int i = 0; i < cells.Count; i++)
            {
                SwitchBookCell cell = cells[i];
                if (cell == null || string.IsNullOrWhiteSpace(cell.SwitchId))
                {
                    errors.Add($"{context}: cells[{i}] has no switchId");
                    continue;
                }
                if (!switchIds.Contains(cell.SwitchId))
                    errors.Add($"{context}: cell references unknown switch '{cell.SwitchId}'");
                if (cell.X < 0 || cell.X >= width || cell.Y < 0 || cell.Y >= height)
                    errors.Add($"{context}: switch '{cell.SwitchId}' cell ({cell.X}, {cell.Y}) is outside {width}x{height}");
                if (!usedCoords.Add((cell.X, cell.Y)))
                    errors.Add($"{context}: duplicate touch cell ({cell.X}, {cell.Y}) for switch '{cell.SwitchId}'");
            }
        }

        private static bool IsWordToken(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!(char.IsLetterOrDigit(c) || c == '_'))
                    return false;
            }
            return value.Length > 0;
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }

    public sealed class SwitchBookMatchResult
    {
        public Dictionary<string, int> IndexById { get; }
        public string[] IdByIndex { get; }
        public List<string> UnmatchedAuthoredIds { get; }
        public int UnmatchedRuntimeCount { get; }
        public double MaxMatchedDistance { get; }

        public SwitchBookMatchResult(
            Dictionary<string, int> indexById,
            string[] idByIndex,
            List<string> unmatchedAuthoredIds,
            int unmatchedRuntimeCount,
            double maxMatchedDistance)
        {
            IndexById = indexById;
            IdByIndex = idByIndex;
            UnmatchedAuthoredIds = unmatchedAuthoredIds;
            UnmatchedRuntimeCount = unmatchedRuntimeCount;
            MaxMatchedDistance = maxMatchedDistance;
        }
    }

    public static class SwitchBookMatcher
    {
        public const double DefaultMaxDistanceMeters = 3.0;

        /// <summary>
        /// Matches authored switches 1-to-1 against runtime junctions by nearest 3D world-frame
        /// position within <paramref name="maxDistanceMeters"/>. Unmatched runtime junctions get
        /// deterministic fallback IDs (SW-001, SW-002, ...).
        /// </summary>
        public static SwitchBookMatchResult Match(
            IReadOnlyList<SwitchBookSwitch> authored,
            IReadOnlyList<(double X, double Y, double Z)> runtimePositions,
            double maxDistanceMeters = DefaultMaxDistanceMeters)
        {
            if (authored == null) throw new ArgumentNullException(nameof(authored));
            if (runtimePositions == null) throw new ArgumentNullException(nameof(runtimePositions));

            double maxDistSq = maxDistanceMeters * maxDistanceMeters;
            var candidates = new List<(double DistSq, int AuthoredIdx, int RuntimeIdx)>();

            for (int a = 0; a < authored.Count; a++)
            {
                SwitchBookSwitch sw = authored[a];
                for (int r = 0; r < runtimePositions.Count; r++)
                {
                    var pos = runtimePositions[r];
                    double dx = sw.X - pos.X;
                    double dy = sw.Y - pos.Y;
                    double dz = sw.Z - pos.Z;
                    double d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 <= maxDistSq)
                        candidates.Add((d2, a, r));
                }
            }

            candidates.Sort((p, q) =>
            {
                int cmp = p.DistSq.CompareTo(q.DistSq);
                if (cmp != 0) return cmp;
                cmp = p.AuthoredIdx.CompareTo(q.AuthoredIdx);
                return cmp != 0 ? cmp : p.RuntimeIdx.CompareTo(q.RuntimeIdx);
            });

            var matchedAuthored = new bool[authored.Count];
            var matchedRuntime = new bool[runtimePositions.Count];
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            var idByIndex = new string[runtimePositions.Count];
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            double maxMatchedDist = 0.0;

            foreach (var (d2, a, r) in candidates)
            {
                if (matchedAuthored[a] || matchedRuntime[r])
                    continue;
                matchedAuthored[a] = true;
                matchedRuntime[r] = true;
                string id = authored[a].Id;
                indexById[id] = r;
                idByIndex[r] = id;
                usedIds.Add(id);
                double d = Math.Sqrt(d2);
                if (d > maxMatchedDist)
                    maxMatchedDist = d;
            }

            var unmatchedAuthored = new List<string>();
            for (int a = 0; a < authored.Count; a++)
            {
                if (!matchedAuthored[a])
                    unmatchedAuthored.Add(authored[a].Id);
            }

            int unmatchedRuntime = 0;
            int fallbackCounter = 1;
            for (int r = 0; r < runtimePositions.Count; r++)
            {
                if (idByIndex[r] != null)
                    continue;
                unmatchedRuntime++;
                string fallback;
                do
                {
                    fallback = string.Format(CultureInfo.InvariantCulture, "SW-{0:D3}", fallbackCounter++);
                } while (!usedIds.Add(fallback));
                idByIndex[r] = fallback;
            }

            return new SwitchBookMatchResult(indexById, idByIndex, unmatchedAuthored, unmatchedRuntime, maxMatchedDist);
        }
    }

    public readonly struct SwitchBookTabStripResize
    {
        public readonly float NewColliderSizeX;
        public readonly float ShiftLocalX;
        public readonly float HalfSizeX;
        public readonly float HalfSizeZ;

        public SwitchBookTabStripResize(float newColliderSizeX, float shiftLocalX, float halfSizeX, float halfSizeZ)
        {
            NewColliderSizeX = newColliderSizeX;
            ShiftLocalX = shiftLocalX;
            HalfSizeX = halfSizeX;
            HalfSizeZ = halfSizeZ;
        }
    }

    public static class SwitchBookTabStrip
    {
        /// <summary>
        /// Computes the new collider width and local-X shift to change a touchscreen's horizontal
        /// grid count from <paramref name="oldCount"/> to <paramref name="newCount"/> while keeping
        /// cell 0 at the exact same physical position on the booklet. Works for both shrinking and growing.
        /// </summary>
        public static SwitchBookTabStripResize Resize(
            float sectionWidth,
            int oldCount,
            int newCount,
            bool flipHorizontal,
            float oldColliderSizeX,
            float oldColliderSizeZ)
        {
            int delta = newCount - oldCount;
            float newSizeX = oldColliderSizeX + sectionWidth * delta;
            float shiftX = (flipHorizontal ? -1f : 1f) * sectionWidth * delta * 0.5f;
            return new SwitchBookTabStripResize(newSizeX, shiftX, newSizeX * 0.5f, oldColliderSizeZ * 0.5f);
        }
    }
}
