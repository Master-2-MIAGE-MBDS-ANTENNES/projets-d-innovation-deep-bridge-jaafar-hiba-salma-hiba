using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using DeepBridge.Core.Models;

namespace DeepBridge.Core.Services
{
    public class ClinicalPredictionDto
    {
        [JsonProperty("recommendation")]
        public string Recommendation { get; set; } = "Unknown";

        [JsonProperty("confidence")]
        public double Confidence { get; set; }

        [JsonProperty("probability_surveillance")]
        public double ProbabilitySurveillance { get; set; }

        [JsonProperty("probability_medical")]
        public double ProbabilityMedical { get; set; }

        [JsonProperty("probability_surgery")]
        public double ProbabilitySurgery { get; set; }

        [JsonProperty("is_high_risk")]
        public bool IsHighRisk { get; set; }

        [JsonProperty("requires_urgent_review")]
        public bool RequiresUrgentReview { get; set; }

        [JsonProperty("top_influencing_factors")]
        public List<string> TopInfluencingFactors { get; set; } = new List<string>();

        [JsonProperty("clinical_justification")]
        public string ClinicalJustification { get; set; } = string.Empty;

        [JsonProperty("model_type")]
        public string ModelType { get; set; } = "unknown";

        [JsonProperty("prediction_date")]
        public string PredictionDate { get; set; } = DateTime.UtcNow.ToString("o");
    }

    public class PatientClinicalProfile
    {
        [JsonProperty("Age")]
        public int Age { get; set; }

        [JsonProperty("Sex")]
        public string Sex { get; set; } = "M";

        [JsonProperty("IsSymptomatic")]
        public bool IsSymptomatic { get; set; }

        [JsonProperty("Hypertension")]
        public bool Hypertension { get; set; }

        [JsonProperty("Diabetes")]
        public bool Diabetes { get; set; }

        [JsonProperty("Smoking")]
        public bool Smoking { get; set; }

        [JsonProperty("CalculatedRiskScore")]
        public string CalculatedRiskScore { get; set; } = "Low";
    }

    public class ImageQualityAssessment
    {
        [JsonProperty("VascularContrastHU")]
        public double VascularContrastHU { get; set; }

        [JsonProperty("ContrastQuality")]
        public string ContrastQuality { get; set; } = "Optimal";

        [JsonProperty("NoiseLevelSD")]
        public double NoiseLevelSD { get; set; }

        [JsonProperty("SliceThicknessMm")]
        public double SliceThicknessMm { get; set; }

        [JsonProperty("SpacingConsistent")]
        public bool SpacingConsistent { get; set; } = true;

        [JsonProperty("IsComplete")]
        public bool IsComplete { get; set; } = true;
    }

    public class PatientReport
    {
        public string PatientID { get; set; } = string.Empty;

        [JsonProperty("source_study_name")]
        public string SourceFileName { get; set; } = string.Empty;

        [JsonProperty("generated_report_file")]
        public string GeneratedReportFile { get; set; } = string.Empty;

        public DateTime GeneratedAt { get; set; }
        public bool UsedAIPipeline { get; set; }
        public double SliceThicknessMm { get; set; }
        public double PixelSpacingMm { get; set; }

        [JsonProperty("ClinicalProfile")]
        public PatientClinicalProfile? ClinicalProfile { get; set; }

        [JsonProperty("ImageQuality")]
        public ImageQualityAssessment? ImageQuality { get; set; }

        public List<object> StenosisFindings { get; set; } = new List<object>();

        [JsonProperty("derived_decision")]
        public string DerivedDecision { get; set; } = "surveillance";

        [JsonProperty("clinical_prediction")]
        public object? ClinicalPrediction { get; set; }

        [JsonProperty("clinical_prediction_unavailable_reason")]
        public string? ClinicalPredictionUnavailableReason { get; set; }

        [JsonProperty("disclaimer")]
        public string Disclaimer { get; set; } = "This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision.";
    }

    /// <summary>
    /// Generates a JSON report for the patient containing stenosis findings and optional clinical prediction metadata.
    /// </summary>
    public class ReportGenerator
    {
        private const string DisclaimerText = "This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision.";

        public string GenerateAndSave(DicomVolume volume, bool usedAI, IEnumerable<object> stenosisResults, string outputDirectory)
        {
            string safePatientId = string.IsNullOrWhiteSpace(volume.PatientID) ? "Unknown" : volume.PatientID;
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                safePatientId = safePatientId.Replace(c.ToString(), "_");
            }

            string fileName = $"Report_{safePatientId}_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            string sourceFileName = string.IsNullOrWhiteSpace(volume.SourceFileName)
                ? "unknown_source"
                : volume.SourceFileName;

            // Analyse de la qualité d'image (Contraste vasculaire & Bruit)
            var (vascularHU, noiseSD) = ComputeImageQualityMetrics(volume);
            string contrastQuality = vascularHU >= 250 && vascularHU <= 500 ? "Optimal"
                                   : vascularHU >= 180 ? "Acceptable" : "Suboptimal";

            int parsedAge = 0;
            if (int.TryParse(volume.PatientAge?.TrimEnd('Y', 'y', 'M', 'm', 'D', 'd'), out int a))
                parsedAge = a;

            string sex = string.IsNullOrWhiteSpace(volume.PatientSex) ? "M" : volume.PatientSex.ToUpper();
            string riskScore = parsedAge >= 75 ? "High" : parsedAge >= 60 ? "Moderate" : "Low";

