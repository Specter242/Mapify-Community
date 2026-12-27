using System;

namespace Mapify.Core
{
    /// <summary>
    /// Engine-independent level-of-detail math for Mapify's instanced terrain
    /// tree renderer. Unity picks an LODGroup level from the object's projected
    /// height: relative height = size / (distance * 2 tan(fov / 2)) * lodBias.
    /// The renderer works in distances instead, which it compares per instance.
    /// This file is compiled into Mapify.Core (tested) and linked into MapifyEditor.
    /// </summary>
    public static class TreeLod
    {
        /// <summary>
        /// Distance at which an object of world <paramref name="size"/> shrinks to
        /// <paramref name="screenRelativeHeight"/> of the screen height.
        /// </summary>
        public static float Distance(float size, float screenRelativeHeight, float verticalFovDegrees, float lodBias)
        {
            if (!(size > 0) || !(screenRelativeHeight > 0) || !(verticalFovDegrees > 0) || !(verticalFovDegrees < 180) || !(lodBias > 0))
                throw new ArgumentOutOfRangeException(nameof(size), "size, screen height, field of view and LOD bias must be positive");
            double halfFov = verticalFovDegrees * Math.PI / 360.0;
            return (float)(size * lodBias / (2.0 * Math.Tan(halfFov) * screenRelativeHeight));
        }

        /// <summary>
        /// The LOD level for an instance <paramref name="distance"/> away, given the
        /// level transition distances at instance scale 1 (ascending) and the
        /// instance's height scale. Returns <paramref name="transitions"/>.Length when culled.
        /// </summary>
        public static int Level(float distance, float[] transitions, float heightScale)
        {
            for (int i = 0; i < transitions.Length; i++)
                if (distance < transitions[i] * heightScale)
                    return i;
            return transitions.Length;
        }

        /// <summary>Cell index of a coordinate in [0, size) on a grid of <paramref name="cells"/> cells, clamped.</summary>
        public static int Cell(float coordinate, float size, int cells)
        {
            if (!(size > 0) || cells < 1) throw new ArgumentOutOfRangeException(nameof(size));
            int index = (int)Math.Floor(coordinate / size * cells);
            return index < 0 ? 0 : index >= cells ? cells - 1 : index;
        }

        /// <summary>
        /// Cross-fade progress toward the farther level for an instance
        /// <paramref name="distance"/> away from a transition at
        /// <paramref name="transition"/> (already scaled for the instance). The fade
        /// runs over the last <paramref name="band"/> fraction before the transition:
        /// 0 means only the nearer level is drawn, 1 only the farther one.
        /// </summary>
        public static float Fade(float distance, float transition, float band)
        {
            if (!(band > 0) || !(transition > 0)) return distance < transition ? 0f : 1f;
            float start = transition * (1 - band);
            float t = (distance - start) / (transition - start);
            return t < 0 ? 0f : t > 1 ? 1f : t;
        }

        /// <summary>
        /// The level (0 or 1) an instance <paramref name="distance"/> away should show,
        /// given its <paramref name="current"/> level and the transition between them,
        /// with a dead zone of <paramref name="margin"/> (a fraction of the transition)
        /// on either side so an instance near the transition does not flip back and forth.
        /// </summary>
        public static int Hysteresis(int current, float distance, float transition, float margin)
        {
            if (current <= 0) return distance > transition * (1 + margin) ? 1 : 0;
            return distance < transition * (1 - margin) ? 0 : 1;
        }

        /// <summary>
        /// The level an instance <paramref name="distance"/> away shows when it has no
        /// earlier state: 0 (LOD 0) before <paramref name="lod0End"/>, 1 (LOD 1) before
        /// <paramref name="lod1End"/>, else 2 (impostor).
        /// </summary>
        public static int SettledLevel(float distance, float lod0End, float lod1End)
        {
            return distance < lod0End ? 0 : distance < lod1End ? 1 : 2;
        }

        /// <summary>
        /// The next level (0 LOD 0, 1 LOD 1, 2 impostor) for an instance at
        /// <paramref name="current"/>, with <see cref="Hysteresis"/> at both transitions,
        /// so an instance standing near either transition keeps its level. A large
        /// jump in distance can move it two levels at once.
        /// </summary>
        public static int NextLevel(int current, float distance, float lod0End, float lod1End, float margin)
        {
            int level = current < 0 ? 0 : current > 2 ? 2 : current;
            if (level == 0) level = Hysteresis(0, distance, lod0End, margin);
            if (level == 1 && distance > lod1End * (1 + margin)) level = 2;
            if (level == 2 && distance < lod1End * (1 - margin)) level = 1;
            if (level == 1) level = Hysteresis(1, distance, lod0End, margin);
            return level;
        }

