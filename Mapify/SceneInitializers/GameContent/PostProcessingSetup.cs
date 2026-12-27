// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System.Linq;
using Mapify.Utils;
using SCPE;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace Mapify.SceneInitializers.GameContent
{
    public class PostProcessingSetup : SceneSetup
    {
        /// <summary>The name <see cref="GraphicsOptions.GlobalPostProcessVolume" /> finds the volume by.</summary>
        private const string VOLUME_NAME = "[GlobalPostProcessing]";

        /// <seealso cref="GraphicsOptions.GlobalPostProcessVolume" />
        public override void Run()
        {
            GameObject obj = GameObject.Find(VOLUME_NAME);
            if (obj == null && AdoptCopiedVolume() is GameObject copy)
            {
                // The stock volume keeps its own profile, exactly as on the stock map.
                Mapify.LogDebug($"Using the copied stock post-processing volume '{copy.name}'");
                copy.name = VOLUME_NAME;
                return;
            }

            obj = obj ? obj : new GameObject(VOLUME_NAME);
            Layer.PostProcessing.Apply(obj);
            PostProcessVolume volume = obj.WithComponent<PostProcessVolume>();
            volume.isGlobal = true;
            PostProcessProfile profile = volume.profile;
            if (!profile.HasSettings<AmbientOcclusion>()) profile.AddSettings<AmbientOcclusion>();
            if (!profile.HasSettings<AutoExposure>()) profile.AddSettings<AutoExposure>();
            if (!profile.HasSettings<Bloom>()) profile.AddSettings<Bloom>();
            if (!profile.HasSettings<ColorGrading>()) profile.AddSettings<ColorGrading>();
            if (!profile.HasSettings<MotionBlur>()) profile.AddSettings<MotionBlur>();
            if (!profile.HasSettings<Sunshafts>()) profile.AddSettings<Sunshafts>();
        }

        /// <summary>
        ///     The stock global volume that <see cref="GameSceneSetup" /> instantiated from the copied
        ///     <c>[GlobalPostProcessing]</c> service, which Unity names with a "(Clone)" suffix.
        /// </summary>
        /// <remarks>
        ///     Adding a second global volume beside it left two volumes with sun shafts (the weather
        ///     warns and picks one) and gave the graphics options the new, default one: they could not
        ///     find its AmplifyOcclusionEffect, and their switches missed the stock effects still active
        ///     in the copy.
        /// </remarks>
        private static GameObject AdoptCopiedVolume()
        {
            return Object.FindObjectsOfType<PostProcessVolume>()
                .Where(v => v.isGlobal && v.name.StartsWith(VOLUME_NAME))
                .Select(v => v.gameObject)
                .FirstOrDefault();
        }
    }
}
