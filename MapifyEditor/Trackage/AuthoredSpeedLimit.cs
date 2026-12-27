using System;
using UnityEngine;

namespace Mapify.Editor
{
    // In-memory DTO only: never serialize nested custom classes from mod assemblies.
    public class AuthoredSpeedInterval
    {
        public float fromFraction, toFraction;
        public int forwardMph, reverseMph;
    }

    /// <summary>Complete directional operating limits on one railway track.</summary>
    [AddComponentMenu("Mapify/Track speed profile")]
    public class AuthoredTrackSpeed : MonoBehaviour
    {
        public float[] fromFractions = new float[0];
        public float[] toFractions = new float[0];
        public int[] forwardMph = new int[0];
        public int[] reverseMph = new int[0];

        /// <summary>Convert primitive player-safe fields to an in-memory profile.</summary>
        public static AuthoredSpeedInterval[] ReadIntervals(float[] from, float[] to, int[] forward, int[] reverse)
        {
            if (from == null || to == null || forward == null || reverse == null
                || from.Length != to.Length || from.Length != forward.Length || from.Length != reverse.Length)
                throw new ArgumentException("Speed profile arrays must be non-null and have equal lengths");
            var result = new AuthoredSpeedInterval[from.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = new AuthoredSpeedInterval {
                    fromFraction = from[i], toFraction = to[i], forwardMph = forward[i], reverseMph = reverse[i]
                };
            return result;
        }

        public AuthoredSpeedInterval[] ReadIntervals() => ReadIntervals(fromFractions, toFractions, forwardMph, reverseMph);
    }

    /// <summary>Invisible metadata for a visible, possibly batched MPH board.</summary>
    [AddComponentMenu("Mapify/Authored MPH board data")]
    public class AuthoredSpeedBoard : MonoBehaviour
    {
        public int mph;
        public Vector3 trackPointOffset;
        public Vector3 size = new Vector3(.65f, .8f, .12f);
    }
}

namespace Mapify.Editor
{
    /// <summary>Fallback limit for generated stock turnout routes, which have no graph segment.</summary>
    [UnityEngine.AddComponentMenu("Mapify/Stock turnout speed")]
    public class AuthoredStockSwitchSpeed : UnityEngine.MonoBehaviour
    {
        public int mph = 10;
    }
}