        /// <summary>
        /// Progress in [0, 1] of a cross-fade that started at <paramref name="start"/> and
        /// lasts <paramref name="duration"/> (same time unit); 1 once it is over.
        /// </summary>
        public static float TimeFade(float now, float start, float duration)
        {
            if (!(duration > 0)) return 1f;
            float t = (now - start) / duration;
            return t < 0 ? 0f : t > 1 ? 1f : t;
        }

        /// <summary>
        /// Per-instance dither parameter: 0 draws everything, p &gt; 0 keeps the
        /// pixels whose dither value is at least p, p &lt; 0 keeps those below 1 + p.
        /// A nearer level fading out uses <c>NearDither(t)</c> and the farther
        /// level <c>FarDither(t)</c>; together they cover each pixel exactly once.
        /// </summary>
        public static float NearDither(float t) => t;

        /// <inheritdoc cref="NearDither"/>
        public static float FarDither(float t) => t >= 1 ? 0f : -(1 - t);

        /// <summary>Whether a pixel with dither value <paramref name="noise"/> in [0, 1) is kept for parameter <paramref name="p"/>.</summary>
        public static bool Keeps(float p, float noise) => p >= 0 ? noise >= p : noise < 1 + p;

        /// <summary>
        /// Deterministic variation in [-1, 1) for instance <paramref name="index"/> of a
        /// tile, from an integer hash (identical on every machine).
        /// </summary>
        public static float Variation(int index, int salt)
        {
            unchecked
            {
                uint h = (uint)index * 0x9E3779B1u ^ (uint)salt * 0x85EBCA77u;
                h ^= h >> 15;
                h *= 0x2C1B3C6Du;
                h ^= h >> 12;
                h *= 0x297A2D39u;
                h ^= h >> 15;
                return (h >> 8) / 8388608f - 1f;
            }
        }

        /// <summary>
        /// Impostor frame for a camera seen from the tree along (dx, dz) in world
        /// space, with the tree rotated by <paramref name="rotation"/> radians about
        /// Y (Unity's Euler convention). Frame k was rendered from prefab azimuth
        /// k * 360 / frames degrees, measured from +Z toward +X.
        /// </summary>
        public static int Frame(float dx, float dz, float rotation, int frames)
        {
            if (frames <= 1) return 0;
            double azimuth = Math.Atan2(dx, dz) - rotation;
            double step = 2 * Math.PI / frames;
            int k = (int)Math.Round(azimuth / step) % frames;
            return k < 0 ? k + frames : k;
        }

        /// <summary>
        /// Effective LOD bias for runtime tree distances: linear up to 1.5 so low/medium settings
        /// and editor previews stay unchanged, then gently compressed above 1.5 so high game
        /// <c>QualitySettings.lodBias</c> (e.g. 3.0) multiplied by a vegetation quality scale
        /// (e.g. 1.3) does not push full 3D LOD 0 meshes out past 350 m and LOD 1 past 1 km.
        /// </summary>
        public static float EffectiveBias(float lodBias, float distanceScale)
        {
            float clamped = lodBias <= 1.5f ? lodBias : 1.5f + (lodBias - 1.5f) * 0.25f;
            float bias = clamped * distanceScale;
            return bias > 0.01f ? bias : 0.01f;
        }

        /// <summary>Squared distance from a point to an axis-aligned box (zero inside).</summary>
        public static float DistanceToBoxSq(float px, float py, float pz, float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            float dx = px < minX ? minX - px : px > maxX ? px - maxX : 0f;
            float dy = py < minY ? minY - py : py > maxY ? py - maxY : 0f;
            float dz = pz < minZ ? minZ - pz : pz > maxZ ? pz - maxZ : 0f;
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>Squared horizontal (XZ) distance from a point to a box (zero inside).</summary>
        public static float DistanceToBoxXZSq(float px, float pz, float minX, float minZ, float maxX, float maxZ)
        {
            float dx = px < minX ? minX - px : px > maxX ? px - maxX : 0f;
            float dz = pz < minZ ? minZ - pz : pz > maxZ ? pz - maxZ : 0f;
            return dx * dx + dz * dz;
        }

        /// <summary>Distance from a point to an axis-aligned box (zero inside).</summary>
        public static float DistanceToBox(float px, float py, float pz, float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            return (float)Math.Sqrt(DistanceToBoxSq(px, py, pz, minX, minY, minZ, maxX, maxY, maxZ));
        }
    }
}
