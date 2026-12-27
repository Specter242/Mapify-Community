using System;
using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>
    /// Moves the switch points of a procedural turnout built by
    /// <see cref="TurnoutBuilder"/>. Each point turns about its pivot at the frog
    /// throat; <see cref="SetRoute"/> closes the points of the selected route and
    /// opens the others over <see cref="throwSeconds"/>.
    /// </summary>
    public sealed class TurnoutVisual : MonoBehaviour
    {
        [Serializable]
        public struct SwitchPoint
        {
            public Transform transform;
            /// <summary>Rotation axis in the parent's space.</summary>
            public Vector3 axis;
            /// <summary>Degrees about <see cref="axis"/> when fully open.</summary>
            public float openAngle;
            /// <summary>Route (custom switch branch index) whose selection closes this point.</summary>
            public int closedForRoute;
        }

        public SwitchPoint[] points = Array.Empty<SwitchPoint>();
        public float throwSeconds = 1f;
        public int selectedRoute = -1;

        private float[] from;
        private float[] current;
        private float progress = 1f;

        /// <summary>Closes the points of <paramref name="route"/> and opens the others.</summary>
        public void SetRoute(int route, bool instant)
        {
            Init();
            selectedRoute = route;
            for (int i = 0; i < points.Length; i++) from[i] = current[i];
            if (instant || throwSeconds <= 0f || !isActiveAndEnabled && !Application.isPlaying)
            {
                progress = 1f;
                Apply();
                return;
            }
            progress = 0f;
            enabled = true;
        }

        /// <summary>Openness of point <paramref name="index"/>: 0 closed, 1 open.</summary>
        public float Openness(int index)
        {
            Init();
            return current[index];
        }

        private void Init()
        {
            if (current != null && current.Length == points.Length) return;
            from = new float[points.Length];
            current = new float[points.Length];
            for (int i = 0; i < points.Length; i++) current[i] = from[i] = Target(i);
        }

        private float Target(int index) => selectedRoute < 0 || points[index].closedForRoute == selectedRoute ? 0f : 1f;

        private void Update()
        {
            if (progress >= 1f)
            {
                enabled = false;
                return;
            }
            progress = Mathf.Min(1f, progress + Time.deltaTime / throwSeconds);
            Apply();
        }

        private void Apply()
        {
            float t = progress * progress * (3f - 2f * progress);
            for (int i = 0; i < points.Length; i++)
            {
                current[i] = Mathf.Lerp(from[i], Target(i), t);
                if (points[i].transform)
                    points[i].transform.localRotation = Quaternion.AngleAxis(points[i].openAngle * current[i], points[i].axis);
            }
        }
    }
}
