using Mapify.Core;
using UnityEngine;

namespace Mapify.Editor
{
    /// <summary>
    /// Moves an American switch stand built by <see cref="SwitchStandBuilder"/>:
    /// the spindle with its targets (and lamp) turns 90°, the lever swings, and
    /// the head rod slides with the switch points. <see cref="SetState"/> starts a
    /// throw of <see cref="throwSeconds"/>, eased like the turnout's points
    /// (<see cref="TurnoutVisual"/>), or sets the state at once.
    /// </summary>
    public sealed class SwitchStandVisual : MonoBehaviour
    {
        public SwitchStandStyle style;
        /// <summary>The stand is on the left of its track: its frame is turned 180°, which mirrors z.</summary>
        public bool left;
        public Transform spindle;
        public Transform lever;
        public Transform rod;
        public Vector3 rodRest;
        public float throwSeconds = (float)SwitchStandModel.ThrowSeconds;
        /// <summary>The branch the switch is normally lined for (the map's default): the target shows green.</summary>
        public int normalBranch;
        /// <summary>Per branch, where its route lies among the others seen from the joint: -1 leftmost to +1 rightmost.</summary>
        public float[] routeSides = { -1f, 1f };

        private SwitchStandModel model;
        private float fromReverse, toReverse, currentReverse;
        private float fromRod, toRod, currentRod;
        private float progress = 1f;

        /// <summary>0 normal, 1 reversed, between during a throw.</summary>
        public float Reverse => currentReverse;
        /// <summary>The head rod's offset outward from mid throw (m).</summary>
        public float RodShift => currentRod;

        /// <summary>
        /// Lines the stand for <paramref name="branch"/>: reversed unless it is the
        /// normal branch, with the head rod where the switch points put it (lined
        /// for a route on the left, both points lie to the right).
        /// </summary>
        public void SetBranch(int branch, bool instant)
        {
            float side = branch >= 0 && branch < routeSides.Length ? routeSides[branch] : 0f;
            SetState(branch != normalBranch, (float)SwitchStandPoses.RodShift(side, !left), instant);
        }

        /// <summary>
        /// Where each branch's route lies among the others, -1 (leftmost) to +1
        /// (rightmost), from the branches' far ends seen along <paramref name="along"/> from <paramref name="joint"/>.
        /// </summary>
        public static float[] RouteSides(Vector3 joint, Vector3 along, Vector3[] branchEnds)
        {
            Vector3 flat = new Vector3(along.x, 0f, along.z).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, flat);
            int n = branchEnds.Length;
            var lateral = new float[n];
            for (int i = 0; i < n; i++) lateral[i] = Vector3.Dot(branchEnds[i] - joint, right);
            var sides = new float[n];
            for (int i = 0; i < n; i++)
            {
                int rank = 0;
                for (int j = 0; j < n; j++)
                    if (lateral[j] < lateral[i] || lateral[j] == lateral[i] && j < i) rank++;
                sides[i] = n > 1 ? -1f + 2f * rank / (n - 1) : 0f;
            }
            return sides;
        }

        /// <summary>Lines the stand normal or reversed, with the head rod at <paramref name="rodShift"/>.</summary>
        public void SetState(bool reverse, float rodShift, bool instant)
        {
            fromReverse = currentReverse;
            fromRod = currentRod;
            toReverse = reverse ? 1f : 0f;
            toRod = rodShift;
            if (instant || throwSeconds <= 0f || !isActiveAndEnabled && !Application.isPlaying)
            {
                progress = 1f;
                Apply();
                return;
            }
            progress = 0f;
            enabled = true;
        }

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
            float t = (float)SwitchStandPoses.Ease(progress);
            currentReverse = Mathf.Lerp(fromReverse, toReverse, t);
            currentRod = Mathf.Lerp(fromRod, toRod, t);
            if (model == null) model = SwitchStandBuilder.Model(SwitchStandBuilder.Kind(style));
            if (spindle) spindle.localRotation = Quaternion.Euler(0f, (float)SwitchStandPoses.SpindleYaw(currentReverse) * (left ? -1f : 1f), 0f);
            if (lever)
            {
                StandPose pose = SwitchStandPoses.Lever(model, currentReverse);
                lever.localRotation = Quaternion.LookRotation(SwitchStandBuilder.V(SwitchStandPoses.Mirror(pose.Forward, left)),
                    SwitchStandBuilder.V(SwitchStandPoses.Mirror(pose.Up, left)));
            }
            if (rod) rod.localPosition = rodRest + Vector3.right * currentRod;
        }
    }
}
