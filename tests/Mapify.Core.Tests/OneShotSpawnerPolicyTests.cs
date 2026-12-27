using Mapify.Core;
using Xunit;

namespace Mapify.Core.Tests
{
    public sealed class OneShotSpawnerPolicyTests
    {
        [Theory]
        [InlineData("Starter [Once]", true)]
        [InlineData("[ONCE] Starter", true)]
        [InlineData("Starter Once", false)]
        [InlineData("[OnceMore]", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void RequiresExplicitTagOnSpawner(string objectName, bool expected)
        {
            Assert.Equal(expected, OneShotSpawnerPolicy.IsOneShotSpawner(objectName));
        }

        [Fact]
        public void KeysAreScopedToEachTrack()
        {
            Assert.Equal(OneShotSpawnerPolicy.SaveKey("Track A"), OneShotSpawnerPolicy.SaveKey(" Track A "));
            Assert.NotEqual(OneShotSpawnerPolicy.SaveKey("Track A"), OneShotSpawnerPolicy.SaveKey("Track B"));
        }

        [Fact]
        public void AllowsSingleSpawnOnFreshCareerSaveOnly()
        {
            Assert.False(OneShotSpawnerPolicy.ShouldSuppress(alreadyMarkedInSave: false, spawnedThisSession: false, loadedLocoCountAtStart: 0));
            Assert.True(OneShotSpawnerPolicy.ShouldSuppress(alreadyMarkedInSave: true, spawnedThisSession: false, loadedLocoCountAtStart: 0));
            Assert.True(OneShotSpawnerPolicy.ShouldSuppress(alreadyMarkedInSave: false, spawnedThisSession: true, loadedLocoCountAtStart: 0));
            Assert.True(OneShotSpawnerPolicy.ShouldSuppress(alreadyMarkedInSave: false, spawnedThisSession: false, loadedLocoCountAtStart: 1));
        }
    }
}
