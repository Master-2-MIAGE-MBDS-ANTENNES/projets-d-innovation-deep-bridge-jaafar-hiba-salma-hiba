using System;

namespace DeepBridge.Processing.Quantification
{
    /// <summary>
    /// Combined result of NASCET and ESCT quantification on an AI-generated 3D mask.
    /// </summary>
    public class StenosisResult3D
    {
        // ---- NASCET (via existing NascentCalculator, unmodified) ----

        public double NascetPercentage { get; set; }
        public double NascetStenosisDiameterMm { get; set; }
        public double NascetReferenceDiameterMm { get; set; }

        /// <summary>"Calculated (Existing Method)" or error message.</summary>
        public string NascetStatus { get; set; } = "Not calculated";

        // ---- ESCT ----

        /// <summary>
        /// ESCT stenosis percentage.
        /// 0 when EsctStatus == "NOT_CALCULABLE".
        /// Never fabricated from lumen-only data.
        /// </summary>
        public double EsctPercentage { get; set; }

        public double EsctStenosisDiameterMm { get; set; }
        public double EsctReferenceDiameterMm { get; set; }

        /// <summary>"NOT_CALCULABLE" or "Calculated (…)". Never silently estimated.</summary>
        public string EsctStatus { get; set; } = "Not calculated";

        /// <summary>Human-readable reason when EsctStatus == "NOT_CALCULABLE".</summary>
        public string EsctReason { get; set; } = string.Empty;

        /// <summary>Informational: minimum lumen diameter in mm (NOT the outer wall). Available even when EsctStatus=NOT_CALCULABLE.</summary>
        public double EsctLumenMinDiameterMm { get; set; }

        /// <summary>Informational: maximum lumen diameter in mm (proxy for common carotid). NOT the outer vessel diameter.</summary>
        public double EsctLumenMaxDiameterMm { get; set; }

        // ---- Alias properties for MainWindow.xaml.cs ----

        /// <summary>NASCET stenosis percent (alias for NascetPercentage).</summary>
        public double NascetStenosisPercent => NascetPercentage;

        /// <summary>ESCT stenosis percent alias. 0 when not calculable.</summary>
        public double EsctStenosisPercent => EsctPercentage;

        /// <summary>Alias: minimum lumen area in mm² (from NASCET diameter, informational).</summary>
        public double MinimumLumenAreaMm2 => NascetStenosisDiameterMm;

        /// <summary>Alias: reference diameter in mm² (from NASCET, informational).</summary>
        public double ReferenceHealthyAreaMm2 => NascetReferenceDiameterMm;

        /// <summary>StenosisPercent alias for ReportGenerator compatibility.</summary>
        public double StenosisPercent => NascetPercentage;
    }
}
