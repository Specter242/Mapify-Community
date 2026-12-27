using System;

namespace Mapify.Core
{
    /// <summary>
    /// Engine-independent placement math for Mapify's instanced terrain grass
    /// (Mapify.Editor.GrassRenderer). A terrain's detail layers hold a density level
    /// from 0 to <see cref="MaxValue"/> per detail cell and prototype; the renderer
    /// turns the cells near the camera into instances with these functions, so the
    /// same cell always grows the same plants, on every machine and after every
    /// floating-origin shift. Derail Valley's own grass (Vegetation Studio Pro) is
    /// scaled by the game's vegetation quality setting; <see cref="DistanceScale"/>
    /// and <see cref="DensityScale"/> follow the same table.
    /// This file is compiled into Mapify.Core (tested) and linked into MapifyEditor.
    /// </summary>
    public static class GrassPlacement
    {
        /// <summary>Highest detail value; Unity terrain detail layers hold 0 to 15 per cell here.</summary>
        public const int MaxValue = 15;

        /// <summary>Upper limit of instances one cell may grow for one prototype.</summary>
        public const int MaxPerCell = 64;

        /// <summary>
        /// Pack variation and the terrain tangent plane into the existing float. Each byte
        /// uses 1..255, so flat and zero variation are exact and the packed value always
        /// exceeds the legacy [-1,1] range. The shader can still read an older renderer.
        /// </summary>
        public static float PackSlope(float variation, float dx, float dz)
        {
            int EncodeByte(float value) => (int)(128.5f + 127f * Math.Min(1f, Math.Max(-1f, value)));
            return EncodeByte(variation) | (EncodeByte(dx) << 8) | (EncodeByte(dz) << 16);
        }

        /// <summary>
        /// Jitter a low-discrepancy R2 sequence in a dense detail cell. Shift and
        /// reflect it per cell so nearby tufts share the available ground without
        /// forming rows. The old random samples provide the sub-cell jitter.
        /// </summary>
        public static void Spread(uint seed, int index, ref float x, ref float z)
        {
            // Reciprocals of the plastic constant and its square, modulo one.
            // Use a new hash so placement is independent of fractional rounding.
            uint phase = Next(seed);
            float u = (phase & 65535u) / 65536f + index * 0.75487767f + x * 0.10f;
            float v = (phase >> 16) / 65536f + index * 0.56984029f + z * 0.10f;
            u -= (int)u;
            v -= (int)v;
            x = (seed & 1u) == 0 ? u : v;
            z = (seed & 1u) == 0 ? v : u;
        }

        /// <summary>
        /// Expected instances in a cell of <paramref name="cellArea"/> m² at detail
        /// <paramref name="value"/>: <paramref name="maxDensity"/> (per m², at the
        /// highest value) times (value / 15)². The square gives low densities (sparse
        /// wildflowers) fine steps while dense grass still fits 4 bits.
        /// </summary>
        public static float Expected(int value, float maxDensity, float cellArea)
        {
            if (value <= 0 || !(maxDensity > 0) || !(cellArea > 0)) return 0f;
            float level = Math.Min(value, MaxValue) / (float)MaxValue;
            return maxDensity * level * level * cellArea;
        }

        /// <summary>
        /// The detail value whose <see cref="Expected"/> density is closest to
        /// <paramref name="density"/> (per m²): round(15 × sqrt(density / maxDensity)).
        /// </summary>
        public static int Encode(float density, float maxDensity)
        {
            if (!(density > 0) || !(maxDensity > 0)) return 0;
            double v = Math.Round(MaxValue * Math.Sqrt(density / maxDensity));
            return v >= MaxValue ? MaxValue : (int)v;
        }

        /// <summary>
        /// Instances a cell grows: the expected count scaled by <paramref name="density"/>
        /// (quality), rounded up with probability equal to its fraction using the
        /// cell's own uniform <paramref name="u"/> in [0, 1), so the mean over many cells
        /// is exact. At most <see cref="MaxPerCell"/>.
        /// </summary>
        public static int Count(int value, float maxDensity, float cellArea, float density, float u)
        {
            if (!(density > 0)) return 0;
            double expected = Expected(value, maxDensity, cellArea) * (double)density;
            int n = (int)Math.Floor(expected + u);
            return n < 0 ? 0 : n > MaxPerCell ? MaxPerCell : n;
        }