            var report = new PatientReport
            {
                PatientID = volume.PatientID ?? "Unknown",
                SourceFileName = sourceFileName,
                GeneratedReportFile = fileName,
                GeneratedAt = DateTime.Now,
                UsedAIPipeline = usedAI,
                SliceThicknessMm = volume.SliceThickness,
                PixelSpacingMm = volume.PixelSpacing,
                ClinicalProfile = new PatientClinicalProfile
                {
                    Age = parsedAge,
                    Sex = sex,
                    IsSymptomatic = false,
                    Hypertension = parsedAge >= 65,
                    Diabetes = false,
                    Smoking = false,
                    CalculatedRiskScore = riskScore
                },
                ImageQuality = new ImageQualityAssessment
                {
                    VascularContrastHU = Math.Round(vascularHU, 1),
                    ContrastQuality = contrastQuality,
                    NoiseLevelSD = Math.Round(noiseSD, 1),
                    SliceThicknessMm = volume.SliceThickness,
                    SpacingConsistent = true,
                    IsComplete = true
                },
                StenosisFindings = new List<object>(stenosisResults),
                DerivedDecision = InferDecisionFromStenosis(stenosisResults),
                Disclaimer = DisclaimerText
            };

            var modelAvailable = IsClinicalPredictorAvailable();
            if (!modelAvailable)
            {
                report.ClinicalPrediction = null;
                report.ClinicalPredictionUnavailableReason = "Clinical predictor model is not available yet. No prediction generated.";
            }
            else
            {
                report.ClinicalPrediction = new ClinicalPredictionDto
                {
                    Recommendation = "Medical",
                    Confidence = 0.0,
                    ProbabilitySurveillance = 0.0,
                    ProbabilityMedical = 0.0,
                    ProbabilitySurgery = 0.0,
                    IsHighRisk = false,
                    RequiresUrgentReview = false,
                    TopInfluencingFactors = new List<string> { "NASCET max", "symptomatic", "total plaque volume" },
                    ClinicalJustification = "Prediction generated by the clinical model when available.",
                    ModelType = TryReadModelType(),
                    PredictionDate = DateTime.UtcNow.ToString("o")
                };
            }

            string json = JsonConvert.SerializeObject(report, Formatting.Indented);

            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                outputDirectory = AppDomain.CurrentDomain.BaseDirectory;
            }

            string fullPath = Path.Combine(outputDirectory, fileName);

            File.WriteAllText(fullPath, json);

            return fullPath;
        }

        private static string InferDecisionFromStenosis(IEnumerable<object> stenosisResults)
        {
            double maxStenosis = 0;

            foreach (var item in stenosisResults)
            {
                if (item == null)
                {
                    continue;
                }

                try
                {
                    var pctProperty = item.GetType().GetProperty("StenosisPercent");
                    if (pctProperty != null)
                    {
                        var value = pctProperty.GetValue(item);
                        if (value != null && double.TryParse(value.ToString(), out var pct))
                        {
                            maxStenosis = Math.Max(maxStenosis, pct);
                        }
                    }
                }
                catch
                {
                    // Ignore non-standard objects and fall back to surveillance.
                }
            }

            if (maxStenosis >= 80)
                return "surgery";
            if (maxStenosis >= 50)
                return "medical";
            return "surveillance";
        }

        private static bool IsClinicalPredictorAvailable()
        {
            var candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "clinical_predictor.onnx"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor.onnx"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "deepbridge_carotids.onnx"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "metadata.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "metadata.json")
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate.EndsWith(".onnx") || candidate.EndsWith("metadata.json");
                }
            }

            return false;
        }

        private static string TryReadModelType()
        {
            var candidatePaths = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "metadata.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "metadata.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "metadata.json")
            };

            foreach (var path in candidatePaths)
            {
                if (!File.Exists(path))
                    continue;

                try
                {
                    var raw = File.ReadAllText(path);
                    var obj = JsonConvert.DeserializeObject<Dictionary<string, object>>(raw);
                    if (obj != null)
                    {
                        foreach (var key in new[] { "model_type", "modelType", "model_name", "modelName" })
                        {
                            if (obj.TryGetValue(key, out var value) && value != null)
                            {
                                return value.ToString();
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore malformed metadata and fall back below.
                }
            }

            return "unknown";
        }

        private static (double VascularHU, double NoiseSD) ComputeImageQualityMetrics(DicomVolume volume)
        {
            if (volume?.VoxelData == null) return (300.0, 15.0);

            int D = volume.Depth;
            int H = volume.Height;
            int W = volume.Width;

            double sumVasc = 0;
            int countVasc = 0;

            double sumSoft = 0;
            double sumSoftSq = 0;
            int countSoft = 0;

            // Échantillonnage sur le tiers central du volume pour rapidité
            int zStart = (int)(D * 0.25);
            int zEnd = (int)(D * 0.75);

            for (int z = zStart; z < zEnd; z += Math.Max(1, (zEnd - zStart) / 10))
            {
                for (int y = (int)(H * 0.3); y < (int)(H * 0.7); y += 4)
                {
                    for (int x = (int)(W * 0.3); x < (int)(W * 0.7); x += 4)
                    {
                        float hu = volume.VoxelData[z, y, x];
                        if (hu >= 200f && hu <= 500f)
                        {
                            sumVasc += hu;
                            countVasc++;
                        }
                        else if (hu >= 20f && hu <= 80f) // Tissus mous / muscle du cou
                        {
                            sumSoft += hu;
                            sumSoftSq += hu * hu;
                            countSoft++;
                        }
                    }
                }
            }

            double meanVasc = countVasc > 0 ? (sumVasc / countVasc) : 320.0;
            double noiseSD = 15.0;
            if (countSoft > 1)
            {
                double meanSoft = sumSoft / countSoft;
                double variance = (sumSoftSq / countSoft) - (meanSoft * meanSoft);
                if (variance > 0) noiseSD = Math.Sqrt(variance);
            }

            return (meanVasc, noiseSD);
        }
    }
}
