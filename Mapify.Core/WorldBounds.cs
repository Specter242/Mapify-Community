namespace Mapify.Core
{
    public static class WorldBounds
    {
        public static bool IsFinite(float x, float y, float z) =>
            !float.IsNaN(x) && !float.IsInfinity(x) &&
            !float.IsNaN(y) && !float.IsInfinity(y) &&
            !float.IsNaN(z) && !float.IsInfinity(z);

        public static bool Contains(float x, float y, float z, float width, float height, float depth) =>
            IsFinite(x, y, z) && IsFinite(width, height, depth) && width > 0 && height > 0 && depth > 0 &&
            x >= -0.5f && x <= width + 0.5f && z >= -0.5f && z <= depth + 0.5f && y >= -50 && y <= height;
    }
}
