using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace ReentrySoot
{
    public class ModuleReentrySoot : PartModule
    {
        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#RS_PAW_soot")]
        public string sootStatus = "0 %";

        [KSPField(isPersistant = true)]
        public double totalSootTime;

        [KSPField(guiActive = false, guiActiveEditor = false, guiName = "#RS_Debug_sootPercent", guiFormat = "F0", guiUnits = " %")]
        [UI_FloatRange(minValue = 0f, maxValue = 100f, stepIncrement = 5f)]
        public float debugSootPercent;

        // Dominant heating / airflow direction in part-local space (for windward soot bake).
        [KSPField(isPersistant = true)]
        public bool hasDominantSootFlow;

        [KSPField(isPersistant = true)]
        public float dominantSootFlowX;

        [KSPField(isPersistant = true)]
        public float dominantSootFlowY = 1f;

        [KSPField(isPersistant = true)]
        public float dominantSootFlowZ;

        [KSPField(isPersistant = true)]
        public float strongestSootRate;

        private TankSootOverlay sootOverlay;
        private float nextOverlayRetryTime;
        private bool overlayWarningLogged;
        private float lastDebugSootPercent;
        private bool isDuplicateModule;

        private bool VisualsEnabled
        {
            get
            {
                ReentrySootParameters parameters = ReentrySootParameters.Instance;
                return parameters == null || parameters.enableVisuals;
            }
        }

        private float AccumulationScale
        {
            get
            {
                ReentrySootParameters parameters = ReentrySootParameters.Instance;
                return parameters != null ? Mathf.Max(0.01f, parameters.accumulationScale) : 1f;
            }
        }

        private float MaxOpacity
        {
            get
            {
                ReentrySootParameters parameters = ReentrySootParameters.Instance;
                return parameters != null ? parameters.maxOpacity : 0.92f;
            }
        }

        private bool DescentOnly
        {
            get
            {
                ReentrySootParameters parameters = ReentrySootParameters.Instance;
                return parameters == null || parameters.descentOnly;
            }
        }

        private bool DebugMode
        {
            get
            {
                ReentrySootParameters parameters = ReentrySootParameters.Instance;
                return parameters != null && parameters.debugMode;
            }
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            // Older MM patches / craft persistence could leave two copies on LF+Ox tanks.
            // Only the first module owns visuals and PAW controls.
            if (IsDuplicateOnPart())
            {
                isDuplicateModule = true;
                DisableDuplicateUi();
                return;
            }

            if (!HighLogic.LoadedSceneIsFlight)
            {
                return;
            }

            debugSootPercent = ReentrySootMath.EvaluateSootAmount(totalSootTime) * 100f;
            lastDebugSootPercent = debugSootPercent;
            SetupDebugUi();
            InitializeOverlay();
            UpdateSootVisuals();
            UpdateSootStatusPaw();
        }

        public void FixedUpdate()
        {
            if (isDuplicateModule
                || !HighLogic.LoadedSceneIsFlight
                || part == null
                || vessel == null
                || !VisualsEnabled
                || (DescentOnly && vessel.verticalSpeed >= -0.5))
            {
                return;
            }

            double delta = TimeWarp.fixedDeltaTime;
            if (delta <= 0.0)
            {
                return;
            }

            float rate = ReentrySootMath.EvaluateAccumulationRate(vessel);
            if (rate > 0.001f)
            {
                CaptureDominantFlow(rate);
                totalSootTime += delta * rate * AccumulationScale;
            }
        }

        public override void OnUpdate()
        {
            base.OnUpdate();
            if (isDuplicateModule || !HighLogic.LoadedSceneIsFlight || part == null || vessel == null)
            {
                return;
            }

            ApplyDebugSliderChange();
            UpdateSootVisuals();
            UpdateSootStatusPaw();
            SyncDebugUi();
        }

        public void LateUpdate()
        {
            if (isDuplicateModule || !HighLogic.LoadedSceneIsFlight || part == null)
            {
                return;
            }

            if (sootOverlay != null && sootOverlay.HasLostOverlays())
            {
                InitializeOverlay();
                UpdateSootVisuals();
            }

            if (sootOverlay != null)
            {
                // After stock mouse/heat highlighting restores materials.
                sootOverlay.LateTick();
            }
        }

        private bool IsDuplicateOnPart()
        {
            if (part == null)
            {
                return false;
            }

            List<ModuleReentrySoot> modules = part.FindModulesImplementing<ModuleReentrySoot>();
            if (modules == null || modules.Count <= 1)
            {
                return false;
            }

            return !ReferenceEquals(modules[0], this);
        }

        private void DisableDuplicateUi()
        {
            Fields["sootStatus"].guiActive = false;
            Fields["sootStatus"].guiActiveEditor = false;
            Fields["debugSootPercent"].guiActive = false;
            Fields["debugSootPercent"].guiActiveEditor = false;
            Events["DebugAddSoot"].guiActive = false;
            Events["DebugRemoveSoot"].guiActive = false;
            Events["DebugMaxSoot"].guiActive = false;
            Events["DebugClearSoot"].guiActive = false;
            isEnabled = false;
            enabled = false;
        }

        public void OnDestroy()
        {
            if (sootOverlay != null)
            {
                sootOverlay.Dispose();
                sootOverlay = null;
            }
        }

        [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "#RS_Debug_addSoot")]
        public void DebugAddSoot()
        {
            SetSootAmount(ReentrySootMath.EvaluateSootAmount(totalSootTime) + 0.1f);
        }

        [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "#RS_Debug_removeSoot")]
        public void DebugRemoveSoot()
        {
            SetSootAmount(ReentrySootMath.EvaluateSootAmount(totalSootTime) - 0.1f);
        }

        [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "#RS_Debug_maxSoot")]
        public void DebugMaxSoot()
        {
            SetSootAmount(1f);
        }

        [KSPEvent(guiActive = false, guiActiveEditor = false, guiName = "#RS_Debug_clearSoot")]
        public void DebugClearSoot()
        {
            SetSootAmount(0f);
        }

        private void SetSootAmount(float amount, bool propagateSymmetry = true)
        {
            amount = Mathf.Clamp01(amount);
            totalSootTime = ReentrySootMath.ExposureForSootAmount(amount);
            debugSootPercent = amount * 100f;
            lastDebugSootPercent = debugSootPercent;
            if (amount > 0.001f && !hasDominantSootFlow)
            {
                AssignDebugFlowLocal();
            }

            UpdateSootVisuals();
            UpdateSootStatusPaw();

            // PAW slider / buttons only touch the selected part — mirror to symmetry twins.
            if (!propagateSymmetry || part == null || part.symmetryCounterparts == null)
            {
                return;
            }

            for (int i = 0; i < part.symmetryCounterparts.Count; i++)
            {
                Part twin = part.symmetryCounterparts[i];
                if (twin == null)
                {
                    continue;
                }

                ModuleReentrySoot module = twin.FindModuleImplementing<ModuleReentrySoot>();
                if (module != null && !ReferenceEquals(module, this))
                {
                    module.SetSootAmount(amount, false);
                }
            }
        }

        private void AssignDebugFlowLocal()
        {
            if (part == null)
            {
                dominantSootFlowX = 0f;
                dominantSootFlowY = 0f;
                dominantSootFlowZ = 1f;
                hasDominantSootFlow = true;
                strongestSootRate = 1f;
                return;
            }

            // Shared world windward for every part so pad/debug comparisons look consistent.
            // (Per-part random flow made identical tanks appear "unchanged" on the leeward side.)
            Vector3 worldIncoming = Vector3.forward;
            Vector3 local = part.transform.InverseTransformDirection(worldIncoming);
            if (local.sqrMagnitude < 1e-4f)
            {
                local = Vector3.forward;
            }

            local.Normalize();
            dominantSootFlowX = local.x;
            dominantSootFlowY = local.y;
            dominantSootFlowZ = local.z;
            hasDominantSootFlow = true;
            strongestSootRate = Mathf.Max(strongestSootRate, 1f);
        }

        private void ApplyDebugSliderChange()
        {
            if (!DebugMode)
            {
                return;
            }

            debugSootPercent = Mathf.Clamp(debugSootPercent, 0f, 100f);
            // Ignore sub-percent chatter while dragging; still responsive to the 5% UI steps.
            if (Mathf.Abs(debugSootPercent - lastDebugSootPercent) >= 0.5f)
            {
                SetSootAmount(debugSootPercent * 0.01f);
            }
        }

        private void InitializeOverlay()
        {
            if (sootOverlay != null)
            {
                sootOverlay.Dispose();
                sootOverlay = null;
            }

            if (!VisualsEnabled || part == null)
            {
                return;
            }

            if (!ReentrySootMaterialLibrary.IsReady)
            {
                nextOverlayRetryTime = Time.unscaledTime + 30f;
                if (!overlayWarningLogged)
                {
                    overlayWarningLogged = true;
                    Debug.LogWarning(
                        "[ReentrySoot] Soot visuals off on " + part.name +
                        ": no compatible translucent material was found.");
                }

                return;
            }

            if (!hasDominantSootFlow && ReentrySootMath.EvaluateSootAmount(totalSootTime) > 0.001f)
            {
                AssignDebugFlowLocal();
            }

            sootOverlay = TankSootOverlay.Create(part, GetDominantFlowLocal());
            if (sootOverlay == null)
            {
                nextOverlayRetryTime = Time.unscaledTime + 5f;
                if (!overlayWarningLogged)
                {
                    overlayWarningLogged = true;
                    Debug.LogWarning("[ReentrySoot] Could not identify a tank renderer on part " + part.name);
                }
            }
        }

        private void UpdateSootVisuals()
        {
            if (!VisualsEnabled)
            {
                if (sootOverlay != null)
                {
                    sootOverlay.Dispose();
                    sootOverlay = null;
                }

                return;
            }

            if (sootOverlay == null && Time.unscaledTime >= nextOverlayRetryTime)
            {
                InitializeOverlay();
            }

            if (sootOverlay == null)
            {
                return;
            }

            float amount = ReentrySootMath.EvaluateSootAmount(totalSootTime);
            sootOverlay.Update(amount, MaxOpacity, GetDominantFlowLocal(), amount > 0.001f);
        }

        private void CaptureDominantFlow(float rate)
        {
            if (part == null || vessel == null)
            {
                return;
            }

            Vector3 velocity = vessel.srf_velocity;
            if (velocity.sqrMagnitude < 1f)
            {
                if (!hasDominantSootFlow)
                {
                    AssignDebugFlowLocal();
                }

                return;
            }

            // Incoming air in part-local space — windward faces this direction.
            Vector3 localIncomingAir = part.transform.InverseTransformDirection((-velocity).normalized).normalized;
            if (hasDominantSootFlow && rate < strongestSootRate + 0.02f)
            {
                return;
            }

            dominantSootFlowX = localIncomingAir.x;
            dominantSootFlowY = localIncomingAir.y;
            dominantSootFlowZ = localIncomingAir.z;
            strongestSootRate = Mathf.Max(strongestSootRate, rate);
            hasDominantSootFlow = true;
        }

        private Vector3 GetDominantFlowLocal()
        {
            if (!hasDominantSootFlow)
            {
                return Vector3.up;
            }

            Vector3 localFlow = new Vector3(dominantSootFlowX, dominantSootFlowY, dominantSootFlowZ);
            return localFlow.sqrMagnitude < 1e-6f ? Vector3.up : localFlow.normalized;
        }

        private void UpdateSootStatusPaw()
        {
            float amount = ReentrySootMath.EvaluateSootAmount(totalSootTime);
            sootStatus = Mathf.RoundToInt(amount * 100f) + " %";
            Fields["sootStatus"].guiActive = VisualsEnabled && (DebugMode || amount > 0.001f);
        }

        private void SetupDebugUi()
        {
            SyncDebugUi();
        }

        private void SyncDebugUi()
        {
            bool showDebug = DebugMode;
            Events["DebugAddSoot"].guiActive = showDebug;
            Events["DebugRemoveSoot"].guiActive = showDebug;
            Events["DebugMaxSoot"].guiActive = showDebug;
            Events["DebugClearSoot"].guiActive = showDebug;
            Fields["debugSootPercent"].guiActive = showDebug;

            // Only mirror the stored amount when the player is not actively dragging the slider.
            if (showDebug && Mathf.Abs(debugSootPercent - lastDebugSootPercent) <= 0.1f)
            {
                float actualPercent = ReentrySootMath.EvaluateSootAmount(totalSootTime) * 100f;
                debugSootPercent = actualPercent;
                lastDebugSootPercent = actualPercent;
            }
        }

        public override string GetInfo()
        {
            return Localizer.Format("#RS_ModuleInfo");
        }
    }
}
