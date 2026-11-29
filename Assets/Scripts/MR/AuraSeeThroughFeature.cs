using UnityEngine;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.NativeTypes;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PokemonYellowMR.MR
{
    /// <summary>
    /// Aura (Android XR) see-through: requests the OpenXR alpha-blend
    /// environment mode when the session begins, replacing Meta's
    /// OVRPassthroughLayer. SetEnvironmentBlendMode is only reachable from an
    /// OpenXRFeature. Logs every change the runtime reports, so the actual
    /// mode on the Aura's optical (additive) display is visible in logcat.
    /// </summary>
#if UNITY_EDITOR
    [UnityEditor.XR.OpenXR.Features.OpenXRFeature(UiName = "Pokemon Yellow MR: Aura See-Through",
        BuildTargetGroups = new[] { BuildTargetGroup.Android },
        Company = "Farrah",
        Desc = "Requests the alpha-blend environment blend mode (see-through) at session start.",
        Version = "0.1.0",
        FeatureId = FeatureId)]
#endif
    public class AuraSeeThroughFeature : OpenXRFeature
    {
        public const string FeatureId = "com.farrah.pokemonyellowmr.aura-see-through";

        protected override void OnSessionBegin(ulong xrSession)
        {
            SetEnvironmentBlendMode(XrEnvironmentBlendMode.AlphaBlend);
            Debug.Log("[AuraSeeThrough] requested environment blend mode AlphaBlend");
        }

        protected override void OnEnvironmentBlendModeChange(XrEnvironmentBlendMode mode)
        {
            Debug.Log("[AuraSeeThrough] environment blend mode is now " + mode);
        }
    }
}