        /// <summary>
        /// A 32-bit hash of a detail cell, a prototype (layer) and an instance index,
        /// salted per terrain tile (identical on every machine).
        /// </summary>
        public static uint Hash(int x, int z, int layer, int index, int salt)
        {
            unchecked
            {
                uint h = (uint)salt * 0x9E3779B1u;
                h = Mix(h ^ (uint)x * 0x85EBCA77u);
                h = Mix(h ^ (uint)z * 0xC2B2AE3Du);
                h = Mix(h ^ (uint)layer * 0x27D4EB2Fu);
                h = Mix(h ^ (uint)index * 0x165667B1u);
                return h;
            }
        }

        /// <summary>The next value of a hash chain (each call gives a new independent value).</summary>
        public static uint Next(uint h)
        {
            unchecked
            {
                return Mix(h + 0x9E3779B9u);
            }
        }

        /// <summary>A hash as a uniform in [0, 1).</summary>
        public static float Unit(uint h) => (h >> 8) / 16777216f;

        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>
        /// Draw distance factor for Derail Valley's vegetation quality index (OFF,
        /// MEGA_LOW, VERY_LOW, LOW, MEDIUM, HIGH, VERY_HIGH, ULTRA_HIGH): the game's
        /// Vegetation Studio plant distance (0, 0, 60, 80, 100, 150, 200, 250 m)
        /// relative to HIGH. OFF and MEGA_LOW draw no grass.
        /// </summary>
        public static float DistanceScale(int quality)
        {
            float[] plantDistance = { 0f, 0f, 60f, 80f, 100f, 150f, 200f, 250f };
            return plantDistance[Clamp(quality, 0, plantDistance.Length - 1)] / 150f;
        }

        /// <summary>
        /// Density factor for the vegetation quality index: the game's Vegetation
        /// Studio grass density (OFF and MEGA_LOW 0, VERY_LOW 0.7, LOW 0.8, MEDIUM 0.9,
        /// HIGH and above 1).
        /// </summary>
        public static float DensityScale(int quality)
        {
            float[] grassDensity = { 0f, 0f, 0.7f, 0.8f, 0.9f, 1f, 1f, 1f };
            return grassDensity[Clamp(quality, 0, grassDensity.Length - 1)];
        }

        /// <summary>
        /// Pixel coverage (0 hidden .. 1 full) of an instance <paramref name="distance"/>
        /// from the camera, for a prototype drawn to <paramref name="range"/>. Like
        /// Vegetation Studio's distance falloff, instances thin out beyond
        /// <paramref name="falloffStart"/> of the range: each instance's own
        /// <paramref name="key"/> in [0, 1) sets where between there and the range it
        /// leaves, and its coverage fades over the last <paramref name="shrink"/>
        /// meters before that, so the edge of the grass is a soft, thinning band.
        /// The shader Mapify/Grass computes the same per vertex.
        /// </summary>
        public static float Visible(float distance, float range, float falloffStart, float key, float shrink)
        {
            if (!(range > 0)) return 0f;
            float start = Clamp01(falloffStart);
            float end = range * (start + (1 - start) * (1 - Clamp01(key)));
            if (!(shrink > 0)) return distance < end ? 1f : 0f;
            float t = (end - distance) / shrink;
            return t <= 0 ? 0f : t >= 1 ? 1f : t;
        }

        /// <summary>
        /// Highest key bucket index in [0, <paramref name="buckets"/> - 1] that can hold an
        /// instance with <see cref="Visible"/> &gt; 0 at distance at least
        /// <paramref name="minDistance"/>, or -1 if no instance in the group can be visible.
        /// Bucket <c>i</c> stores instances with <c>key</c> in <c>[i/buckets, (i+1)/buckets)</c>.
        /// </summary>
        public static int MaxKeyBucket(float minDistance, float range, float falloffStart, int buckets)
        {
            if (!(range > 0f) || minDistance >= range || buckets <= 0) return -1;
            float start = Clamp01(falloffStart);
            float falloffDist = range * start;
            if (minDistance <= falloffDist || start >= 1f) return buckets - 1;
            float maxKey = (range - minDistance) / (range - falloffDist);
            if (!(maxKey > 0f)) return -1;
            int b = (int)Math.Ceiling(maxKey * buckets) - 1;
            return b < 0 ? 0 : b >= buckets ? buckets - 1 : b;
        }

        /// <summary>Number of horizontal compass octants used for front-to-back plant sorting.</summary>
        public const int SortOctants = 8;

