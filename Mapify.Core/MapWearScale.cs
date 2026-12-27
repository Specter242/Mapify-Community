using System;

namespace Mapify.Core
{
    /// <summary>
    /// Scales Derail Valley's passive running wear (wheels/bogies stress and braking,
    /// steam passive wear per revolution, diesel and traction-motor normal RPM wear)
    /// to the loaded custom map's world span.
    ///
    /// Uses the same <c>16.384 km / max(worldSizeX, worldSizeZ)</c> ratio clamped to
    /// <c>[0.10, 1.00]</c> so stock and smaller maps stay at
    /// 100%, while a 32.768 km map runs passive wear at 50%.
    /// Acute abuse/crash damage (wheelslip, wheelslide, overrev, no oil, overheating,
    /// water in cylinders, collisions, derailments) is never scaled.
    /// </summary>
    public static class MapWearScale
    {
        public const float StockWorldSizeMeters = 16384f;
        public const float MinScale = 0.10f;
        public const float MaxScale = 1.0f;

        public static float Factor(float worldSizeX, float worldSizeZ)
        {
            float span = Math.Max(worldSizeX, worldSizeZ);
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= StockWorldSizeMeters)
                return MaxScale;

            float ratio = StockWorldSizeMeters / span;
            if (ratio < MinScale)
                return MinScale;
            if (ratio > MaxScale)
                return MaxScale;
            return ratio;
        }

        public static float ScaleFor(bool isDefaultMap, float worldSizeX, float worldSizeZ)
        {
            return isDefaultMap ? MaxScale : Factor(worldSizeX, worldSizeZ);
        }
    }
}
