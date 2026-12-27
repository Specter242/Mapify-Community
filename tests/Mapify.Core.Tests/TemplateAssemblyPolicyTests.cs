using System.Reflection;
using System.Reflection.Emit;
using Mapify.Core;

public class TemplateAssemblyPolicyTests
{
    private static readonly string Managed = Path.GetFullPath(Path.Combine("installation", "DerailValley_Data", "Managed"));
    private static TemplateAssemblyPolicy Policy() => new(Managed, typeof(TemplateAssemblyPolicy).Assembly);

    [Theory]
    [InlineData("Assembly-CSharp.dll")]
    [InlineData("DV.TimeBasedEvents.dll")]
    [InlineData("UnityEngine.CoreModule.dll")]
    [InlineData("Unity.TextMeshPro.dll")]
    [InlineData("I2.Localization.dll")]
    [InlineData("Bolt.Core.Runtime.dll")]
    [InlineData("PsychoseInteractive.NGSS.dll")]
    [InlineData("AwesomeTechnologies.VegetationStudioPro.Runtime.dll")]
    public void ShippedAssembliesAreKeptByLocation(string filename) =>
        Assert.True(Policy().IsShippedLocation(Path.Combine(Managed, filename)));

    [Theory]
    [InlineData("Mods/Example/Example.dll")]
    [InlineData("Mods/DV.Impersonator/DV.Impersonator.dll")]
    [InlineData("Mods/UnityEngine.Impersonator/UnityEngine.Impersonator.dll")]
    [InlineData("DerailValley_Data/Managed/UnityModManager/UnityModManager.dll")]
    [InlineData("DerailValley_Data/Managed-extra/Assembly-CSharp.dll")]
    [InlineData("DerailValley_Data/Managed/../Other/Assembly-CSharp.dll")]
    public void ModAndSiblingLocationsAreNotShipped(string relative) =>
        Assert.False(Policy().IsShippedLocation(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Managed)!)!, relative)));

    [Theory]
    [InlineData("")]
    [InlineData("DV.Missing.dll")]
    public void UnknownProvenanceIsNotTrusted(string location) => Assert.False(Policy().IsShippedLocation(location));

    [Fact]
    public void ActualMapifyAssemblyIsKeptOutsideManaged() => Assert.True(Policy().IsAllowed(typeof(TemplateAssemblyPolicy).Assembly));

    [Fact]
    public void DynamicAssemblyCannotImpersonateMapifyOrUnity()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Mapify"), AssemblyBuilderAccess.Run);
        Assert.False(Policy().IsAllowed(assembly));
        Assert.False(Policy().IsAllowed(typeof(TemplateAssemblyPolicyTests).Assembly));
    }

    [Fact]
    public void AssemblyLoadedFromBytesWithNoLocationIsNotTrustedUnlessExplicitlyOwned()
    {
        var assembly = Assembly.Load(File.ReadAllBytes(typeof(TemplateAssemblyPolicy).Assembly.Location));
        Assert.Empty(assembly.Location);
        Assert.False(Policy().IsAllowed(assembly));
        Assert.True(new TemplateAssemblyPolicy(Managed, assembly).IsAllowed(assembly));
    }
}