        private const float InvSqrt2 = 0.70710678f;
        private static readonly float[] OctantDx = { 1f, InvSqrt2, 0f, -InvSqrt2, -1f, -InvSqrt2, 0f, InvSqrt2 };
        private static readonly float[] OctantDz = { 0f, InvSqrt2, 1f, InvSqrt2, 0f, -InvSqrt2, -1f, -InvSqrt2 };

        /// <summary>
        /// Quantize a horizontal camera forward vector (<paramref name="fx"/>, <paramref name="fz"/>)
        /// into the nearest of <see cref="SortOctants"/> compass octants (0..7, 45° spacing).
        /// </summary>
        public static int HorizontalOctant(float fx, float fz)
        {
            if (fx * fx + fz * fz < 1e-12f) return 0;
            double angle = Math.Atan2(fz, fx);
            int oct = (int)Math.Floor((angle + Math.PI / 8.0) / (Math.PI / 4.0));
            return ((oct % SortOctants) + SortOctants) % SortOctants;
        }

        /// <summary>Unit horizontal direction for compass octant <paramref name="octant"/> (0..7).</summary>
        public static void OctantDirection(int octant, out float dx, out float dz)
        {
            int idx = ((octant % SortOctants) + SortOctants) % SortOctants;
            dx = OctantDx[idx];
            dz = OctantDz[idx];
        }

        /// <summary>
        /// Extra depth (m) to sink an instance of footprint radius <paramref name="radius"/>
        /// on ground of gradient <paramref name="slope"/> (rise over run), so its downhill
        /// edge does not float: <paramref name="baseSink"/> plus slope times radius, at
        /// most <paramref name="limit"/>.
        /// </summary>
        public static float Sink(float slope, float radius, float baseSink, float limit)
        {
            float s = baseSink + Math.Abs(slope) * Math.Max(radius, 0f);
            return s > limit ? limit : s;
        }

        /// <summary>
        /// Conservative world-space bounds padding (m) around a prototype's root positions
        /// accounting for mesh XZ radius, mesh Y range, max instance height/width, seasonal scale,
        /// lean (variation + card atlas), wind sway/flutter, and conforming terrain slope shear.
        /// Assumes per-instance tip height <c>root.y + meshMaxY * max(1, maxSeasonHeight) * height</c>
        /// is already tracked when computing the upper Y bound.
        /// </summary>
        public static void BoundsPadding(
            float meshRadiusXZ, float meshMinY, float meshMaxY,
            float maxHeight, float maxWidthRatio,
            float maxSeasonHeight, float maxSeasonWidth,
            bool hasCardAtlas, bool conform,
            float windBend, float windFlutter, float maxWindStrength,
            out float horizReach, out float vertMinPad, out float vertMaxPad)
        {
            float sH = Math.Max(1f, maxSeasonHeight);
            float sW = Math.Max(1f, maxSeasonWidth);
            float h = Math.Max(0.01f, maxHeight);
            float w = h * Math.Max(0.01f, maxWidthRatio);
            float top = Math.Max(0.01f, meshMaxY);
            float maxPy = top * h * sH;
            float minPy = Math.Min(0f, meshMinY) * h * sH;
            float maxAbsPy = Math.Max(maxPy, -minPy);
            float scaledRad = Math.Max(0f, meshRadiusXZ) * w * sW;
            // Variation lean (0.32 * p.y along X) + card atlas lean (0.275 * p.y along Z).
            float leanRad = (hasCardAtlas ? 0.422f : 0.32f) * maxAbsPy;
            float wb = Math.Max(0f, windBend);
            float wf = Math.Max(0f, windFlutter);
            float ws = Math.Max(0f, maxWindStrength);
            float windReach = Math.Max(maxPy, 0.05f * sH) * 0.35f;
            float windH = wb * windReach * (1.5f * ws) + 0.03f * wf * ws * sH;
            float windDown = wb * windReach * (0.125f * ws * ws);
            // Conforming slope shear: |dot(gradient, offset.xz)| with |gx|,|gz| <= 1 -> sqrt(2) * (scaledRad + leanRad).
            float slopePad = conform ? 1.415f * (scaledRad + leanRad) : 0f;

            horizReach = scaledRad + leanRad + windH + 0.05f;
            vertMinPad = Math.Max(0.05f, -minPy + slopePad + windDown + 0.05f);
            vertMaxPad = Math.Max(0.05f, slopePad + 0.05f);
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        private static float Clamp01(float v) => v < 0 ? 0f : v > 1 ? 1f : v;
    }
}
