using Mapify.Core;
using Xunit;

namespace Mapify.Core.Tests
{
    public class MapWearScaleTests
    {
        [Fact]
        public void StockMapAndSmallerMapsStayAtOne()
        {
            Assert.Equal(1.0f, MapWearScale.Factor(16384f, 16384f), 6);
            Assert.Equal(1.0f, MapWearScale.Factor(12288f, 12288f), 6);
            Assert.Equal(1.0f, MapWearScale.Factor(0f, 0f), 6);
            Assert.Equal(1.0f, MapWearScale.Factor(-1000f, 1000f), 6);
            Assert.Equal(1.0f, MapWearScale.Factor(float.NaN, 16384f), 6);
            Assert.Equal(1.0f, MapWearScale.Factor(float.PositiveInfinity, 16384f), 6);
        }

        [Fact]
        public void QuadruplingWorldSizeQuartersWear()
        {
            float scale = MapWearScale.Factor(65536f, 65536f);
            Assert.Equal(16384f / 65536f, scale, 6);
            Assert.Equal(0.25f, scale);
        }

        [Fact]
        public void LargerSideWinsOnNonSquareWorlds()
        {
            Assert.Equal(16384f / 32768f, MapWearScale.Factor(16384f, 32768f), 6);
            Assert.Equal(16384f / 32768f, MapWearScale.Factor(32768f, 16384f), 6);
        }

        [Fact]
        public void HugeMapsFloorAtTenPercent()
        {
            Assert.Equal(MapWearScale.MinScale, MapWearScale.Factor(250000f, 250000f), 6);
            Assert.Equal(MapWearScale.MinScale, MapWearScale.Factor(1_000_000f, 1_000_000f), 6);
        }

        [Fact]
        public void DefaultMapFlagAlwaysForcesStockScale()
        {
            Assert.Equal(1.0f, MapWearScale.ScaleFor(true, 65536f, 65536f), 6);
            Assert.Equal(16384f / 65536f, MapWearScale.ScaleFor(false, 65536f, 65536f), 6);
        }
    }
}
