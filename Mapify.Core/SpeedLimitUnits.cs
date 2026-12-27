using System;

namespace Mapify.Core
{
    /// <summary>DV/RSG sign text is a positive integer in tens of km/h.</summary>
    public static class SpeedLimitUnits
    {
        public static int TensKmh(int mph)
        {
            if (mph <= 0 || mph > 99) throw new ArgumentOutOfRangeException(nameof(mph));
            // RSG rejects zero and fractional text. Below 10 km/h the smallest
            // representable positive limit is 10; all other values round down.
            return Math.Max(1, (int)Math.Floor(mph * 1.609344 / 10));
        }
    }
}
