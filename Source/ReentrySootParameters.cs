using KSP.Localization;

namespace ReentrySoot
{
    public class ReentrySootParameters : GameParameters.CustomParameterNode
    {
        public override string Title => Localizer.Format("#RS_ParamTitle");
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override string Section => "ReentrySoot";
        public override string DisplaySection => Localizer.Format("#RS_ParamSection");
        public override int SectionOrder => 0;
        public override bool HasPresets => true;

        [GameParameters.CustomParameterUI("#RS_ParamEnableVisuals", toolTip = "#RS_ParamEnableVisuals_tip")]
        public bool enableVisuals = true;

        [GameParameters.CustomParameterUI("#RS_ParamDescentOnly", toolTip = "#RS_ParamDescentOnly_tip")]
        public bool descentOnly = true;

        [GameParameters.CustomParameterUI("#RS_ParamDebugMode", toolTip = "#RS_ParamDebugMode_tip")]
        public bool debugMode = false;

        [GameParameters.CustomFloatParameterUI(
            "#RS_ParamAccumulationScale",
            toolTip = "#RS_ParamAccumulationScale_tip",
            minValue = 0.25f,
            maxValue = 3f,
            stepCount = 55,
            displayFormat = "F2")]
        public float accumulationScale = 1f;

        [GameParameters.CustomFloatParameterUI(
            "#RS_ParamMaxOpacity",
            toolTip = "#RS_ParamMaxOpacity_tip",
            minValue = 0.35f,
            maxValue = 0.9f,
            stepCount = 55,
            displayFormat = "F2")]
        public float maxOpacity = 0.78f;

        public static ReentrySootParameters Instance =>
            HighLogic.CurrentGame?.Parameters.CustomParams<ReentrySootParameters>();

        public override void SetDifficultyPreset(GameParameters.Preset preset)
        {
            switch (preset)
            {
                case GameParameters.Preset.Easy:
                    enableVisuals = false;
                    descentOnly = true;
                    debugMode = false;
                    accumulationScale = 0.6f;
                    maxOpacity = 0.6f;
                    break;
                case GameParameters.Preset.Hard:
                    enableVisuals = true;
                    descentOnly = true;
                    debugMode = false;
                    accumulationScale = 1.4f;
                    maxOpacity = 0.88f;
                    break;
                default:
                    enableVisuals = true;
                    descentOnly = true;
                    debugMode = false;
                    accumulationScale = 1f;
                    maxOpacity = 0.78f;
                    break;
            }
        }
    }
}
