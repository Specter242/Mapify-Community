#nullable enable

using System.Text.RegularExpressions;

namespace Mapify.Core.Tests;

/// <summary>
/// Source rules that keep the player log free of Unity's temporary-allocation errors
/// ("deleting an allocation that is older than its permitted lifetime of 4 frames",
/// "JobTempAlloc has allocations that are more than 4 frames old"). Both come from memory
/// that must be released within four frames: Allocator.TempJob native arrays, and the
/// per-draw data of Graphics.DrawMesh* calls queued for a camera, which stays allocated
/// until that camera renders.
/// </summary>
public class RenderingRulesTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Mapify.sln")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("Mapify.sln not found above the test directory");
    }

    private static IEnumerable<string> Sources(params string[] folders)
    {
        string root = Root();
        foreach (string folder in folders)
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/")) continue;
                yield return rel;
            }
    }

    [Fact]
    public void NoTempJobAllocations()
    {
        // Anything that can outlive a frame (cell building spread over frames, a paused game)
        // must use Allocator.Persistent and dispose explicitly; Allocator.Temp stays in a frame.
        var offenders = Sources("Mapify", "MapifyEditor", "Mapify.Core")
            .Where(f => File.ReadAllText(Path.Combine(Root(), f)).Contains("Allocator.TempJob"))
            .ToList();
        Assert.True(offenders.Count == 0, "Allocator.TempJob in: " + string.Join(", ", offenders));
    }

    [Fact]
    public void OnlyTheVegetationRenderersDraw()
    {
        var drawing = Sources("Mapify", "MapifyEditor", "Mapify.Core")
            .Where(f => Regex.IsMatch(File.ReadAllText(Path.Combine(Root(), f)), @"Graphics\.Draw(Mesh|Procedural)\w*\s*\("))
            .OrderBy(f => f)
            .ToList();
        Assert.Equal(new[] { "MapifyEditor/Vegetation/GrassRenderer.cs", "MapifyEditor/Vegetation/TreeRenderer.cs" }, drawing);
    }

    [Theory]
    [InlineData("Mapify/Components/TerrainTreeRendering.cs", "trees")]
    [InlineData("Mapify/Components/TerrainGrassRendering.cs", "grass")]
    public void RuntimeDrawsOnlyFromTheCameraPreCull(string file, string field)
    {
        // Draws queued for a camera that does not render that frame (the game paused in the
        // background, a loading screen) are kept until it renders again, several frames later.
        string text = File.ReadAllText(Path.Combine(Root(), file));
        Assert.Contains("Camera.onPreCull += OnCameraPreCull", text);
        Assert.Contains("Camera.onPreCull -= OnCameraPreCull", text);
        var calls = Regex.Matches(text, $@"\b{field}\.Render\(");
        Assert.NotEmpty(calls);
        foreach (Match call in calls)
        {
            // The method that contains the call: the last method declaration before it.
            var declarations = Regex.Matches(text[..call.Index], @"(private|public|internal|protected)\s+[\w<>\[\]]+\s+(\w+)\s*\(");
            Assert.Equal("OnCameraPreCull", declarations[^1].Groups[2].Value);
        }
    }

    [Fact]
    public void TreeFlushDiscardsDestroyedMeshesBeforeDrawing()
    {
        // Unity's overloaded equality also detects a destroyed native mesh.
        string text = File.ReadAllText(Path.Combine(Root(), "MapifyEditor/Vegetation/TreeRenderer.cs"));
        int flush = text.IndexOf("private void Flush(", StringComparison.Ordinal);
        int draw = text.IndexOf("mesh.subMeshCount", flush, StringComparison.Ordinal);
        Assert.Matches(@"if\s*\(mesh == null\)\s*\{\s*batch\.Count = 0;\s*return;\s*\}", text[flush..draw]);
    }

    [Theory]
    [InlineData("Mapify/SceneInitializers/Terrain/TerrainGridSetup.cs", "ApplyImmediate")]
    [InlineData("Mapify/Components/TerrainTreeRendering.cs", "OnCameraPreCull")]
    [InlineData("Mapify/Components/TerrainGrassRendering.cs", "OnCameraPreCull")]
    public void TerrainCallbacksStopWhenMapIsUnregistered(string file, string callback)
    {
        var text = File.ReadAllText(Path.Combine(Root(), file));
        foreach (string method in new[] { "LateUpdate", callback })
            Assert.Matches($@"void {method}\([^)]*\)\s*\{{\s*(?://[^\n]*\s*)?if \(Maps\.IsDefaultMap", text);
    }

    [Fact]
    public void GrassSkipsDestroyedDrawAssetsBeforeCountingTheCell()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "MapifyEditor/Vegetation/GrassRenderer.cs"));
        int submit = text.IndexOf("private void SubmitDrawQueue(", StringComparison.Ordinal);
        int count = text.IndexOf("stats.CellsDrawn++", submit, StringComparison.Ordinal);
        Assert.Contains("if (p.Mesh == null || p.Material == null) continue;", text[submit..count]);
    }

    [Fact]
    public void GrassPackGroupsNeverIndexesPastLayerTop()
    {
        // Reused synchronous bucket arrays can be larger than a later tile's prototype count;
        // PackGroups must clamp iteration to layerTop.Length and Build must clear all reused buckets.
        string text = File.ReadAllText(Path.Combine(Root(), "MapifyEditor/Vegetation/GrassRenderer.cs"));
        Assert.Contains("Math.Min(layerBuckets.Length, layerTop.Length)", text);
        Assert.Contains("for (int i = 0; i < buckets.Length; i++) buckets[i]?.Clear();", text);
    }
}
