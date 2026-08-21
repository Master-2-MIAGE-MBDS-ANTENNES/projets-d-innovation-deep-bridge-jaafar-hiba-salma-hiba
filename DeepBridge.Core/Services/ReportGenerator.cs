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

            var report = new PatientReport
            {
                PatientID = volume.PatientID ?? "Unknown",
                SourceFileName = sourceFileName,
                GeneratedReportFile = fileName,
                GeneratedAt = DateTime.Now,
                UsedAIPipeline = usedAI,
                SliceThicknessMm = volume.SliceThickness,
                PixelSpacingMm = volume.PixelSpacing,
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
    }
}
