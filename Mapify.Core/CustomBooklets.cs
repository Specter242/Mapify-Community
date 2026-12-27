using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mapify.Core
{
    public readonly struct BookletChapterSpec : IEquatable<BookletChapterSpec>
    {
        public int StartingPage { get; }
        public int EndingPage { get; }
        public bool AllowChapterSelector { get; }

        public BookletChapterSpec(int startingPage, int endingPage, bool allowChapterSelector)
        {
            StartingPage = startingPage;
            EndingPage = endingPage;
            AllowChapterSelector = allowChapterSelector;
        }

        public bool Equals(BookletChapterSpec other) =>
            StartingPage == other.StartingPage &&
            EndingPage == other.EndingPage &&
            AllowChapterSelector == other.AllowChapterSelector;

        public override bool Equals(object obj) => obj is BookletChapterSpec other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StartingPage;
                hash = (hash * 397) ^ EndingPage;
                hash = (hash * 397) ^ (AllowChapterSelector ? 1 : 0);
                return hash;
            }
        }
    }

    public sealed class CustomBookletManifest
    {
        public string RouteMapPath { get; }
        public IReadOnlyList<string> SchematicPagePaths { get; }
        public IReadOnlyList<BookletChapterSpec> Chapters { get; }
        public int SelectableChapterCount { get; }

        public bool HasRouteMap => !string.IsNullOrEmpty(RouteMapPath);
        public bool HasSchematicBooklet => SchematicPagePaths.Count > 0;

        public CustomBookletManifest(
            string routeMapPath,
            IReadOnlyList<string> schematicPagePaths,
            IReadOnlyList<BookletChapterSpec> chapters)
        {
            RouteMapPath = routeMapPath;
            SchematicPagePaths = schematicPagePaths ?? Array.Empty<string>();
            Chapters = chapters ?? Array.Empty<BookletChapterSpec>();
            SelectableChapterCount = Chapters.Count(c => c.AllowChapterSelector);
        }

        public static readonly CustomBookletManifest Empty = new CustomBookletManifest(null, Array.Empty<string>(), Array.Empty<BookletChapterSpec>());
    }

    /// <summary>
    /// Pure-logic resolution and validation for optional custom-map booklets stored under
    /// <c>&lt;mapDir&gt;/booklets/</c>. Rejects path traversal outside the booklets folder,
    /// missing page files, and non-contiguous chapter ranges.
    /// </summary>
    public static class CustomBooklets
    {
        public const string BookletsSubdir = "booklets";
        public const string DefaultRouteMapFile = "route-map.png";
        public const string ManifestFile = "schematic.json";

        /// <summary>
        /// Resolve and validate booklet file paths and chapters from parsed manifest fields.
        /// Any invalid or missing booklet section is safely omitted while valid sections still load.
        /// </summary>
        public static CustomBookletManifest Resolve(
            string mapDirectory,
            string routeMapRelativePath,
            IReadOnlyList<string> schematicRelativePaths,
            IReadOnlyList<BookletChapterSpec> chapters,
            Action<string> warn = null)
        {
            if (string.IsNullOrEmpty(mapDirectory))
                return CustomBookletManifest.Empty;

            string bookletsRoot = Path.GetFullPath(Path.Combine(mapDirectory, BookletsSubdir));
            if (!Directory.Exists(bookletsRoot))
                return CustomBookletManifest.Empty;

            string routeRel = string.IsNullOrWhiteSpace(routeMapRelativePath) ? DefaultRouteMapFile : routeMapRelativePath;
            string routeFull = TryResolveContainedFile(bookletsRoot, routeRel, warn, "routeMap");

            var pagePaths = new List<string>();
            if (schematicRelativePaths != null && schematicRelativePaths.Count > 0)
            {
                bool allPagesValid = true;
                foreach (string rel in schematicRelativePaths)
                {
                    string resolved = TryResolveContainedFile(bookletsRoot, rel, warn, "schematic page");
                    if (resolved == null)
                    {
                        allPagesValid = false;
                        break;
                    }
                    pagePaths.Add(resolved);
                }
                if (!allPagesValid)
                    pagePaths.Clear();
            }

            IReadOnlyList<BookletChapterSpec> validChapters = Array.Empty<BookletChapterSpec>();
            if (pagePaths.Count > 0)
            {
                if (chapters != null && chapters.Count > 0 && ValidateChapters(chapters, pagePaths.Count, warn))
                    validChapters = chapters.ToArray();
                else
                    validChapters = new[] { new BookletChapterSpec(0, pagePaths.Count - 1, false) };
            }

            return new CustomBookletManifest(routeFull, pagePaths, validChapters);
        }

        public static bool ValidateChapters(IReadOnlyList<BookletChapterSpec> chapters, int pageCount, Action<string> warn = null)
        {
            if (chapters == null || chapters.Count == 0 || pageCount <= 0)
                return false;

            int expectedStart = 0;
            for (int i = 0; i < chapters.Count; i++)
            {
                BookletChapterSpec ch = chapters[i];
                if (ch.StartingPage != expectedStart || ch.EndingPage < ch.StartingPage || ch.EndingPage >= pageCount)
                {
                    warn?.Invoke($"Custom schematic booklet chapter {i} ({ch.StartingPage}..{ch.EndingPage}) is not contiguous for {pageCount} pages; ignoring chapters.");
                    return false;
                }
                expectedStart = ch.EndingPage + 1;
            }

            if (expectedStart != pageCount)
            {
                warn?.Invoke($"Custom schematic booklet chapters end at page {expectedStart - 1}, expected {pageCount - 1}; ignoring chapters.");
                return false;
            }

            return true;
        }

        private static string TryResolveContainedFile(string bookletsRoot, string relativePath, Action<string> warn, string label)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                return null;

            string full = Path.GetFullPath(Path.Combine(bookletsRoot, relativePath));
            string prefix = bookletsRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? bookletsRoot
                : bookletsRoot + Path.DirectorySeparatorChar;

            if (!full.StartsWith(prefix, StringComparison.Ordinal))
            {
                warn?.Invoke($"Custom booklet {label} path '{relativePath}' escapes '{BookletsSubdir}'; ignoring.");
                return null;
            }

            if (!File.Exists(full))
            {
                if (label != "routeMap")
                    warn?.Invoke($"Custom booklet {label} file not found: '{full}'.");
                return null;
            }

            return full;
        }
    }

    /// <summary>
    /// Decides whether to grant a separate physical custom booklet item once per save
    /// when a custom map ships both interactive switch books and static booklets.
    /// </summary>
    public static class CustomBookletGrantPolicy
    {
        public static bool HasStandardMapKit(IEnumerable<string> startingPrefabNames)
        {
            if (startingPrefabNames == null)
                return false;
            foreach (string name in startingPrefabNames)
            {
                if (name == "RouteMap" || name == "MapSchematic" || name == "Map")
                    return true;
            }
            return false;
        }

        public static bool ShouldOfferItem(
            bool isCustomMap,
            bool hasSwitchBooks,
            bool assetAvailable,
            bool alreadyGiven,
            IEnumerable<string> startingPrefabNames,
            string targetPrefabName)
        {
            if (!isCustomMap || !hasSwitchBooks || !assetAvailable || alreadyGiven)
                return false;
            if (!HasStandardMapKit(startingPrefabNames))
                return false;
            foreach (string name in startingPrefabNames)
            {
                if (name == targetPrefabName)
                    return false;
            }
            return true;
        }
    }
}
