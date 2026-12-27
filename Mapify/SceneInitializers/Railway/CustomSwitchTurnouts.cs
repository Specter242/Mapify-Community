using System;
using System.Collections.Generic;
using DV.PointSet;
using Mapify.Editor;
using Mapify.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.Railway
{
    /// <summary>
    /// Gives two-branch custom switches a real turnout: moving switch points,
    /// closure rails, a frog with flangeways, wing and guard rails, and switch
    /// ties (<see cref="TurnoutBuilder"/>). The turnout follows each branch's
    /// kinked point set, the curve the game's bogies run on, and continues onto
    /// the next tracks when the frog lies beyond the branch. The generated rails
    /// and sleepers of that stretch are left out (<see cref="TurnoutTrackClips"/>).
    /// </summary>
    internal static class CustomSwitchTurnouts
    {
        /// <summary>Route length followed from the joint; frogs flatter than about #14 do not fit.</summary>
        private const float MaxRouteLength = 60f;

        internal sealed class Request
        {
            public CustomSwitch Switch;
            public GameObject Clone;
            public Junction Junction;
            public Material RailMaterial;
            public Material TieMaterial;
            public Transform Stand;
        }

        private struct RouteTrack
        {
            public RailTrack Track;
            public bool Forward;
            public int FirstStation;     // route station of the track's first used point
            public double StartS;        // route arc length there
        }

        private sealed class WorkItem
        {
            public Request Request;
            public List<RouteTrack>[] Routes;
            public TurnoutRouteInput[] Inputs;
            public List<double>[] Arcs;
            public Vector2[] Profile;
            public float RailEdgeOffset;
            public Material RailMaterial;
            public Vector3 WorldOrigin;
            public Vector3? Stand;
            public TurnoutBuilder.PreparedTurnout Prepared;
            public Exception Error;
        }

        public static void Build(List<Request> requests)
        {
            if (requests.Count == 0) return;
            Material generatorRail = Object.FindObjectOfType<RailwayMeshGenerator>()?.railMat;
            var profileCache = new Dictionary<RailType, Vector2[]>();
            var work = new List<WorkItem>(requests.Count);
            int built = 0, plain = 0, vertices = 0;

            // Phase 1 (main thread): sample Unity curves & collect inputs.
            foreach (Request request in requests)
            {
                try
                {
                    WorkItem item = CollectWorkItem(request, generatorRail, profileCache);
                    if (item != null) work.Add(item);
                    else plain++;
                }
                catch (Exception e)
                {
                    plain++;
                    Mapify.LogException($"Failed to build the turnout of custom switch '{request.Switch.name}'", e);
                }
            }

            // Phase 2 (worker threads): run TurnoutPlanner + mesh sweeps in parallel across cores.
            System.Threading.Tasks.Parallel.For(0, work.Count, i =>
            {
                WorkItem item = work[i];
                try
                {
                    item.Prepared = TurnoutBuilder.Prepare(item.Inputs[0], item.Inputs[1], item.Stand, item.Profile, item.RailEdgeOffset);
                }
                catch (Exception e)
                {
                    item.Error = e;
                }
            });

            // Phase 3 (main thread): create Unity GameObjects/Meshes and register clips.
            for (int i = 0; i < work.Count; i++)
            {
                WorkItem item = work[i];
                try
                {
                    if (item.Error != null)
                        throw item.Error;
                    TurnoutResult result = FinalizeWorkItem(item);
                    if (result != null && result.Valid)
                    {
                        built++;
                        vertices += result.Vertices;
                    }
                    else plain++;
                }
                catch (Exception e)
                {
                    plain++;
                    Mapify.LogException($"Failed to build the turnout of custom switch '{item.Request.Switch.name}'", e);
                }
            }
            Mapify.LogInfo($"Custom switch turnouts: {built} built ({vertices} vertices), {plain} left as plain track; {TurnoutTrackClips.Count} tracks clipped");
        }

        private static WorkItem CollectWorkItem(Request request, Material generatorRail, Dictionary<RailType, Vector2[]> profileCache)
        {
            Track[] tracks = request.Switch.GetTracks();
            var branches = new RailTrack[2];
            for (int i = 0; i < 2; i++)
            {
                branches[i] = tracks[i].GetComponent<RailTrack>();
                if (!branches[i] || branches[i].GetKinkedPointSet() == null)
                {
                    Mapify.LogWarning($"Custom switch '{request.Switch.name}': branch {i} has no rail track; no turnout drawn");
                    return null;
                }
            }

            EquiPointSet.Point origin = branches[0].GetKinkedPointSet().points[0];
            var routes = new List<RouteTrack>[2];
            var inputs = new TurnoutRouteInput[2];
            var arcs = new List<double>[2];
            for (int i = 0; i < 2; i++)
            {
                routes[i] = Follow(branches[i]);
                inputs[i] = Sample(routes[i], origin, out arcs[i]);
            }

            RailType railType = branches[0].railType;
            Vector2[] profile = null;
            if (railType != null && !profileCache.TryGetValue(railType, out profile))
            {
                profile = railType.railShape ? railType.railShape.GetPoints2D(0.1f) : null;
                profileCache[railType] = profile;
            }
            if (profile == null || profile.Length < 3)
            {
                Mapify.LogWarning($"Custom switch '{request.Switch.name}': no rail shape; no turnout drawn");
                return null;
            }
            Material rail = generatorRail ? generatorRail : request.RailMaterial;
            Vector3 worldOrigin = branches[0].curve[0].position;
            Vector3? stand = request.Stand ? request.Stand.position - worldOrigin : (Vector3?)null;

            return new WorkItem
            {
                Request = request,
                Routes = routes,
                Inputs = inputs,
                Arcs = arcs,
                Profile = profile,
                RailEdgeOffset = railType.railEdgeOffset,
                RailMaterial = rail,
                WorldOrigin = worldOrigin,
                Stand = stand,
            };
        }

        private static TurnoutResult FinalizeWorkItem(WorkItem item)
        {
            Request request = item.Request;
            TurnoutResult result = TurnoutBuilder.Instantiate("[turnout]", item.Prepared,
                item.RailMaterial, request.TieMaterial, request.Clone.transform, item.WorldOrigin);
            if (!result.Valid)
            {
                Mapify.LogWarning($"Custom switch '{request.Switch.name}': {result.Problem}; its branches keep plain rails");
                return result;
            }

            for (int i = 0; i < 2; i++)
                RegisterClips(item.Routes[i], item.Arcs[i], result.RailEndStation[i], result.TieEnd[i]);

            TurnoutVisual visual = result.Visual;
            Junction junction = request.Junction;
            visual.SetRoute(junction.selectedBranch, true);
            junction.Switched += (mode, branch) =>
            {
                if (visual) visual.SetRoute(branch, mode == Junction.SwitchMode.NO_SOUND);
            };

            Mapify.LogDebug($"Custom switch '{request.Switch.name}': frog #{result.FrogNumber:0.0} ({result.FrogAngle:0.00}°) " +
                            $"{result.FrogPoint:0.0} m from the joint; generated rails resume at {result.RailEnd[0]:0.0} / {result.RailEnd[1]:0.0} m" +
                            (result.Truncated ? "; truncated by the next switch" : ""));
            return result;
        }

        /// <summary>The branch and the ordinary tracks after it, up to the next junction or switch.</summary>
        private static List<RouteTrack> Follow(RailTrack branch)
        {
            var list = new List<RouteTrack> { new RouteTrack { Track = branch, Forward = true } };
            double length = branch.GetKinkedPointSet().span;
            RailTrack current = branch;
            bool forward = true;
            var seen = new HashSet<RailTrack> { branch };
            while (length < MaxRouteLength)
            {
                if ((forward ? current.outJunction : current.inJunction) != null) break;
                Junction.Branch next = forward ? current.outBranch : current.inBranch;
                if (next == null || !next.track || seen.Contains(next.track)) break;
                Track track = next.track.GetComponent<Track>();
                // Stock switch legs have no Mapify track; other switches draw their own turnout.
                if (!track || track.IsSwitch || track.IsTurntable || next.track.GetKinkedPointSet() == null) break;
                current = next.track;
                forward = next.first;
                seen.Add(current);
                list.Add(new RouteTrack { Track = current, Forward = forward });
                length += current.GetKinkedPointSet().span;
            }
            return list;
        }

        /// <summary>Route stations from the tracks' kinked point sets, relative to <paramref name="origin"/>.</summary>
        private static TurnoutRouteInput Sample(List<RouteTrack> route, EquiPointSet.Point origin, out List<double> arcs)
        {
            var input = new TurnoutRouteInput();
            arcs = new List<double>();
            Vector3 previous = Vector3.zero;
            double arc = 0;
            for (int t = 0; t < route.Count; t++)
            {
                RouteTrack rt = route[t];
                EquiPointSet.Point[] points = rt.Track.GetKinkedPointSet().points;
                rt.FirstStation = input.Positions.Count;
                rt.StartS = arc;
                for (int k = t == 0 ? 0 : 1; k < points.Length; k++)
                {
                    EquiPointSet.Point p = points[rt.Forward ? k : points.Length - 1 - k];
                    var position = (Vector3)(p.position - origin.position);
                    if (input.Positions.Count > 0) arc += Vector3.Distance(previous, position);
                    previous = position;
                    input.Positions.Add(position);
                    input.Forwards.Add(rt.Forward ? p.forward : -p.forward);
                    input.Ups.Add(p.up);
                    arcs.Add(arc);
                }
                if (t > 0) rt.FirstStation--; // shares its first point with the previous track's last station
                if (t > 0) rt.StartS = arcs[rt.FirstStation];
                route[t] = rt;
            }
            return input;
        }

        /// <summary>Leaves out the generated rails before station <paramref name="railEnd"/> and the sleepers before <paramref name="tieEnd"/>.</summary>
        private static void RegisterClips(List<RouteTrack> route, List<double> arcs, int railEnd, double tieEnd)
        {
            for (int t = 0; t < route.Count; t++)
            {
                RouteTrack rt = route[t];
                EquiPointSet points = rt.Track.GetKinkedPointSet();
                int count = points.points.Length;
                int lastStation = rt.FirstStation + count - 1;
                if (railEnd <= rt.FirstStation && tieEnd <= rt.StartS) break;
                if (railEnd >= lastStation && tieEnd >= arcs[Math.Min(lastStation, arcs.Count - 1)])
                {
                    TurnoutTrackClips.ClipAll(rt.Track);
                    continue;
                }
                int local = Mathf.Clamp(railEnd - rt.FirstStation, 0, count - 1);
                double span = Math.Max(0, tieEnd - rt.StartS);
                if (rt.Forward)
                    TurnoutTrackClips.ClipStart(rt.Track, local, span);
                else
                    TurnoutTrackClips.ClipEnd(rt.Track, count - 1 - local, points.span - span);
            }
        }
    }
}
