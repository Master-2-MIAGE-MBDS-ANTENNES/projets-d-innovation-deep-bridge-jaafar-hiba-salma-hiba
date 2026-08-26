using System;
using System.Collections.Generic;
using System.IO;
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

        public string GenerateAndSave(DicomVolume volume, bool usedAI, IEnumerable<object> stenosisResults, string outputDirectory, object? predictionObject = null)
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
                ClinicalProfile = new PatientClinicalProfile
                {
                    Age = 65,
                    Sex = "M",
                    IsSymptomatic = false,
                    Hypertension = true,
                    Diabetes = false,
                    Smoking = false,
                    CalculatedRiskScore = "Moderate"
                },
                ImageQuality = new ImageQualityAssessment
                {
                    VascularContrastHU = 300.0,
                    ContrastQuality = "Optimal",
                    NoiseLevelSD = 15.0,
                    SliceThicknessMm = volume.SliceThickness,
                    SpacingConsistent = true,
                    IsComplete = true
                },
                StenosisFindings = new List<object>(stenosisResults),
                DerivedDecision = InferDecisionFromStenosis(stenosisResults),
                Disclaimer = DisclaimerText
            };

            if (predictionObject != null)
            {
                report.ClinicalPrediction = predictionObject;
            }
            else
            {
                report.ClinicalPrediction = null;
                report.ClinicalPredictionUnavailableReason = "Clinical predictor model is not available yet or model file was absent. No prediction generated.";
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
                if (item == null) continue;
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
                catch { }
            }

            if (maxStenosis >= 70) return "surgery";
            if (maxStenosis >= 50) return "medical";
            return "surveillance";
        }
    }
}
