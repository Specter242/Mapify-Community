using System;
using System.Collections.Generic;
using System.IO;
using Mapify.Core;
using Xunit;

namespace Mapify.Core.Tests
{
    public sealed class CustomBookletsTests : IDisposable
    {
        private readonly string tempDir;

        public CustomBookletsTests()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "mapify-booklets-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }

        [Fact]
        public void MissingBookletsFolderReturnsEmpty()
        {
            CustomBookletManifest manifest = CustomBooklets.Resolve(tempDir, null, null, null);
            Assert.False(manifest.HasRouteMap);
            Assert.False(manifest.HasSchematicBooklet);
            Assert.Empty(manifest.Chapters);
        }

        [Fact]
        public void ResolvesValidRouteMapAndSchematicWithChapters()
        {
            string booklets = Path.Combine(tempDir, "booklets");
            string schem = Path.Combine(booklets, "schematic");
            Directory.CreateDirectory(schem);
            File.WriteAllBytes(Path.Combine(booklets, "route-map.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(schem, "page_00.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(schem, "page_01.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(schem, "page_02.png"), new byte[] { 1 });

            var chapters = new[]
            {
                new BookletChapterSpec(0, 0, false),
                new BookletChapterSpec(1, 2, true),
            };
            var warnings = new List<string>();
            CustomBookletManifest manifest = CustomBooklets.Resolve(
                tempDir,
                "route-map.png",
                new[] { "schematic/page_00.png", "schematic/page_01.png", "schematic/page_02.png" },
                chapters,
                warnings.Add);

            Assert.Empty(warnings);
            Assert.True(manifest.HasRouteMap);
            Assert.True(manifest.HasSchematicBooklet);
            Assert.Equal(3, manifest.SchematicPagePaths.Count);
            Assert.Equal(2, manifest.Chapters.Count);
            Assert.Equal(1, manifest.SelectableChapterCount);
        }

        [Fact]
        public void RejectsPathTraversalOutsideBookletsDirectory()
        {
            string booklets = Path.Combine(tempDir, "booklets");
            Directory.CreateDirectory(booklets);
            File.WriteAllBytes(Path.Combine(tempDir, "escape.png"), new byte[] { 1 });

            var warnings = new List<string>();
            CustomBookletManifest manifest = CustomBooklets.Resolve(
                tempDir,
                "../escape.png",
                new[] { "../escape.png" },
                null,
                warnings.Add);

            Assert.False(manifest.HasRouteMap);
            Assert.False(manifest.HasSchematicBooklet);
            Assert.Equal(2, warnings.Count);
        }

        [Fact]
        public void NonContiguousChaptersFallBackToSingleNonSelectableChapter()
        {
            string booklets = Path.Combine(tempDir, "booklets");
            Directory.CreateDirectory(booklets);
            File.WriteAllBytes(Path.Combine(booklets, "p0.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(booklets, "p1.png"), new byte[] { 1 });

            var badChapters = new[]
            {
                new BookletChapterSpec(0, 0, false),
                new BookletChapterSpec(2, 2, true), // gap at page 1
            };
            var warnings = new List<string>();
            CustomBookletManifest manifest = CustomBooklets.Resolve(
                tempDir,
                null,
                new[] { "p0.png", "p1.png" },
                badChapters,
                warnings.Add);

            Assert.True(manifest.HasSchematicBooklet);
            Assert.Single(manifest.Chapters);
            Assert.Equal(new BookletChapterSpec(0, 1, false), manifest.Chapters[0]);
            Assert.Equal(0, manifest.SelectableChapterCount);
            Assert.NotEmpty(warnings);
        }

        [Fact]
        public void MissingSchematicPageDisablesSchematicWhileKeepingRouteMap()
        {
            string booklets = Path.Combine(tempDir, "booklets");
            Directory.CreateDirectory(booklets);
            File.WriteAllBytes(Path.Combine(booklets, "route-map.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(booklets, "p0.png"), new byte[] { 1 });

            var warnings = new List<string>();
            CustomBookletManifest manifest = CustomBooklets.Resolve(
                tempDir,
                "route-map.png",
                new[] { "p0.png", "missing.png" },
                null,
                warnings.Add);

            Assert.True(manifest.HasRouteMap);
            Assert.False(manifest.HasSchematicBooklet);
            Assert.NotEmpty(warnings);
        }

        [Fact]
        public void GrantPolicyOffersSeparateBookletsOnceOnCustomMapsWithSwitchBooks()
        {
            string[] standardKit = { "CommsRadio", "Map", "RouteMap", "MapSchematic", "wallet" };

            Assert.True(CustomBookletGrantPolicy.ShouldOfferItem(true, true, true, false, standardKit, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(false, true, true, false, standardKit, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(true, false, true, false, standardKit, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(true, true, false, false, standardKit, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(true, true, true, true, standardKit, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(true, true, true, false, new[] { "wallet" }, "Mapify_FreightGuide"));
            Assert.False(CustomBookletGrantPolicy.ShouldOfferItem(true, true, true, false, new[] { "MapSchematic", "Mapify_FreightGuide" }, "Mapify_FreightGuide"));
        }
    }
}
