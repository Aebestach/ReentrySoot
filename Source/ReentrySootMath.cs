using UnityEngine;

namespace ReentrySoot
{
    /// <summary>
    /// Maps effective reentry exposure time to a 0..1 soot coverage curve.
    /// Defaults assume a hard Kerbin reentry reaches ~half char in about a minute
    /// of peak heating, and near-full coverage after a few minutes of equivalent exposure.
    /// </summary>
    internal static class ReentrySootMath
    {
        internal const float DefaultMidSeconds = 55f;
        internal const float DefaultEndSeconds = 160f;
        internal const float MinSurfaceSpeed = 280f;
        internal const float ReferenceDynPressureKpa = 22f;
        internal const float ReferenceSpeed = 1800f;
        internal static float EvaluateSootAmount(double totalExposureSeconds)
        {
            if (totalExposureSeconds <= 0.0)
            {
                return 0f;
            }

            float mid = DefaultMidSeconds;
            float end = Mathf.Max(DefaultEndSeconds, mid + 1f);
            float t = (float)totalExposureSeconds;

            if (t <= mid)
            {
                float u = Mathf.Clamp01(t / mid);
                return 0.5f * u * u;
            }

            float v = Mathf.Clamp01((t - mid) / (end - mid));
            // Opacity is capped separately; coverage itself can still reach 100%.
            return Mathf.Lerp(0.5f, 1f, v * v * (3f - 2f * v));
        }

        /// <summary>Inverse of EvaluateSootAmount, used by the PAW debug control.</summary>
        internal static double ExposureForSootAmount(float sootAmount)
        {
            sootAmount = Mathf.Clamp01(sootAmount);
            if (sootAmount <= 0f)
            {
                return 0.0;
            }

            // A tiny binary search keeps this exactly aligned if the display curve changes later.
            float low = 0f;
            float high = DefaultEndSeconds;
            for (int i = 0; i < 20; i++)
            {
                float middle = (low + high) * 0.5f;
                if (EvaluateSootAmount(middle) < sootAmount)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            return (low + high) * 0.5f;
        }

        /// <summary>
        /// Instantaneous soot accumulation rate from atmospheric heating proxies.
        /// </summary>
        internal static float EvaluateAccumulationRate(Vessel vessel)
        {
            if (vessel == null || !vessel.mainBody.atmosphere || vessel.atmDensity <= 1e-8)
            {
                return 0f;
            }

            float speed = (float)vessel.srfSpeed;
            if (speed < MinSurfaceSpeed)
            {
                return 0f;
            }

            float dynKpa = (float)vessel.dynamicPressurekPa;
            float speedFactor = Mathf.Clamp01((speed - MinSurfaceSpeed) / (ReferenceSpeed - MinSurfaceSpeed));
            // Emphasize peak heating: dyn pressure alone can spike near periapsis.
            float pressureFactor = Mathf.Clamp01(dynKpa / ReferenceDynPressureKpa);
            float machBoost = Mathf.Clamp01(((float)vessel.mach - 1.5f) / 8f);

            float rate = pressureFactor * (0.45f + 0.55f * speedFactor);
            rate *= 0.75f + 0.55f * machBoost;
            // Very thin high-alt plasma still chars a little when Mach is huge.
            if (dynKpa < 1.5f && vessel.mach > 5.0)
            {
                rate = Mathf.Max(rate, Mathf.Clamp01(((float)vessel.mach - 5f) / 12f) * 0.22f);
            }

            return Mathf.Clamp01(rate);
        }
    }
}
