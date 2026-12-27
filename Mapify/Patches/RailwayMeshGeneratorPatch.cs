// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Collections.Generic;
using DV;
using HarmonyLib;
using Mapify.Editor;
using Mapify.Map;
using Mapify.Utils;
using MeshXtensions;
using Unity.Jobs;
using UnityEngine;

namespace Mapify.Patches
{
    internal static class TrackComponentCache
    {
        private static readonly Dictionary<int, Track> Cache = new Dictionary<int, Track>();

        internal static Track Get(RailTrack rt)
        {
            int id = rt.GetInstanceID();
            if (!Cache.TryGetValue(id, out Track track) || track == null)
            {
                track = rt.GetComponent<Track>();
                Cache[id] = track;
            }
            return track;
        }

        internal static void Clear() => Cache.Clear();
    }

    /// <summary>
    /// Honors the per-track ballast flag, and leaves out the rails that a
    /// procedural turnout draws itself (<see cref="TurnoutTrackClips"/>).
    /// </summary>
    [HarmonyPatch(typeof(RailwayMeshGenerator), nameof(RailwayMeshGenerator.ScheduleGenerateBaseAndRail))]
    public class RailwayMeshGenerator_ScheduleGenerateBaseAndRail_Patch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(RailwayMeshGenerator __instance, TrackChunk chunk, List<(MeshSweeperJob, JobHandle, Mesh)> ___activeJobs, Vector2[] ___gravelShapePoints, Vector2[] ___leftRailShapePoints,
            Vector2[] ___rightRailShapePoints)
        {
            if (Maps.IsDefaultMap)
                return true;

            Vector3 position = chunk.track.transform.position;
            Vector3 globalOffset = -position;

            TrackChunkPoolObject ballastPoolObject = null;
            if (TrackComponentCache.Get(chunk.track).generateBallast)
            {
                ballastPoolObject = TrackChunkPoolObject.TakeFromPool(__instance.parent, position);
                ballastPoolObject.SetMaterial(__instance.baseMat);
                BaseType baseType = chunk.track.baseType;
                UVType basePathUv = baseType.basePathUV;
                float basePathUvScale = baseType.basePathUVScale;
                UVType baseShapeUv = baseType.baseShapeUV;
                float baseShapeUvScale = baseType.baseShapeUVScale;
                MeshSweeperJob ballastMeshSweeper = new MeshSweeperJob(chunk.pointSet, chunk.minIndex, chunk.maxIndex, globalOffset, ___gravelShapePoints, basePathUv, basePathUvScale, baseShapeUv, baseShapeUvScale);
                ___activeJobs.Add((ballastMeshSweeper, ballastMeshSweeper.ScheduleSelf(), ballastPoolObject.mesh));
            }

            int railFrom = chunk.minIndex, railTo = chunk.maxIndex;
            if (TurnoutTrackClips.TryGet(chunk.track, out TurnoutTrackClips.Clip clip)
                && !TurnoutTrackClips.RailRange(clip, chunk.minIndex, chunk.maxIndex, chunk.pointSet.points.Length, out railFrom, out railTo))
            {
                chunk.AssignPoolObjects(ballastPoolObject);
                return false;
            }

            TrackChunkPoolObject leftRailPoolObject = TrackChunkPoolObject.TakeFromPool(__instance.parent, position);
            TrackChunkPoolObject rightRailPoolObject = TrackChunkPoolObject.TakeFromPool(__instance.parent, position);
            chunk.AssignPoolObjects(ballastPoolObject, leftRailPoolObject, rightRailPoolObject);
            leftRailPoolObject.SetMaterial(__instance.railMat);
            rightRailPoolObject.SetMaterial(__instance.railMat);
            MeshSweeperJob leftRailMeshSweeper = new MeshSweeperJob(chunk.pointSet, railFrom, railTo, globalOffset, ___leftRailShapePoints, UVType.DistanceTiled, 1f, UVType.Equidistant, 1f, capEnd: true);
            MeshSweeperJob rightRailMeshSweeper = new MeshSweeperJob(chunk.pointSet, railFrom, railTo, globalOffset, ___rightRailShapePoints, UVType.DistanceTiled, 1f, UVType.Equidistant, 1f, capEnd: true);
            ___activeJobs.Add((leftRailMeshSweeper, leftRailMeshSweeper.ScheduleSelf(), leftRailPoolObject.mesh));
            ___activeJobs.Add((rightRailMeshSweeper, rightRailMeshSweeper.ScheduleSelf(), rightRailPoolObject.mesh));
            return false;
        }
    }

    /// <summary>
    /// Honors the per-track sleeper flag, and leaves out the sleepers under a
    /// procedural turnout's ties (<see cref="TurnoutTrackClips"/>).
    /// </summary>
    [HarmonyPatch(typeof(RailwayMeshGenerator), nameof(RailwayMeshGenerator.UpdateSleepersData))]
    public class RailwayMeshGenerator_UpdateSleepersData_Patch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(RailwayMeshGenerator __instance, TrackChunk chunk)
        {
            if (Maps.IsDefaultMap) return true;

            var track = TrackComponentCache.Get(chunk.track);
            if (!track.generateSleepers) return false;
            if (!TurnoutTrackClips.TryGet(chunk.track, out TurnoutTrackClips.Clip clip)) return true;
            if (!TurnoutTrackClips.SleeperRange(clip, chunk.pointSet, chunk.minIndex, chunk.maxIndex, out int from, out int to)) return false;

            var job = new PlaceSleepersAppendJob(__instance.sleepersAnchorsTransformBufferData, __instance.sleepersAnchorsPositions, chunk.pointSet, from, to,
                chunk.track.baseType.randomizeAnchorDirection, chunk.track.baseType.sleeperVerticalOffset);
            __instance.sleepersHandle = job.Schedule(__instance.sleepersHandle);
            __instance.sleepersUpdated = true;
            return false;
        }
    }

    /// <summary>
    /// The distant ballast follows the per-track ballast flag too: open-deck
    /// bridges and tracks on a map's own ballast bed get no LOD prism.
    /// </summary>
    [HarmonyPatch(typeof(RailwayLodGenerator), nameof(RailwayLodGenerator.GetRailTracks))]
    public class RailwayLodGenerator_GetRailTracks_Patch
    {
        private static void Postfix(List<RailTrack> __result)
        {
            if (Maps.IsDefaultMap || __result == null) return;
            int before = __result.Count;
            __result.RemoveAll(rt =>
            {
                var track = rt ? rt.GetComponent<Track>() : null;
                return track != null && !track.generateBallast;
            });
            Mapify.LogDebug($"Railway LOD: {before - __result.Count} of {before} tracks without generated ballast left out");
        }
    }
}
