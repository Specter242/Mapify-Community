using UnityEngine;

namespace Mapify.Utils
{
    internal static class PlayerGround
    {
        public static bool TryFindTerrain(Vector3 position, out Vector3 ground)
        {
            Vector3 origin = new Vector3(position.x, LevelInfo.WorldSize.y + WorldMover.currentMove.y + 1f, position.z);
            bool found = Physics.Raycast(origin, Vector3.down, out RaycastHit hit,
                LevelInfo.WorldSize.y + 100f, LayerMask.GetMask("Terrain"), QueryTriggerInteraction.Ignore);
            ground = hit.point;
            return found;
        }
    }
}
