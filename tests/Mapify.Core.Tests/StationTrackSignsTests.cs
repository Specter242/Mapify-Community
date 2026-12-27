using System.Reflection;
using Mapify.Patches;

namespace Mapify.Core.Tests
{
    // Exercise the production prefix against substitutes for the game/Unity boundary.
    public class StationTrackSignsTests
    {
        private static readonly Func<bool> prefix = typeof(StationTrackSignsPatch)
            .GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<bool>>();

        [Fact]
        public void VanillaDoesNotReadACustomMapOrSuppressBoards()
        {
            Map.Maps.IsDefaultMap = true;
            Map.Maps.Current = null;
            Assert.True(prefix());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CustomMapControlsOnlyTheBoardGenerationCall(bool enabled)
        {
            Map.Maps.IsDefaultMap = false;
            Map.Maps.Current = new Map.MapSettings { generateYardTrackSigns = enabled };
            Assert.Equal(enabled, prefix());
        }
    }
}

internal class StationController { }

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method) { }
    }
}

namespace Mapify.Map
{
    internal sealed class MapSettings { public bool generateYardTrackSigns; }
    internal static class Maps
    {
        public static bool IsDefaultMap;
        public static MapSettings Current;
        public static MapSettings LoadedMap => Current ?? throw new InvalidOperationException("No custom map");
    }
}
