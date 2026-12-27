using Mapify.Core;

namespace Mapify.Core.Tests;

public class SpeedLimitUnitsTests
{
    [Theory]
    [InlineData(5, 1)]
    [InlineData(10, 1)]
    [InlineData(15, 2)]
    [InlineData(20, 3)]
    [InlineData(25, 4)]
    [InlineData(30, 4)]
    [InlineData(35, 5)]
    [InlineData(45, 7)]
    public void IntegerTensMatchInstalledRsg(int mph, int tens) => Assert.Equal(tens, SpeedLimitUnits.TensKmh(mph));

    [Fact]
    public void OnlyTheMinimumRepresentableLimitCanExceedPostedSpeed()
    {
        for (int mph = 1; mph <= 99; mph++)
            Assert.True(SpeedLimitUnits.TensKmh(mph) * 10 <= mph * 1.609344 || mph * 1.609344 < 10);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public void InvalidLimitsAreRejected(int mph) => Assert.Throws<ArgumentOutOfRangeException>(() => SpeedLimitUnits.TensKmh(mph));
}
