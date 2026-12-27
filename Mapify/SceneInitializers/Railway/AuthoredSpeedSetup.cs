using System.Globalization;
using DV.Common;
using DV.Utils;
using DV.Signs;
using Mapify.Core;
using Mapify.Editor;
using Mapify.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mapify.SceneInitializers.Railway
{
    [SceneSetupPriority(int.MaxValue - 1)]
    public class AuthoredSpeedSetup : SceneSetup
    {
        public override void Run()
        {
            var profiles = Object.FindObjectsOfType<AuthoredTrackSpeed>();
            RsgAuthoredProfiles.Replace(profiles);
            int count = 0, failed = 0;
            foreach (var board in Object.FindObjectsOfType<AuthoredSpeedBoard>())
            {
                // A bad board must never stop the map loading; it only loses its data carrier.
                try
                {
                    Vector3 face = board.transform.forward;
                    Vector3 trackPoint = board.transform.position + board.trackPointOffset;
                    // RSG moves every sign 2 m along cross(up, face) before projecting.
                    // Its data carrier must use the stock offset, independently of
                    // where the owner placed the actual board.
                    var carrier = new GameObject("Authored MPH sign data");
                    carrier.transform.SetParent(board.transform.parent, false);
                    carrier.transform.position = trackPoint - 2f * Vector3.Cross(Vector3.up, face).normalized;
                    carrier.transform.rotation = board.transform.rotation;
                    var data = carrier.AddComponent<SignGeneratorData>();
                    data.signParameters = new[] { new SignParameters {
                        type = SignType.SpeedLimit,
                        signText = SpeedLimitUnits.TensKmh(board.mph).ToString(CultureInfo.InvariantCulture)
                    }};
                    var generator = carrier.AddComponent<SignGenerator>();
                    generator.data = data;
                    // Never call GenerateSign: Start only destroys the generator.
                    // RSG's prefix reads the parameters first; the data survives.
                    var hover = new GameObject("MPH board hover");
                    hover.transform.SetParent(carrier.transform, true);
                    hover.transform.position = board.transform.position;
                    hover.transform.rotation = board.transform.rotation;
                    hover.layer = LayerMask.NameToLayer("Laser_Pointer_Target");
                    var collider = hover.AddComponent<BoxCollider>();
                    collider.size = board.size;
                    collider.isTrigger = true;
                    hover.AddComponent<SignHover>();
                    Object.Destroy(board);
                    count++;
                }
                catch (System.Exception e)
                {
                    if (failed++ == 0) Mapify.LogWarning($"Authored MPH data: skipping board '{board.name}': {e.Message}");
                }
            }
            if (failed > 0) Mapify.LogWarning($"Authored MPH data: {failed} boards skipped");
            if (count > 0) Mapify.LogInfo($"Authored MPH data: {count} invisible sign carriers and hover targets; {profiles.Length} track profiles");
        }
    }
}
