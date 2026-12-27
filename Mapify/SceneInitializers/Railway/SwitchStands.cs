using System.Collections.Generic;
using System.Linq;
using Mapify.Editor;
using Mapify.Editor.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.Railway
{
    /// <summary>
    /// Replaces Derail Valley's stand on a cloned vanilla junction with an
    /// American one (<see cref="SwitchStandBuilder"/>), keeping how the game
    /// throws a switch:
    /// <list type="bullet">
    /// <item><c>SwitchTrigger</c> (layer Laser_Pointer_Target) keeps its
    /// <c>VisualSwitch</c>, <c>JunctionSwitchRemoteControllable</c> and trigger
    /// capsule, which the mouse, the comms radio and the VR pointer aim at and
    /// where the switch sound plays; the capsule moves onto the new stand.</item>
    /// <item><c>switch_lever</c> (layer Interactable) keeps its lever button
    /// spec, the <c>VisualSwitch</c>'s <c>switchButtonGO</c>, clicked in flat
    /// screen and touched in VR. It leaves <c>Graphical</c>, so the stock
    /// animation no longer swings it, and its box collider covers the new
    /// lever's whole throw.</item>
    /// <item><c>switch_sign</c> keeps the <c>HighlightTag</c> the remote
    /// controllable highlights, now listing the new stand's renderers.</item>
    /// </list>
    /// The stock animator still runs (on a stock junction it turns the switch
    /// points); the new stand moves itself on <c>Junction.Switched</c>, over the
    /// same second.
    /// </summary>
    internal static class SwitchStands
    {
        private static readonly string[] StockStandParts = { "switch_base", "link", "rod", "bar" };

        /// <summary>
        /// Builds the stand and rewires the interaction. <paramref name="joint"/> is
        /// the switch points' tips, <paramref name="along"/> the joint tangent.
        /// <paramref name="stockJunction"/> also extends the stock junction's second
        /// head-block tie. Returns the stand's root, or null if the clone is not a
        /// vanilla junction as expected (its stand is then left as it is).
        /// </summary>
        public static Transform Replace(GameObject clone, Junction junction, SwitchStandStyle style, Vector3 joint, Vector3 along,
            bool standOnRight, bool stockJunction, string switchName)
        {
            Transform graphical = clone.FindChildByName("Graphical")?.transform;
            Transform standBase = graphical ? graphical.FindChildByName("switch_base") : null;
            Transform lever = graphical ? graphical.FindChildByName("switch_lever") : null;
            Transform sign = graphical ? graphical.FindChildByName("switch_sign") : null;
            Transform trigger = clone.FindChildByName("SwitchTrigger")?.transform;
            Material template = standBase ? standBase.GetComponent<MeshRenderer>()?.sharedMaterial : null;
            if (!graphical || !lever || !sign || !trigger || !template || junction == null)
            {
                Mapify.LogWarning($"Switch '{switchName}': the vanilla stand is not as expected; keeping it");
                return null;
            }
            Transform sleepers = graphical.FindChildByName("sleepers");
            Material tieMaterial = stockJunction && sleepers ? sleepers.GetComponent<MeshRenderer>()?.sharedMaterial : null;

            SwitchStandParts parts = SwitchStandBuilder.Build(style, joint, along, standOnRight, SwitchStandBuilder.CreateMaterial(template),
                tieMaterial, clone.transform);
            Transform root = parts.Root.transform;

            // The stock stand's meshes go; the objects the game's interaction uses stay.
            foreach (string name in StockStandParts)
            {
                Transform part = graphical.FindChildByName(name);
                if (part) Object.DestroyImmediate(part.gameObject);
            }
            DropMesh(sign.gameObject);
            DropMesh(lever.gameObject);

            // Remote switching (mouse, comms radio, VR pointer): the trigger capsule around the new stand.
            Vector3 flat = new Vector3(along.x, 0f, along.z).normalized;
            trigger.SetPositionAndRotation(root.TransformPoint(parts.TriggerCenter), Quaternion.LookRotation(flat, Vector3.up));
            var capsule = trigger.GetComponent<CapsuleCollider>();
            if (capsule)
            {
                capsule.center = Vector3.zero;
                capsule.direction = 1;
                capsule.height = parts.TriggerHeight;
                capsule.radius = parts.TriggerRadius;
            }

            // The lever button: out of the animated hierarchy, its collider around the new lever's throw.
            lever.SetParent(root, false);
            lever.localPosition = Vector3.zero;
            lever.localRotation = Quaternion.identity;
            lever.localScale = Vector3.one;
            Transform leverCollider = lever.FindChildByName("collider");
            var box = leverCollider ? leverCollider.GetComponent<BoxCollider>() : lever.GetComponentInChildren<BoxCollider>(true);
            if (box)
            {
                box.transform.localPosition = parts.ButtonCenter;
                box.transform.localRotation = Quaternion.identity;
                box.transform.localScale = Vector3.one;
                box.center = Vector3.zero;
                box.size = parts.ButtonSize;
            }
            else
            {
                Mapify.LogWarning($"Switch '{switchName}': the stand's lever has no box collider");
            }
            // Hovering the lever button outlines the whole stand (the game highlights a control's HighlightTag renderers).
            var hover = lever.gameObject.AddComponent<HighlightTag>();
            hover.renderers = new List<Renderer>(parts.Renderers);

            // Hovering the stand from afar outlines it too.
            var tag = sign.GetComponent<HighlightTag>();
            if (tag)
            {
                tag.targetObject = null;
                tag.renderers = new List<Renderer>(parts.Renderers);
            }

            // Normal is the branch the map lines the switch for by default.
            SwitchStandVisual visual = parts.Visual;
            visual.normalBranch = junction.selectedBranch;
            Vector3[] ends = junction.outBranches.Select(b => b?.track && b.track.curve && b.track.curve.pointCount > 0
                ? b.track.curve.Last().position : joint).ToArray();
            visual.routeSides = SwitchStandVisual.RouteSides(joint, along, ends);
            visual.SetBranch(junction.selectedBranch, true);
            junction.Switched += (mode, branch) =>
            {
                if (visual) visual.SetBranch(branch, mode == Junction.SwitchMode.NO_SOUND);
            };

            // Mark the remote trigger so non-VR hover displays the American red/green target aspect.
            var americanHover = trigger.GetComponent<AmericanSwitchHover>() ?? trigger.gameObject.AddComponent<AmericanSwitchHover>();
            americanHover.visual = visual;
            americanHover.normalBranch = visual.normalBranch;
            var remote = trigger.GetComponent<JunctionSwitchRemoteControllable>();
            if (remote != null && remote.SignHover != null)
                remote.UpdateSignHover();
            return root;
        }

        private static void DropMesh(GameObject go)
        {
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer) Object.DestroyImmediate(renderer);
            var filter = go.GetComponent<MeshFilter>();
            if (filter) Object.DestroyImmediate(filter);
        }
    }
}
