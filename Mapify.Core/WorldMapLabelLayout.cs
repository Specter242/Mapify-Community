using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>A point on a paper map, in the map frame's local meters: x east, z north.</summary>
    public readonly struct MapPoint
    {
        public MapPoint(float x, float z)
        {
            X = x;
            Z = z;
        }

        public float X { get; }

        public float Z { get; }
    }

    /// <summary>Which side of its station marker a name is printed on.</summary>
    public enum NameSide
    {
        /// <summary>East of the marker, the text starting at its left edge (the vanilla map's usual layout).</summary>
        Right,

        /// <summary>West of the marker, the text ending at its right edge (vanilla, at the map's east edge).</summary>
        Left
    }

    /// <summary>Where a station name goes, relative to its marker in the names' plane.</summary>
    public readonly struct NamePlacement
    {
        public NamePlacement(NameSide side, float offsetX, float offsetY)
        {
            Side = side;
            OffsetX = offsetX;
            OffsetY = offsetY;
        }

        public NameSide Side { get; }

        /// <summary>From the marker to the name's pivot, along the names' x (east).</summary>
        public float OffsetX { get; }

        /// <summary>From the marker to the name's pivot, along the names' y (north).</summary>
        public float OffsetY { get; }
    }

    /// <summary>
    ///     Places Mapify's station names on Derail Valley's paper maps (the handheld map and the station
    ///     offices' wall maps) beside the station's marker, the way the vanilla map prints its names.
    ///     <para>
    ///         The marker is where the game's <c>MapMarkersController</c> puts a station's dot: the
    ///         absolute position of the station's map marker anchor (its Unity position minus the floating
    ///         origin's move), less <c>LevelInfo.WorldOffset</c>, over <c>LevelInfo.WorldSize</c> (over the
    ///         map's <see cref="MapWindow"/> when it has one), clamped to it, then across the map from minus
    ///         to plus its half extent. The vanilla names are
    ///         TextMeshPro texts, left-aligned and centered vertically in a 0.04 m box centered on their
    ///         position, placed by hand beside their stations: those printed level with their station
    ///         start 0.0055-0.0103 m east of the dot's center, and the two at the map's east edge (IME,
    ///         CME) sit west of it.
    ///     </para>
    /// </summary>
    public static class WorldMapLabelLayout
    {
        /// <summary>
        ///     Half the side of the printed area of a paper map, in the paper's local meters: half of the
        ///     Build 99 handheld map's bounds collider (0.3476561 m square), which is what its
        ///     <c>MapMarkersController</c> spreads the world over. The office wall map uses the same paper
        ///     mesh (half extent 0.17386 m) and has no controller of its own.
        /// </summary>
        public const float VanillaMapHalfExtent = 0.3476561f / 2;

        /// <summary>
        ///     From a station marker's center to the near edge of its name: the median of the vanilla
        ///     names printed level with their station (SM 0.0103, FRC 0.0089, MF 0.0092, OWN 0.0082,
        ///     FRS 0.0055 m).
        /// </summary>
        public const float NameGap = 0.009f;

        /// <summary>
        ///     Where <c>MapMarkersController.GetMapPosition</c> puts a static marker for an absolute world
        ///     position: inverse-lerped (clamped) over the world, then lerped across the map.
        /// </summary>
        public static MapPoint MarkerPosition(float absoluteX, float absoluteZ, float worldSizeX, float worldSizeZ,
            float worldOffsetX, float worldOffsetZ, float halfExtentX, float halfExtentZ)
        {
            float u = InverseLerp(0f, worldSizeX, absoluteX - worldOffsetX);
            float v = InverseLerp(0f, worldSizeZ, absoluteZ - worldOffsetZ);
            return new MapPoint(Lerp(-halfExtentX, halfExtentX, u), Lerp(-halfExtentZ, halfExtentZ, v));
        }

        /// <summary>
        ///     Where a static marker goes on a map that shows <paramref name="window"/>: the window's
        ///     fractions (the mapping Mapify's <c>GetNormalizedPosition</c> patch gives the game's markers),
        ///     then across the map as <c>GetMapPosition</c> does. For the whole world it equals
        ///     <see cref="MarkerPosition(float, float, float, float, float, float, float, float)"/>.
        /// </summary>
        public static MapPoint MarkerPosition(MapWindow window, float absoluteX, float absoluteZ,
            float worldOffsetX, float worldOffsetZ, float halfExtentX, float halfExtentZ)
        {
            (float u, float v) = window.Normalized(absoluteX - worldOffsetX, absoluteZ - worldOffsetZ);
            return new MapPoint(Lerp(-halfExtentX, halfExtentX, u), Lerp(-halfExtentZ, halfExtentZ, v));
        }

        /// <summary>
        ///     The offset from a marker (in the names' plane) to a name's pivot. The name's box is given
        ///     relative to its pivot, as a <c>RectTransform.rect</c> is. East of the marker unless the box
        ///     would cross the map's east edge; centered on the marker vertically either way.
        /// </summary>
        /// <param name="markerX">The marker's x on the map, the side decision's input.</param>
        /// <param name="halfExtentX">The map's half extent along x.</param>
        public static NamePlacement NameBeside(float markerX, float halfExtentX, float boxXMin, float boxXMax, float boxCenterY)
        {
            float width = boxXMax - boxXMin;
            float offsetY = -boxCenterY;
            if (markerX + NameGap + width <= halfExtentX)
                return new NamePlacement(NameSide.Right, NameGap - boxXMin, offsetY);
            return new NamePlacement(NameSide.Left, -NameGap - boxXMax, offsetY);
        }

        // Unity's Mathf.InverseLerp and Mathf.Lerp, both clamped.
        private static float InverseLerp(float a, float b, float value) =>
            a != b ? Clamp01((value - a) / (b - a)) : 0f;

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }

    /// <summary>A transform's local position, rotation (a unit quaternion) and scale.</summary>
    public readonly struct LocalPose
    {
        public LocalPose(float px, float py, float pz, float qx, float qy, float qz, float qw, float sx, float sy, float sz)
        {
            Px = px; Py = py; Pz = pz;
            Qx = qx; Qy = qy; Qz = qz; Qw = qw;
            Sx = sx; Sy = sy; Sz = sz;
        }

        public float Px { get; }
        public float Py { get; }
        public float Pz { get; }
        public float Qx { get; }
        public float Qy { get; }
        public float Qz { get; }
        public float Qw { get; }
        public float Sx { get; }
        public float Sy { get; }
        public float Sz { get; }
    }

    /// <summary>
    ///     Carries a point from a transform into one of its descendants' local space through the local
    ///     poses in between only. Going through world space instead would round to float32 at the map
    ///     item's world position, which can be tens of kilometers out until the floating origin catches
    ///     up: 4 mm at 40 km, a fifth of a name's 0.02 m offset.
    /// </summary>
    public static class LocalPoseChain
    {
        /// <param name="chainTopDown">
        ///     The local poses from the ancestor's child down to the descendant itself, in that order.
        /// </param>
        public static (float x, float y, float z) FromAncestor(IReadOnlyList<LocalPose> chainTopDown, float x, float y, float z)
        {
            if (chainTopDown == null)
                throw new ArgumentNullException(nameof(chainTopDown));
            foreach (LocalPose pose in chainTopDown)
                (x, y, z) = ParentToLocal(pose, x, y, z);
            return (x, y, z);
        }

        /// <summary>The inverse of a local transform: parent space to the transform's own.</summary>
        public static (float x, float y, float z) ParentToLocal(LocalPose pose, float x, float y, float z)
        {
            if (pose.Sx == 0f || pose.Sy == 0f || pose.Sz == 0f)
                throw new ArgumentException("A transform with zero scale has no inverse", nameof(pose));
            (float rx, float ry, float rz) = Rotate(-pose.Qx, -pose.Qy, -pose.Qz, pose.Qw, x - pose.Px, y - pose.Py, z - pose.Pz);
            return (rx / pose.Sx, ry / pose.Sy, rz / pose.Sz);
        }

        /// <summary>A local point into the parent's space: scale, rotate, translate.</summary>
        public static (float x, float y, float z) LocalToParent(LocalPose pose, float x, float y, float z)
        {
            (float rx, float ry, float rz) = Rotate(pose.Qx, pose.Qy, pose.Qz, pose.Qw, x * pose.Sx, y * pose.Sy, z * pose.Sz);
            return (rx + pose.Px, ry + pose.Py, rz + pose.Pz);
        }

        // v' = v + 2w(q x v) + 2 q x (q x v), for a unit quaternion (q, w).
        private static (float, float, float) Rotate(float qx, float qy, float qz, float qw, float vx, float vy, float vz)
        {
            float tx = 2f * (qy * vz - qz * vy);
            float ty = 2f * (qz * vx - qx * vz);
            float tz = 2f * (qx * vy - qy * vx);
            return (vx + qw * tx + (qy * tz - qz * ty),
                    vy + qw * ty + (qz * tx - qx * tz),
                    vz + qw * tz + (qx * ty - qy * tx));
        }
    }
}
