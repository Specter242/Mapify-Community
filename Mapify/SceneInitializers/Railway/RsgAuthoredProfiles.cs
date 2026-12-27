using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mapify.Core;
using Mapify.Editor;

namespace Mapify.SceneInitializers.Railway
{
    /// <summary>Optional RSG adapter. No RSG assembly is linked or distributed.</summary>
    public static class RsgAuthoredProfiles
    {
        private sealed class Profile
        {
            public AuthoredSpeedInterval[] Intervals;
            public object[] LengthArguments;
            public double Length = -1;
            public object Points;
        }
        private static readonly Dictionary<RailTrack, Profile> profiles = new Dictionary<RailTrack, Profile>();
        private static MethodInfo length;
        private static FieldInfo instance;
        private static ConstructorInfo point;
        private static bool patched;

        // Keep the optional Harmony patch installed; an empty registry routes
        // every query back to RSG and releases tracks from the previous map.
        public static void Clear() => profiles.Clear();

        public static void Replace(AuthoredTrackSpeed[] sources)
        {
            Clear();
            int skipped = 0;
            foreach (var source in sources)
            {
                // A bad profile must never stop the map loading: that track keeps RSG's own profile.
                var track = source.GetComponent<RailTrack>();
                try
                {
                    if (track == null) throw new InvalidOperationException("no RailTrack");
                    var intervals = source.ReadIntervals();
                    Validate(intervals);
                    profiles[track] = new Profile { Intervals = intervals, LengthArguments = new object[] { track } };
                }
                catch (Exception e)
                {
                    if (skipped++ == 0) Mapify.LogWarning($"RSG authored profiles: skipping '{source.name}': {e.Message}");
                }
            }
            if (skipped > 0) Mapify.LogWarning($"RSG authored profiles: {skipped} of {sources.Length} profiles skipped; those tracks keep RSG's own profiles");
            if (profiles.Count == 0 || patched) return;
            var targetType = AccessTools.TypeByName("RailwaySafetyGadgets.SpeedSigns");
            if (targetType == null) return; // RSG is optional.
            var pointType = AccessTools.TypeByName("RailwaySafetyGadgets.SpeedPoint");
            var routeType = AccessTools.TypeByName("RailwaySafetyGadgets.NativeRoute");
            var target = targetType.GetMethod("Points", BindingFlags.Static | BindingFlags.NonPublic);
            point = pointType?.GetConstructor(new[] { typeof(double), typeof(int), typeof(int?) });
            instance = routeType?.GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            length = routeType?.GetMethod("Length", new[] { typeof(RailTrack) });
            // An RSG update must never stop the map loading: leave RSG on its own profiles.
            if (target == null || point == null || instance == null || length == null)
            {
                Mapify.LogWarning("RSG authored profiles: the installed RailwaySafetyGadgets API is not the one this adapter knows; RSG keeps its own speed profiles");
                return;
            }
            var prefix = typeof(RsgAuthoredProfiles).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(pointType);
            new Harmony("Mapify.AuthoredSpeedProfiles").Patch(target, prefix: new HarmonyMethod(prefix));
            patched = true;
            Mapify.LogInfo("RSG authored profiles: complete profiles replaced on authored tracks only");
        }

        public static void Validate(AuthoredSpeedInterval[] intervals)
        {
            if (intervals == null || intervals.Length == 0) throw new ArgumentException("Speed profile is empty");
            float end = 0;
            foreach (var value in intervals)
            {
                if (value == null || float.IsNaN(value.fromFraction) || float.IsNaN(value.toFraction)
                    || Math.Abs(value.fromFraction - end) > .00001f || value.toFraction <= value.fromFraction || value.toFraction > 1.00001f)
                    throw new ArgumentException("Speed profile must cover 0..1 without gaps or overlaps");
                SpeedLimitUnits.TensKmh(value.forwardMph);
                SpeedLimitUnits.TensKmh(value.reverseMph);
                end = value.toFraction;
            }
            if (Math.Abs(end - 1) > .00001f) throw new ArgumentException("Speed profile must end at 1");
        }

        private static bool Prefix<T>(RailTrack track, ref IEnumerable<T> __result)
        {
            if (!profiles.TryGetValue(track, out var data)) return true;
            double trackLength = Convert.ToDouble(length.Invoke(instance.GetValue(null), data.LengthArguments));
            if (data.Points == null || Math.Abs(data.Length - trackLength) > .001)
            {
                data.Points = BuildPoints<T>(data.Intervals, trackLength, point);
                data.Length = trackLength;
            }
            __result = (IEnumerable<T>)data.Points;
            return false;
        }

        /// <summary>Pure adapter mapping, also checked against the installed RSG type without Unity.</summary>
        public static IEnumerable<T> BuildPoints<T>(AuthoredSpeedInterval[] data, double trackLength, ConstructorInfo constructor)
        {
            Validate(data);
            if (double.IsNaN(trackLength) || double.IsInfinity(trackLength) || trackLength <= 0) throw new ArgumentOutOfRangeException(nameof(trackLength));
            var result = new List<T>();
            int previousForward = -1, previousReverse = -1;
            foreach (var interval in data)
            {
                int kmh = SpeedLimitUnits.TensKmh(interval.forwardMph) * 10;
                if (kmh != previousForward)
                    result.Add((T)constructor.Invoke(new object[] { interval.fromFraction * trackLength, 1, (int?)kmh }));
                previousForward = kmh;
            }
            foreach (var interval in data.Reverse())
            {
                int kmh = SpeedLimitUnits.TensKmh(interval.reverseMph) * 10;
                if (kmh != previousReverse)
                    result.Add((T)constructor.Invoke(new object[] { interval.toFraction * trackLength, -1, (int?)kmh }));
                previousReverse = kmh;
            }
            return result;
        }
    }
}
