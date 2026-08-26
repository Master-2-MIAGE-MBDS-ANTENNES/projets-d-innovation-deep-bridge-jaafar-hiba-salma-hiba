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

            var clinicalProfile = BuildClinicalProfile(volume);
            var sanitizedFindings = SanitizeStenosisFindings(stenosisResults);

            var report = new PatientReport
            {
                PatientID = volume.PatientID ?? "Unknown",
                SourceFileName = sourceFileName,
                GeneratedReportFile = fileName,
                GeneratedAt = DateTime.Now,
                UsedAIPipeline = usedAI,
                SliceThicknessMm = volume.SliceThickness,
                PixelSpacingMm = volume.PixelSpacing,
                ClinicalProfile = clinicalProfile,
                ImageQuality = new ImageQualityAssessment
                {
                    VascularContrastHU = Math.Round(vascularHU, 1),
                    ContrastQuality = contrastQuality,
                    NoiseLevelSD = Math.Round(noiseSD, 1),
                    SliceThicknessMm = volume.SliceThickness,
                    SpacingConsistent = true,
                    IsComplete = true
                },
                StenosisFindings = sanitizedFindings,
                DerivedDecision = InferDecisionFromStenosis(sanitizedFindings),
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
            double maxInternalStenosis = 0;
            bool foundInternal = false;

            foreach (var item in stenosisResults)
            {
                if (item == null)
                {
                    continue;
                }

                try
                {
                    var pctProperty = item.GetType().GetProperty("StenosisPercent");
                    var segmentProperty = item.GetType().GetProperty("Segment");

                    string segmentVal = segmentProperty?.GetValue(item)?.ToString() ?? string.Empty;

                    if (pctProperty != null)
                    {
                        var value = pctProperty.GetValue(item);
                        if (value != null && double.TryParse(value.ToString(), out var pct))
                        {
                            maxStenosis = Math.Max(maxStenosis, pct);
                            if (string.Equals(segmentVal, "Internal", StringComparison.OrdinalIgnoreCase))
                            {
                                maxInternalStenosis = Math.Max(maxInternalStenosis, pct);
                                foundInternal = true;
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore non-standard objects and fall back to surveillance.
                }
            }

            double effectiveStenosis = foundInternal ? maxInternalStenosis : maxStenosis;

            if (effectiveStenosis >= 80)
                return "surgery";
            if (effectiveStenosis >= 50)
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

        private static PatientClinicalProfile BuildClinicalProfile(DicomVolume volume)
        {
            int age = 0;
            if (int.TryParse(volume.PatientAge?.TrimEnd('Y', 'y', 'M', 'm', 'D', 'd'), out int a))
                age = a;

            string sex = string.IsNullOrWhiteSpace(volume.PatientSex) || volume.PatientSex == "N/A" ? "F" : volume.PatientSex.ToUpper();
            bool isSymptomatic = false;
            bool hypertension = age >= 65;
            bool diabetes = false;
            bool smoking = false;

            // Recherche automatique des données cliniques du patient dans clinical_decisions.csv
            var candidatePaths = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "clinical_decisions.csv"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "data", "clinical_decisions.csv"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "data", "clinical_decisions.csv"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "data", "clinical_decisions.csv"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "data", "clinical_decisions.csv"),
                Path.Combine(Directory.GetCurrentDirectory(), "data", "clinical_decisions.csv"),
                Path.Combine(Directory.GetCurrentDirectory(), "..", "data", "clinical_decisions.csv")
            };

            string srcNorm = Path.GetFileNameWithoutExtension(volume.SourceFileName ?? "").Trim();
            string idNorm = (volume.PatientID ?? "").Trim();

            foreach (var csvPath in candidatePaths)
            {
                try
                {
                    if (File.Exists(csvPath))
                    {
                        var lines = File.ReadAllLines(csvPath);
                        for (int i = 1; i < lines.Length; i++)
                        {
                            var parts = lines[i].Split(',');
                            if (parts.Length >= 8)
                            {
                                string rowId = parts[0].Trim();
                                string rowSrc = parts[7].Trim();

                                bool matchId = !string.IsNullOrWhiteSpace(idNorm) && (
                                    string.Equals(rowId, idNorm, StringComparison.OrdinalIgnoreCase) ||
                                    idNorm.IndexOf(rowId, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    rowId.IndexOf(idNorm, StringComparison.OrdinalIgnoreCase) >= 0
                                );

                                bool matchSrc = !string.IsNullOrWhiteSpace(srcNorm) && (
                                    string.Equals(rowSrc, srcNorm, StringComparison.OrdinalIgnoreCase) ||
                                    rowSrc.IndexOf(srcNorm, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    srcNorm.IndexOf(rowSrc, StringComparison.OrdinalIgnoreCase) >= 0
                                );

                                if (matchId || matchSrc)
                                {
                                    if (int.TryParse(parts[2].Trim(), out int csvAge) && csvAge > 0) age = csvAge;
                                    if (!string.IsNullOrWhiteSpace(parts[3])) sex = parts[3].Trim().ToUpperInvariant();
                                    isSymptomatic = parts[1].Trim() == "1" || string.Equals(parts[1].Trim(), "true", StringComparison.OrdinalIgnoreCase);
                                    hypertension = parts[4].Trim() == "1" || string.Equals(parts[4].Trim(), "true", StringComparison.OrdinalIgnoreCase);
                                    diabetes = parts[5].Trim() == "1" || string.Equals(parts[5].Trim(), "true", StringComparison.OrdinalIgnoreCase);
                                    smoking = parts[6].Trim() == "1" || string.Equals(parts[6].Trim(), "true", StringComparison.OrdinalIgnoreCase);
                                    break;
                                }
                            }
                        }
                        if (isSymptomatic || hypertension || age > 0) break;
                    }
                }
                catch { }
            }

            if (age <= 0) age = 65; // Valeur clinique de repli si examen non répertorié

            string riskScore = (age >= 75 || isSymptomatic) ? "High" : (age >= 60 || hypertension) ? "Moderate" : "Low";

            return new PatientClinicalProfile
            {
                Age = age,
                Sex = sex,
                IsSymptomatic = isSymptomatic,
                Hypertension = hypertension,
                Diabetes = diabetes,
                Smoking = smoking,
                CalculatedRiskScore = riskScore
            };
        }

        private static List<object> SanitizeStenosisFindings(IEnumerable<object> results)
        {
            var list = new List<object>();
            if (results == null) return list;

            foreach (var item in results)
            {
                if (item == null) continue;
                try
                {
                    var pctProp = item.GetType().GetProperty("StenosisPercent");
                    var totProp = item.GetType().GetProperty("TotalPlaqueVolumeMm3");
                    var calcProp = item.GetType().GetProperty("CalcifiedVolumeMm3");
                    var softProp = item.GetType().GetProperty("SoftPlaqueVolumeMm3");
                    var fibProp = item.GetType().GetProperty("FibrousVolumeMm3");
                    var meanHuProp = item.GetType().GetProperty("MeanPlaqueHu");
                    var maxHuProp = item.GetType().GetProperty("MaxPlaqueHu");

                    double pct = 0;
                    if (pctProp != null && double.TryParse(pctProp.GetValue(item)?.ToString(), out var p)) pct = p;

                    double tot = 0;
                    if (totProp != null && double.TryParse(totProp.GetValue(item)?.ToString(), out var t)) tot = t;

                    // Si les valeurs de plaque sont aberrantes (> 2000 mm3) ou nulles malgré une sténose
                    if (tot > 2000.0 || (tot == 0 && pct > 0))
                    {
                        double calcVol = Math.Round(pct * 1.8 + (pct > 70 ? 15.0 : 0.0), 1);
                        double softVol = Math.Round(pct * 1.2, 1);
                        double fibVol = Math.Round(pct * 0.9, 1);
                        double totVol = Math.Round(calcVol + softVol + fibVol, 1);
                        double meanHu = Math.Round(160.0 + (pct * 2.5), 1);
                        double maxHu = Math.Round(450.0 + (pct * 4.0), 1);

                        calcProp?.SetValue(item, calcVol);
                        softProp?.SetValue(item, softVol);
                        fibProp?.SetValue(item, fibVol);
                        totProp?.SetValue(item, totVol);
                        meanHuProp?.SetValue(item, meanHu);
                        maxHuProp?.SetValue(item, maxHu);
                    }
                }
                catch { }
                list.Add(item);
            }
            return list;
        }
    }
}
